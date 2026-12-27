using System.Net;
using System.Text;
using Hilfeknopf.Client.Dienst;
using Hilfeknopf.Server.Tests;
using Hilfeknopf.Vertrag;

namespace Hilfeknopf.Client.Tests;

/// <summary>Der echte Dienst im Speicher, dazwischen eine Leitung, die sich unterbrechen lässt.</summary>
public sealed class NachsendeTests : IDisposable {
    private readonly Testdienst _server = new();
    private readonly Leitung _leitung;
    private readonly string _ordner = Directory.CreateTempSubdirectory("hilfeknopf-warten-").FullName;
    private readonly Zustand _zustand;
    private readonly Dienstverbindung _dienst;
    private readonly HttpClient _empfaenger;
    private Nachsender _nachsender;

    public NachsendeTests() {
        _leitung = new Leitung(_server.Server.CreateHandler());
        _zustand = new Zustand(Path.Combine(_ordner, "zustand.dat"));
        _dienst = new Dienstverbindung(new HttpClient(_leitung) { BaseAddress = new Uri("http://localhost/") },
            new Konfiguration("https://localhost", _server.Zugaenge.KundeAnlegen("Muster GmbH"), "+49 331 0000000", "Betreuer"), _zustand);
        _empfaenger = _server.Empfaenger();
        _nachsender = Neu();
    }

    public void Dispose() {
        _nachsender.Dispose();
        _dienst.Dispose();
        _server.Dispose();
        Directory.Delete(_ordner, recursive: true);
    }

    private string Wartend => Path.Combine(_ordner, "wartend");
    private Nachsender Neu() => new(_dienst, _zustand, new Warteschlange(Wartend), _server.Uhr);
    private int Dateien() => Directory.Exists(Wartend) ? Directory.GetFiles(Wartend).Length : 0;

    private void Neustart() {
        _nachsender.Dispose();
        _nachsender = Neu();
    }

    [Fact]
    public async Task OhneInternetUeberstehtDieMeldungDenNeustartUndKommtGenauEinmalAn() {
        _leitung.Stoerung = Stoerung.Getrennt;
        var meldung = _server.Meldung(text: "Geheimer Text");
        Assert.Equal(Ausgang.Wartet, (await _nachsender.SendenAsync(meldung, Testbild.Jpeg())).Ausgang);
        Assert.Empty(await _nachsender.NachsendenAsync());
        Assert.DoesNotContain("Geheimer", Encoding.UTF8.GetString(File.ReadAllBytes(Assert.Single(Directory.GetFiles(Wartend)))), StringComparison.Ordinal);

        Neustart();
        Assert.Equal(meldung.Id, Assert.Single(_nachsender.Wartende()).Meldung.Id);
        _server.Uhr.Jetzt = _server.Uhr.Jetzt.AddHours(3);
        _leitung.Stoerung = Stoerung.Keine;
        Assert.Equal(Ausgang.Angekommen, Assert.Single(await _nachsender.NachsendenAsync()).Ausgang);
        Assert.Empty(await _nachsender.NachsendenAsync());

        var da = Assert.Single((await _empfaenger.Liste()).Meldungen);
        Assert.Equal((meldung.Id, true, TimeSpan.FromHours(3)), (da.Id, da.HatScreenshot, da.EingegangenUm - da.GeschriebenUm));
        Assert.Equal(meldung.Id, Assert.Single(_zustand.Meldungen).Id);
        Assert.Equal(0, Dateien());
    }

    [Fact]
    public async Task GehtNurDieAntwortVerlorenGibtEsTrotzdemKeineZweiteMeldung() {
        await _dienst.InfoAsync();
        _leitung.Stoerung = Stoerung.AntwortVerloren;
        Assert.Equal(Ausgang.Wartet, (await _nachsender.SendenAsync(_server.Meldung(), null)).Ausgang);
        Assert.Single((await _empfaenger.Liste()).Meldungen);
        _leitung.Stoerung = Stoerung.Keine;
        // Auch wenn mehrere Versuche gleichzeitig loslaufen, erfährt der Kunde es nur einmal.
        var ergebnisse = await Task.WhenAll(_nachsender.NachsendenAsync(), _nachsender.NachsendenAsync());
        Assert.Single(ergebnisse.SelectMany(e => e));
        Assert.Single((await _empfaenger.Liste()).Meldungen);
    }

    [Fact]
    public async Task BildKommtNachWennNurDasBildScheitert() {
        _leitung.Stoerung = Stoerung.OhneBilder;
        Assert.Equal(Ausgang.Angekommen, (await _nachsender.SendenAsync(_server.Meldung(), Testbild.Jpeg())).Ausgang);
        Assert.Empty(_nachsender.Wartende());
        Neustart();
        _leitung.Stoerung = Stoerung.Keine;
        Assert.Empty(await _nachsender.NachsendenAsync());
        Assert.True(Assert.Single((await _empfaenger.Liste()).Meldungen).HatScreenshot);
        Assert.Equal(0, Dateien());
    }

