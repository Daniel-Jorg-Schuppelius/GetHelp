using System.Net;
using System.Text;
using System.Text.Json;
using GetHelp.Client.Dienst;
using SendHelp.Server;
using SendHelp.Server.Tests;
using SendHelp.Vertrag;
using Microsoft.Extensions.DependencyInjection;

namespace GetHelp.Client.Tests;

public sealed class DienstTests : IDisposable {
    private readonly Testdienst _server = new();
    private readonly string _ordner = Directory.CreateTempSubdirectory("gethelp-client-").FullName;
    private string Datei => Path.Combine(_ordner, "zustand.dat");

    public void Dispose() {
        _server.Dispose();
        Directory.Delete(_ordner, recursive: true);
    }

    private static Konfiguration Mit(string code) => new("https://localhost", code, "+49 331 0000000", "Betreuer");
    private Dienstverbindung Client(Zustand zustand, string code) => new(_server.CreateClient(), Mit(code), zustand);

    [Fact]
    public async Task MeldetSichEinmalAnUndSchicktMeldungMitDiagnoseUndBild() {
        var zustand = new Zustand(Datei);
        using var client = Client(zustand, _server.Kundencodes.KundeAnlegen("Muster GmbH"));
        // Beim Öffnen des Fensters laufen Info und Meldung womöglich gleichzeitig los.
        await Task.WhenAll(client.InfoAsync(), client.InfoAsync(), client.InfoAsync());
        Assert.Single(_server.Arbeitsplaetze.Liste());

        var diagnose = JsonSerializer.SerializeToElement(
            new SendHelp.Vertrag.Diagnose([new(DiagnoseSchluessel.Fernwartung, "Fernwartung", [new("AnyDesk", "123 456 789")])]), JsonSerializerOptions.Web);
        var meldung = _server.Meldung() with { Diagnose = diagnose };
        var auskunft = await client.MeldenAsync(meldung);
        await client.BildSendenAsync(meldung.Id, Testbild.Jpeg());
        Assert.Equal(auskunft, await client.AuskunftAsync(meldung.Id));

        var empfaenger = _server.Empfaenger();
        Assert.True(Assert.Single((await empfaenger.Liste()).Meldungen).HatScreenshot);
        await empfaenger.Setzen(meldung.Id, MeldungsStatus.Erledigt);
        Assert.Equal(MeldungsStatus.Angekommen, (await client.WiederOeffnenAsync(meldung.Id)).Status);
    }

    [Fact]
    public async Task RueckfrageKommtAnUndWirdBeantwortet() {
        var zustand = new Zustand(Datei);
        using var client = Client(zustand, _server.Kundencodes.KundeAnlegen("Muster GmbH"));
        var meldung = _server.Meldung();
        var alt = await client.MeldenAsync(meldung);
        var meldungen = _server.Services.GetRequiredService<Meldungen>();
        meldungen.Nachfragen(meldung.Id, Guid.NewGuid(), "Welcher Drucker?");

        var neu = await client.AuskunftAsync(meldung.Id, Rueckfragen.Letzte(alt));
        Assert.Equal("Welcher Drucker?", Rueckfragen.Neue(alt, neu));
        zustand.Merken(new GesendeteMeldung(meldung.Id, meldung.Text!, _server.Uhr.Jetzt.UtcDateTime, neu));
        var gemerkt = Assert.Single(new Zustand(Datei).Meldungen);
        Assert.True(Rueckfragen.Wartet(gemerkt));

        // Ohne Änderung kein neuer Hinweis, obwohl jede Antwort des Servers eine eigene Liste mitbringt.
        var nochmal = await client.AuskunftAsync(meldung.Id, Rueckfragen.Letzte(gemerkt.Auskunft));
        Assert.True(Rueckfragen.Gleich(gemerkt.Auskunft, nochmal));
        Assert.Null(Rueckfragen.Neue(gemerkt.Auskunft, nochmal));
        Assert.NotNull(Assert.Single(meldungen.Gespraech(meldung.Id)).AngekommenUm);

        var beantwortet = await client.AntwortenAsync(meldung.Id, new NeueNachricht(Guid.NewGuid(), "Der im Flur"));
        Assert.False(Rueckfragen.Gleich(nochmal, beantwortet));
        Assert.Null(Rueckfragen.Neue(nochmal, beantwortet));
        Assert.False(Rueckfragen.Wartet(gemerkt with { Auskunft = beantwortet }));
        Assert.Equal("Welcher Drucker?", Assert.Single(Rueckfragen.Unbeantwortet(neu)).Text);
        Assert.Empty(Rueckfragen.Unbeantwortet(beantwortet));
        await _server.Empfaenger().Setzen(meldung.Id, MeldungsStatus.Erledigt);
        Assert.Equal(HttpStatusCode.Conflict, (await Assert.ThrowsAsync<DienstFehler>(
            () => client.AntwortenAsync(meldung.Id, new NeueNachricht(Guid.NewGuid(), "Zu spät")))).Status);
    }

