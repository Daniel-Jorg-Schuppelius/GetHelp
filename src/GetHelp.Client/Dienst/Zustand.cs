using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SendHelp.Vertrag;

namespace GetHelp.Client.Dienst;

internal sealed record GesendeteMeldung(Guid Id, string Text, DateTime GeschriebenUm, MeldungAuskunft Auskunft);

/// <summary>
/// Was sich der Client merkt: Schlüssel, Rückrufnummer, E-Mail-Adresse und die letzten Meldungen. Die ganze Datei ist
/// über DPAPI an den Windows-Benutzer gebunden.
/// </summary>
internal sealed class Zustand {
    private const int Behalten = 5;
    private static readonly byte[] Zusatz = Encoding.UTF8.GetBytes("GetHelp.Zustand.v1");
    private readonly string _pfad;
    private readonly Lock _schloss = new();
    private Inhalt _inhalt;

    private sealed record Inhalt(string? Schluessel, string? Rueckruf, List<GesendeteMeldung> Meldungen, string? Mail = null);

    public Zustand(string pfad) {
        _pfad = pfad;
        _inhalt = Laden(pfad) ?? new Inhalt(null, null, []);
    }

    public string? Schluessel => _inhalt.Schluessel;
    public string? Rueckruf => _inhalt.Rueckruf;
    public string? Mail => _inhalt.Mail;

    /// <summary>Neueste zuerst.</summary>
    public IReadOnlyList<GesendeteMeldung> Meldungen => _inhalt.Meldungen;

    public void SchluesselMerken(string schluessel) => Aendern(i => i with { Schluessel = schluessel });

    /// <summary>Der Server kennt den Schlüssel nicht mehr: Damit sind auch die Meldungen dazu nicht mehr unsere.</summary>
    public void Abgemeldet(string schluessel) => Aendern(i => i.Schluessel == schluessel ? i with { Schluessel = null, Meldungen = [] } : i);

    public void ErreichbarMerken(string? nummer, string? mail) => Aendern(i => i with { Rueckruf = nummer, Mail = mail });

    public void Merken(GesendeteMeldung meldung) => Aendern(i => i with {
        Meldungen = [.. i.Meldungen.Where(m => m.Id != meldung.Id).Append(meldung).OrderByDescending(m => m.GeschriebenUm).Take(Behalten)],
    });

    private void Aendern(Func<Inhalt, Inhalt> aenderung) {
        lock (_schloss) {
            _inhalt = aenderung(_inhalt);
            Directory.CreateDirectory(Path.GetDirectoryName(_pfad)!);
            var daten = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(_inhalt), Zusatz, DataProtectionScope.CurrentUser);
            // Erst daneben schreiben: Ein Absturz mittendrin soll den Schlüssel nicht kosten.
            File.WriteAllBytes(_pfad + ".neu", daten);
            File.Move(_pfad + ".neu", _pfad, overwrite: true);
        }
    }

    private static Inhalt? Laden(string pfad) {
        try {
            return JsonSerializer.Deserialize<Inhalt>(ProtectedData.Unprotect(File.ReadAllBytes(pfad), Zusatz, DataProtectionScope.CurrentUser));
        } catch (Exception e) when (e is IOException or CryptographicException or JsonException or UnauthorizedAccessException) {
            return null; // Fehlt oder stammt von einem anderen Benutzer: neu anmelden.
        }
    }
}