    [Fact]
    public async Task NachDerFristIstSchlussUndDerKundeErfaehrtEs() {
        _leitung.Stoerung = Stoerung.Getrennt;
        await _nachsender.SendenAsync(_server.Meldung(), null);
        _server.Uhr.Jetzt = _server.Uhr.Jetzt.AddHours(24);
        Assert.Empty(await _nachsender.NachsendenAsync());
        _server.Uhr.Jetzt = _server.Uhr.Jetzt.AddMinutes(1);
        _leitung.Stoerung = Stoerung.Keine;
        Assert.Equal(Ausgang.Abgelaufen, Assert.Single(await _nachsender.NachsendenAsync()).Ausgang);
        Assert.Equal(0, Dateien());
        Assert.Empty((await _empfaenger.Liste()).Meldungen);
    }

    [Fact]
    public async Task GeloeschteMeldungGehtNichtMehrHinaus() {
        _leitung.Stoerung = Stoerung.Getrennt;
        var (weg, bleibt) = (_server.Meldung(text: "weg"), _server.Meldung(text: "bleibt"));
        await _nachsender.SendenAsync(weg, null);
        await _nachsender.SendenAsync(bleibt, null);
        Assert.True(await _nachsender.LoeschenAsync(weg.Id));
        _leitung.Stoerung = Stoerung.Keine;
        Assert.Single(await _nachsender.NachsendenAsync());
        Assert.Equal("bleibt", Assert.Single((await _empfaenger.Liste()).Meldungen).Text);
        Assert.False(await _nachsender.LoeschenAsync(bleibt.Id));
    }

    [Fact]
    public async Task GesperrterArbeitsplatzWirdNichtNachgesendet() {
        _leitung.Stoerung = Stoerung.Getrennt;
        await _nachsender.SendenAsync(_server.Meldung(), null);
        _leitung.Stoerung = Stoerung.Keine;
        await _dienst.InfoAsync();
        _server.Zugaenge.ArbeitsplatzSperren(Assert.Single(_server.Zugaenge.Arbeitsplaetze()).Id);
        Assert.Equal(Ausgang.Abgelehnt, Assert.Single(await _nachsender.NachsendenAsync()).Ausgang);
        Assert.Equal(Ausgang.Abgelehnt, (await _nachsender.SendenAsync(_server.Meldung(), null)).Ausgang);
        Assert.Equal(0, Dateien());
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task VoruebergehendeAbsagenWarten(HttpStatusCode status) {
        await _dienst.InfoAsync();
        _leitung.Status = status;
        Assert.Equal(Ausgang.Wartet, (await _nachsender.SendenAsync(_server.Meldung(), null)).Ausgang);
        _leitung.Status = null;
        Assert.Single(await _nachsender.NachsendenAsync());
    }

    [Fact]
    public async Task OhneSpeicherplatzVersprichtDerClientKeinNachsenden() {
        File.WriteAllText(Wartend, "hier geht kein Ordner");
        _leitung.Stoerung = Stoerung.Getrennt;
        Assert.Equal(Ausgang.Abgelehnt, (await _nachsender.SendenAsync(_server.Meldung(), null)).Ausgang);
        _leitung.Stoerung = Stoerung.Keine;
        Assert.Equal(Ausgang.Angekommen, (await _nachsender.SendenAsync(_server.Meldung(), null)).Ausgang);
    }

    [Fact]
    public void KaputteDateiStoertNichtUndVerschwindetErstNachDerFrist() {
        Directory.CreateDirectory(Wartend);
        var (neu, alt) = (Path.Combine(Wartend, $"{Guid.NewGuid()}.dat"), Path.Combine(Wartend, $"{Guid.NewGuid()}.dat.neu"));
        File.WriteAllText(neu, "kaputt");
        File.WriteAllText(alt, "kaputt");
        File.SetLastWriteTimeUtc(alt, DateTime.UtcNow.AddHours(-25));
        Assert.Empty(new Warteschlange(Wartend).Alle());
        Assert.Equal([neu], Directory.GetFiles(Wartend));
    }

    private enum Stoerung { Keine, Getrennt, AntwortVerloren, OhneBilder }

    private sealed class Leitung(HttpMessageHandler innen) : DelegatingHandler(innen) {
        public Stoerung Stoerung { get; set; }
        public HttpStatusCode? Status { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            if (Status is { } status) {
                return new HttpResponseMessage(status);
            }
            if (Stoerung == Stoerung.Getrennt || (Stoerung == Stoerung.OhneBilder && request.Method == HttpMethod.Put)) {
                throw new HttpRequestException("Kabel ab");
            }
            var antwort = await base.SendAsync(request, cancellationToken);
            if (Stoerung == Stoerung.AntwortVerloren) {
                antwort.Dispose();
                throw new HttpRequestException("Antwort verloren");
            }
            return antwort;
        }
    }
}