    [Theory]
    [InlineData(6, MeldungsStatus.Gesehen, false, true)]
    [InlineData(8, MeldungsStatus.Gesehen, false, false)]
    [InlineData(8, MeldungsStatus.Gesehen, true, true)]
    [InlineData(61, MeldungsStatus.Gesehen, true, false)]
    [InlineData(1, MeldungsStatus.Erledigt, true, false)]
    public void AlteMeldungenWerdenSeltenAbgefragt(int tage, MeldungsStatus status, bool auchAlte, bool erwartet) {
        var jetzt = new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        var m = new GesendeteMeldung(Guid.NewGuid(), "Text", jetzt.AddDays(-tage), Auskunft() with { Status = status });
        Assert.Equal(erwartet, Rueckfragen.Abzufragen([m], jetzt, auchAlte).Count == 1);
    }

    [Theory]
    [InlineData(1, MeldungsStatus.Gesehen, false, false, true)]
    [InlineData(30, MeldungsStatus.Gesehen, false, false, true)]
    [InlineData(61, MeldungsStatus.Gesehen, false, false, false)]
    [InlineData(1, MeldungsStatus.Erledigt, false, false, false)]
    [InlineData(1, MeldungsStatus.Gesehen, true, false, false)]
    [InlineData(1, MeldungsStatus.Gesehen, false, true, false)]
    public void NurBeantwortbareFragenGehenVonSelbstAuf(int tage, MeldungsStatus status, bool beantwortet, bool geloescht, bool erwartet) {
        var jetzt = new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        var frage = new Nachricht(1, jetzt, false, "Welcher Drucker?");
        var m = new GesendeteMeldung(Guid.NewGuid(), "Text", jetzt.AddDays(-tage), Auskunft() with {
            Status = status, Nachrichten = beantwortet ? [frage, new Nachricht(2, jetzt, true, "Der im Flur")] : [frage],
        });
        var ohneFrage = m with { Id = Guid.NewGuid(), Auskunft = Auskunft() };
        Assert.Equal(erwartet ? m : null, Rueckfragen.Offene([ohneFrage, m], jetzt, geloescht ? [m.Id] : []));
    }

    [Fact]
    public async Task GesperrterArbeitsplatzMeldetSichNichtSelbstNeuAn() {
        using var client = Client(new Zustand(Datei), _server.Kundencodes.KundeAnlegen("Muster GmbH"));
        await client.InfoAsync();
        _server.Arbeitsplaetze.Sperren(Assert.Single(_server.Arbeitsplaetze.Liste()).Id);
        var fehler = await Assert.ThrowsAsync<DienstFehler>(() => client.MeldenAsync(_server.Meldung()));
        Assert.Equal(HttpStatusCode.Unauthorized, fehler.Status);
        Assert.Single(_server.Arbeitsplaetze.Liste());
    }

