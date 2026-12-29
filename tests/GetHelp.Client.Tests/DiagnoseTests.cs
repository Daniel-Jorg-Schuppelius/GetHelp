using System.Drawing;
using System.Text.Json;
using GetHelp.Client.Diagnose;
using GetHelp.Client.Oberflaeche;
using SendHelp.Vertrag;

namespace GetHelp.Client.Tests;

public sealed class DiagnoseTests : IDisposable {
    private readonly string _ordner = Directory.CreateTempSubdirectory("gethelp-anydesk-").FullName;
    public void Dispose() => Directory.Delete(_ordner, recursive: true);

    private void Anlegen(string unterordner, string inhalt) {
        Directory.CreateDirectory(Path.Combine(_ordner, unterordner));
        File.WriteAllText(Path.Combine(_ordner, unterordner, "system.conf"), inhalt);
    }

    [Fact]
    public void FindetNormalenUndAngepasstenClient() {
        Anlegen("", "ad.anynet.fpr=abc\nad.anynet.id=1234567890\nad.anynet.alias=\n");
        Anlegen("ad_1a2b3c4d_msi", "ad.anynet.alias=pc7@muster\r\nad.anynet.id=987654321\r\n");
        Assert.Equal([
            new AnyDeskClient("AnyDesk (1a2b3c4d_msi)", "987654321", "pc7@muster", "AnyDesk-1a2b3c4d_msi"),
            new AnyDeskClient("AnyDesk", "1234567890", null, "AnyDesk"),
        ], AnyDesk.Suchen(_ordner));
    }

    [Theory]
    [InlineData(246813579, null, "246813579")]
    [InlineData(-1294967296, null, "3000000000")] // Zehnstellig, als DWORD negativ.
    [InlineData(5, 1234567890L, "1234567890")]
    [InlineData(0, null, null)]
    [InlineData(null, null, null)]
    public void LiestDieTeamViewerId(int? kurz, long? lang, string? id) {
        var pfad = @"Software\GetHelp.Test\" + Guid.NewGuid().ToString("N");
        using var schluessel = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(pfad);
        try {
            if (kurz is { } k) {
                schluessel.SetValue("ClientID", k, Microsoft.Win32.RegistryValueKind.DWord);
            }
            if (lang is { } l) {
                schluessel.SetValue("ClientID_64", l, Microsoft.Win32.RegistryValueKind.QWord);
            }
            Assert.Equal(id, TeamViewer.Lesen(schluessel));
        } finally {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(pfad);
        }
    }

    [Fact]
    public void KennwortHashWirdNichtUebernommen() {
        Anlegen("", "ad.security.permission_profiles._unattended_access.pwd=GEHEIM\nad.anynet.id=123456789\nad.security.permission_profiles._unattended_access.salt=SALZ\n");
        var text = Assert.Single(AnyDesk.Suchen(_ordner)).ToString();
        Assert.DoesNotContain("GEHEIM", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SALZ", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ad.anynet.id=\n")]
    [InlineData("ad.anynet.id=0\n")]
    [InlineData("ad.anynet.id=keine zahl\n")]
    public void OhneGueltigeIdGibtEsKeinenClient(string inhalt) {
        Anlegen("", inhalt);
        Assert.Empty(AnyDesk.Suchen(_ordner));
        Assert.Empty(AnyDesk.Suchen(Path.Combine(_ordner, "fehlt")));
    }

    [Fact]
    public void LiestDieDateiAuchWennAnyDeskSieOffenHat() {
        Anlegen("", "ad.anynet.id=123456789\n");
        using var offen = new FileStream(Path.Combine(_ordner, "system.conf"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        Assert.Single(AnyDesk.Suchen(_ordner));
    }

    [Theory]
    [InlineData("1234567890", "1 234 567 890")]
    [InlineData("123456789", "123 456 789")]
    public void IdIstLesbar(string id, string erwartet) => Assert.Equal(erwartet, AnyDesk.Lesbar(id));

    [Theory]
    [InlineData(" Dell Inc. ", "Dell Inc.")]
    [InlineData("To be filled by O.E.M.", Systemdaten.NichtErmittelt)]
    [InlineData("  ", Systemdaten.NichtErmittelt)]
    [InlineData(null, Systemdaten.NichtErmittelt)]
    public void PlatzhalterAusDemBiosSindKeineAngabe(string? wert, string erwartet) => Assert.Equal(erwartet, Systemdaten.Brauchbar(wert));

    [Fact]
    public async Task AbgewaehltesFehltInVorschauUndUebertragung() {
        var sammlung = new Sammlung([
            new("a", "Bleibt", () => [new("Name", "sichtbar")]),
            new("b", "Weg", () => [new("Name", "abgewaehlt")]),
        ]);
        await sammlung.LesenAsync(() => { });
        sammlung.Waehlen("b", false);
        foreach (var inhalt in new[] { JsonSerializer.Serialize(sammlung.Anzeige()), sammlung.AlsJson()!.Value.GetRawText() }) {
            Assert.Contains("sichtbar", inhalt, StringComparison.Ordinal);
            Assert.DoesNotContain("abgewaehlt", inhalt, StringComparison.Ordinal);
        }
        sammlung.Waehlen("a", false);
        Assert.Null(sammlung.AlsJson());
    }

    [Fact]
    public async Task FehlerUndHaengerWerdenNichtErmitteltUndHaltenNichtsAuf() {
        var kaputt = await Systemdaten.LesenAsync(new("x", "X", () => throw new InvalidOperationException()), TimeSpan.FromSeconds(1));
        using var ende = new ManualResetEventSlim();
        var haengt = await Systemdaten.LesenAsync(new("y", "Y", () => { ende.Wait(); return []; }), TimeSpan.FromMilliseconds(50));
        ende.Set();
        Assert.Equal(Systemdaten.NichtErmittelt, Assert.Single(kaputt.Werte).Wert);
        Assert.Equal(Systemdaten.NichtErmittelt, Assert.Single(haengt.Werte).Wert);
    }

    [Fact]
    public async Task DieserPcLaesstSichAuslesenUndPasstInEineMeldung() {
        var sammlung = new Sammlung(Systemdaten.Alle);
        await sammlung.LesenAsync(() => { });
        var gruppen = sammlung.Auswahl().Gruppen;
        Assert.Equal(Systemdaten.Alle.Count, gruppen.Count);
        Assert.Contains(gruppen.Single(g => g.Schluessel == DiagnoseSchluessel.Geraet).Werte, w => w.Wert == Environment.MachineName);
        Assert.InRange(sammlung.AlsJson()!.Value.GetRawText().Length, 1, Grenzen.DiagnoseZeichen);
    }

    [Fact]
    public void SchwaerzungErsetztDieBildpunkte() {
        using var original = new Bitmap(40, 20);
        using (var g = Graphics.FromImage(original)) {
            g.Clear(Color.White);
        }
        using var fertig = new Bitmap(new MemoryStream(BildFenster.Verkleinert(BildFenster.Geschwaerzt(original, [new Rectangle(10, 5, 10, 10)]))));
        Assert.Equal(Color.Black.ToArgb(), fertig.GetPixel(10, 5).ToArgb());
        Assert.Equal(Color.Black.ToArgb(), fertig.GetPixel(19, 14).ToArgb());
        Assert.Equal(Color.White.ToArgb(), fertig.GetPixel(9, 5).ToArgb());
        Assert.Equal(Color.White.ToArgb(), fertig.GetPixel(20, 14).ToArgb());
    }
}