    [Fact]
    public async Task NeuerZugangZeigtUndSendetNichtsVomBisherigenKunden() {
        string Zugang(string kunde) => _server.Geraete.Anmelden(_server.Kundencodes.KundeAnlegen(kunde), Environment.MachineName).Schluessel;
        var (wurzel, bisher) = (Path.Combine(_ordner, "lokal"), Path.Combine(_ordner, "bisher"));
        var (alt, neu) = (Mit("") with { Geraet = Zugang("Kanzlei Alt") }, Mit("") with { Geraet = Zugang("Pflege Neu") });
        var ablage = new Speicherort(wurzel, alt);
        var zustand = new Zustand(ablage.Zustand);
        using (var client = new Dienstverbindung(_server.CreateClient(), alt, zustand)) {
            var m = _server.Meldung();
            zustand.Merken(new GesendeteMeldung(m.Id, m.Text!, _server.Uhr.Jetzt.UtcDateTime, await client.MeldenAsync(m)));
        }
        new Warteschlange(ablage.Wartend).Ablegen(new WartendeMeldung(_server.Meldung() with { GeschriebenUm = _server.Uhr.Jetzt }, null));
        Directory.CreateDirectory(bisher);
        File.WriteAllText(Path.Combine(bisher, "zustand.dat"), "von 0.12.0");
        Directory.CreateDirectory(Path.Combine(wurzel, "wartend"));
        Directory.CreateDirectory(Path.Combine(wurzel, "Gehört nicht uns"));

        // Ein Update ohne neuen Zugang behält alles.
        new Speicherort(wurzel, alt).FremdesEntfernen(bisher);
        Assert.Single(new Zustand(new Speicherort(wurzel, alt).Zustand).Meldungen);
        Assert.Single(new Warteschlange(new Speicherort(wurzel, alt).Wartend).Alle());

        var danach = new Speicherort(wurzel, neu);
        var leer = new Zustand(danach.Zustand); // Schon vor dem Löschen, falls es scheitert.
        Assert.Equal((null, 0, 0), (leer.Schluessel, leer.Meldungen.Count, new Warteschlange(danach.Wartend).Alle().Count));
        danach.FremdesEntfernen(bisher);
        Assert.Equal(["Gehört nicht uns"], Directory.GetDirectories(wurzel).Select(Path.GetFileName));
        Assert.False(Directory.Exists(bisher));

        using var dienst = new Dienstverbindung(_server.CreateClient(), neu, leer);
        await dienst.MeldenAsync(_server.Meldung());
        Assert.Equal(["Kanzlei Alt", "Pflege Neu"], _server.Arbeitsplaetze.Liste().Select(a => a.Kunde));
    }

    [Fact]
    public async Task GeloeschterBenutzerVergisstSeineMeldungenUndMeldetSichErstMitDerNaechstenNeuAn() {
        var geraet = _server.Geraete.Anmelden(_server.Kundencodes.KundeAnlegen("Muster GmbH"), Environment.MachineName).Schluessel;
        var zustand = new Zustand(Datei);
        using var client = new Dienstverbindung(_server.CreateClient(), Mit("") with { Geraet = geraet }, zustand);
        var m = _server.Meldung();
        zustand.Merken(new GesendeteMeldung(m.Id, m.Text!, _server.Uhr.Jetzt.UtcDateTime, await client.MeldenAsync(m)));
        _server.Zugangsloeschung.ArbeitsplatzLoeschen(Assert.Single(_server.Arbeitsplaetze.Liste()).Id);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Assert.ThrowsAsync<DienstFehler>(() => client.AuskunftAsync(m.Id))).Status);
        Assert.Empty(new Zustand(Datei).Meldungen);
        Assert.True(await client.LebenszeichenAsync()); // Nur noch der PC.
        Assert.Empty(_server.Arbeitsplaetze.Liste());

        zustand.SchluesselMerken("vom Server gelöscht");
        await client.MeldenAsync(_server.Meldung()); // Geht nicht verloren.
        Assert.Single(_server.Arbeitsplaetze.Liste());
    }

    [Fact]
    public async Task EingerichteterPcMeldetSichOhneBenutzerUndSpaeterOhneKundencodeAn() {
        var geraet = _server.Geraete.Anmelden(_server.Kundencodes.KundeAnlegen("Muster GmbH", "1h"), Environment.MachineName).Schluessel;
        _server.Uhr.Jetzt += TimeSpan.FromDays(40);
        using var client = new Dienstverbindung(_server.CreateClient(), Mit("") with { Geraet = geraet }, new Zustand(Datei));
        Assert.True(await client.LebenszeichenAsync());
        Assert.Empty(_server.Arbeitsplaetze.Liste());
        Assert.Equal(_server.Uhr.Jetzt.UtcDateTime, Assert.Single(_server.Geraete.ZumKunden(1)).ZuletztUm);
        await client.InfoAsync();
        Assert.Equal(1, Assert.Single(_server.Geraete.ZumKunden(1)).Benutzer);
    }

    [Theory]
    [InlineData("\"Kundencode\":\"X\",", true)]
    [InlineData("\"Kundencode\":\"\",\"Geraet\":\"abc\",", true)]
    [InlineData("\"Kundencode\":\"\",\"Geraet\":\"\",", false)]
    [InlineData("", false)]
    public void KonfigurationBrauchtCodeOderZugangDesPcs(string zugang, bool gueltig) {
        var datei = Path.Combine(_ordner, "gethelp.json");
        File.WriteAllText(datei, $$"""{"Server":"https://localhost",{{zugang}}"Telefon":"1","Betreuer":"B"}""");
        if (gueltig) {
            Konfiguration.Laden(datei);
        } else {
            Assert.Throws<KonfigurationsFehler>(() => Konfiguration.Laden(datei));
        }
    }

    [Fact]
    public async Task LebenszeichenHaeltDenArbeitsplatzAktuellMeldetAberNieNeuAn() {
        using var client = Client(new Zustand(Datei), _server.Kundencodes.KundeAnlegen("Muster GmbH"));
        Assert.False(await client.LebenszeichenAsync());
        Assert.Empty(_server.Arbeitsplaetze.Liste());
        await client.InfoAsync();
        _server.Uhr.Jetzt += TimeSpan.FromDays(1);
        Assert.True(await client.LebenszeichenAsync());
        Assert.Equal(_server.Uhr.Jetzt.UtcDateTime, Assert.Single(_server.Arbeitsplaetze.Liste()).ZuletztUm);
        _server.Zugangsloeschung.KundeLoeschen("Muster GmbH");
        Assert.False(await client.LebenszeichenAsync());
        Assert.Empty(_server.Arbeitsplaetze.Liste());
    }

    [Fact]
    public async Task OhneServerUndMitFremderAntwortKommtEinVerstaendlicherFehler() {
        using var weg = new Dienstverbindung(new HttpClient { BaseAddress = new Uri("http://127.0.0.1:9/"), Timeout = TimeSpan.FromSeconds(2) }, Mit("X"), new Zustand(Datei));
        Assert.Null((await Assert.ThrowsAsync<DienstFehler>(() => weg.InfoAsync())).Status);
        using var hotel = new Dienstverbindung(new HttpClient(new Anmeldeseite()) { BaseAddress = new Uri("http://localhost/") }, Mit("X"), new Zustand(Datei));
        await Assert.ThrowsAsync<DienstFehler>(() => hotel.InfoAsync());
        Assert.Null(new Zustand(Datei).Schluessel);
    }

    private sealed class Anmeldeseite : HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>WLAN</html>", Encoding.UTF8, "text/html") });
    }

    [Fact]
    public void ZustandUeberstehtNeustartUndLiegtVerschluesseltAb() {
        var zustand = new Zustand(Datei);
        zustand.SchluesselMerken("geheimer-schluessel");
        zustand.ErreichbarMerken("+49 331 1", "anna@example.org");
        for (var i = 0; i < 7; i++) {
            zustand.Merken(new GesendeteMeldung(Guid.NewGuid(), $"Text {i}", new DateTime(2027, 1, 1 + i, 0, 0, 0, DateTimeKind.Utc), Auskunft()));
        }
        var neu = new Zustand(Datei);
        Assert.Equal(("geheimer-schluessel", "+49 331 1", "anna@example.org", 5, "Text 6"), (neu.Schluessel, neu.Rueckruf, neu.Mail, neu.Meldungen.Count, neu.Meldungen[0].Text));
        Assert.DoesNotContain("geheimer-schluessel", Encoding.UTF8.GetString(File.ReadAllBytes(Datei)), StringComparison.Ordinal);

        File.WriteAllText(Datei, "kaputt");
        Assert.Null(new Zustand(Datei).Schluessel);
    }

    [Theory]
    [InlineData(MeldungsStatus.Angekommen, null, "Angekommen, noch nicht gelesen.")]
    [InlineData(MeldungsStatus.Gesehen, Weg.Pc, "Gelesen um 10:42 Uhr.")]
    [InlineData(MeldungsStatus.Gesehen, Weg.Telefon, "Telefonisch informiert um 10:42 Uhr.")]
    [InlineData(MeldungsStatus.Rueckruf, Weg.Pc, "Rückruf am 12.01. gegen 09:00 Uhr.")]
    [InlineData(MeldungsStatus.Erledigt, Weg.Pc, "Erledigt.")]
    public void StatustextSagtNurWasStimmt(MeldungsStatus status, Weg? per, string erwartet) {
        var a = Auskunft() with { Status = status, BestaetigtPer = per, RueckrufUm = new DateTime(2027, 1, 12, 8, 0, 0, DateTimeKind.Utc) };
        Assert.Equal(erwartet, Statustext.Zu(a, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), new DateTime(2027, 1, 11, 12, 0, 0, DateTimeKind.Utc)));
    }

    [Theory]
    [InlineData("https://hilfe.example.org", true)]
    [InlineData("http://127.0.0.1:8095", true)]
    [InlineData("http://hilfe.example.org", false)]
    [InlineData("hilfe.example.org", false)]
    [InlineData("", false)]
    public void ServerBrauchtHttps(string server, bool gueltig) {
        var pfad = Path.Combine(_ordner, Konfiguration.Dateiname);
        File.WriteAllText(pfad, JsonSerializer.Serialize(Mit("X") with { Server = server }));
        if (gueltig) {
            Assert.Equal(server, Konfiguration.Laden(pfad).Server);
        } else {
            Assert.Throws<KonfigurationsFehler>(() => Konfiguration.Laden(pfad));
        }
    }

    [Fact]
    public void VerlaufOrdnetDenHinweisZwischenDieNachrichten() {
        var um = new DateTime(2027, 1, 11, 9, 0, 0, DateTimeKind.Utc);
        var m = new GesendeteMeldung(Guid.NewGuid(), "Drucker geht nicht", um, Auskunft() with {
            StatusUm = um.AddMinutes(5), Hinweis = "Schaue gleich",
            Nachrichten = [new Nachricht(1, um.AddMinutes(1), false, "Welcher?"), new Nachricht(2, um.AddMinutes(9), true, "Im Flur")],
        });
        var blasen = Rueckfragen.Verlauf(m, "Betreuer");
        Assert.Equal(["Drucker geht nicht", "Welcher?", "Schaue gleich", "Im Flur"], blasen.Select(b => b.Text));
        Assert.Equal([true, false, false, true], blasen.Select(b => b.Selbst));
        Assert.Equal(["Du", "Betreuer", "Betreuer", "Du"], blasen.Select(b => b.Kopf.Split(',')[0]));
    }

    private static MeldungAuskunft Auskunft() =>
        new(Guid.NewGuid(), MeldungsStatus.Angekommen, new DateTime(2027, 1, 11, 9, 42, 0, DateTimeKind.Utc), null, "4821", null, null);
}
