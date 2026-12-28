using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using SendHelp.Vertrag;

namespace GetHelp.Client.Dienst;

/// <summary>Der Dienst hat nicht oder abweisend geantwortet. Der Text ist für den Kunden gedacht.</summary>
internal sealed class DienstFehler(string message, HttpStatusCode? status = null) : Exception(message) {
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>Spricht mit dem Dienst und meldet den Arbeitsplatz beim ersten Mal selbst an.</summary>
internal sealed class Dienstverbindung(HttpClient http, Konfiguration konfiguration, Zustand zustand) : IDisposable {
    private readonly SemaphoreSlim _anmeldung = new(1, 1);

    public static HttpClient NeuerHttpClient(Konfiguration k) => new() {
        BaseAddress = new Uri(k.Server.TrimEnd('/') + "/"),
        Timeout = TimeSpan.FromSeconds(15),
        // Daran sieht der Betreuer, welcher PC noch eine alte Version hat.
        DefaultRequestHeaders = { UserAgent = { new ProductInfoHeaderValue("GetHelp", Programmupdate.Laufende.ToString()) } },
    };

    public Task<Info> InfoAsync(CancellationToken abbruch = default) =>
        SendenAsync<Info>(HttpMethod.Get, "info", null, abbruch);

    /// <summary>
    /// Damit der Server einen Arbeitsplatz ohne Meldungen nicht für aufgegeben hält und löscht. Meldet nie neu an:
    /// Vor der ersten Benutzung meldet sich nur der PC, ohne den Benutzer.
    /// </summary>
    /// <returns>Falsch, wenn es später noch einmal versucht werden soll.</returns>
    public async Task<bool> LebenszeichenAsync() {
        if (zustand.Schluessel is null && string.IsNullOrWhiteSpace(konfiguration.Geraet)) {
            return false;
        }
        try {
            if (zustand.Schluessel is null) {
                using var _ = await AnfrageAsync(HttpMethod.Get, "geraet", null, konfiguration.Geraet, CancellationToken.None).ConfigureAwait(false);
                return true;
            }
            await InfoAsync().ConfigureAwait(false);
            return true;
        } catch (DienstFehler) {
            return false;
        }
    }

    /// <summary>Für die Kurzdiagnose, ohne Anmeldung.</summary>
    public async Task<bool> ErreichbarAsync() {
        try {
            using var antwort = await http.GetAsync("health").ConfigureAwait(false);
            return antwort.IsSuccessStatusCode && antwort.Content.Headers.ContentType?.MediaType == "application/json";
        } catch (Exception e) when (e is HttpRequestException or TaskCanceledException) {
            return false;
        }
    }

    public async Task<MeldungAuskunft> MeldenAsync(NeueMeldung meldung, CancellationToken abbruch = default) {
        Task<MeldungAuskunft> Senden() => SendenAsync<MeldungAuskunft>(HttpMethod.Post, "meldungen", () => JsonContent.Create(meldung), abbruch);
        var angemeldet = zustand.Schluessel is not null;
        try {
            return await Senden().ConfigureAwait(false);
        } catch (DienstFehler e) when (angemeldet && e.Status == HttpStatusCode.Unauthorized) {
            // Nur wer gerade etwas melden will, meldet sich neu an. Einen gesperrten Benutzer oder PC weist der Server dabei wieder ab.
            return await Senden().ConfigureAwait(false);
        }
    }

    /// <param name="bekannt">Nummer der letzten schon gespeicherten Nachricht. Daran sieht der Betreuer, was angekommen ist.</param>
    public Task<MeldungAuskunft> AuskunftAsync(Guid id, int bekannt = 0, CancellationToken abbruch = default) =>
        SendenAsync<MeldungAuskunft>(HttpMethod.Get, $"meldungen/{id}?bekannt={bekannt}", null, abbruch);

    public Task<MeldungAuskunft> AntwortenAsync(Guid id, NeueNachricht antwort, CancellationToken abbruch = default) =>
        SendenAsync<MeldungAuskunft>(HttpMethod.Post, $"meldungen/{id}/nachrichten", () => JsonContent.Create(antwort), abbruch);

    public Task<MeldungAuskunft> WiederOeffnenAsync(Guid id, CancellationToken abbruch = default) =>
        SendenAsync<MeldungAuskunft>(HttpMethod.Post, $"meldungen/{id}/wieder-oeffnen", null, abbruch);

    public async Task BildSendenAsync(Guid id, byte[] bild, CancellationToken abbruch = default) {
        using var _ = await AnfrageAsync(HttpMethod.Put, $"meldungen/{id}/screenshot", () => new ByteArrayContent(bild),
            await SchluesselAsync(abbruch).ConfigureAwait(false), abbruch).ConfigureAwait(false);
    }

    public void Dispose() {
        http.Dispose();
        _anmeldung.Dispose();
    }

    private async Task<T> SendenAsync<T>(HttpMethod methode, string pfad, Func<HttpContent>? inhalt, CancellationToken abbruch) {
        var schluessel = await SchluesselAsync(abbruch).ConfigureAwait(false);
        try {
            using var antwort = await AnfrageAsync(methode, pfad, inhalt, schluessel, abbruch).ConfigureAwait(false);
            return await LesenAsync<T>(antwort, abbruch).ConfigureAwait(false);
        } catch (DienstFehler e) when (e.Status == HttpStatusCode.Unauthorized) {
            zustand.Abgemeldet(schluessel);
            throw;
        }
    }

    private async Task<string> SchluesselAsync(CancellationToken abbruch) {
        await _anmeldung.WaitAsync(abbruch).ConfigureAwait(false);
        try {
            if (zustand.Schluessel is { } vorhanden) {
                return vorhanden;
            }
            var ich = new Registrierung(konfiguration.Kundencode, Environment.MachineName, $@"{Environment.UserDomainName}\{Environment.UserName}") {
                Geraet = konfiguration.Geraet,
            };
            using var antwort = await AnfrageAsync(HttpMethod.Post, "registrierung", () => JsonContent.Create(ich), null, abbruch).ConfigureAwait(false);
            var neu = await LesenAsync<RegistrierungAntwort>(antwort, abbruch).ConfigureAwait(false);
            zustand.SchluesselMerken(neu.Schluessel);
            return neu.Schluessel;
        } finally {
            _anmeldung.Release();
        }
    }

    private async Task<HttpResponseMessage> AnfrageAsync(
        HttpMethod methode, string pfad, Func<HttpContent>? inhalt, string? schluessel, CancellationToken abbruch) {
        using var anfrage = new HttpRequestMessage(methode, "api/v1/" + pfad) { Content = inhalt?.Invoke() };
        if (schluessel is not null) {
            anfrage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", schluessel);
        }
        HttpResponseMessage antwort;
        try {
            antwort = await http.SendAsync(anfrage, abbruch).ConfigureAwait(false);
        } catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !abbruch.IsCancellationRequested)) {
            throw new DienstFehler("Der Server ist nicht erreichbar.");
        }
        if (antwort.IsSuccessStatusCode) {
            return antwort;
        }
        using (antwort) {
            throw new DienstFehler(antwort.StatusCode switch {
                HttpStatusCode.Unauthorized => "Dieser Arbeitsplatz ist nicht freigeschaltet.",
                HttpStatusCode.TooManyRequests => "Es kamen zu viele Meldungen in kurzer Zeit.",
                HttpStatusCode.RequestEntityTooLarge => "Die Meldung ist zu groß.",
                _ => "Der Server hat die Meldung nicht angenommen.",
            }, antwort.StatusCode);
        }
    }

    private static async Task<T> LesenAsync<T>(HttpResponseMessage antwort, CancellationToken abbruch) {
        try {
            return await antwort.Content.ReadFromJsonAsync<T>(abbruch).ConfigureAwait(false) ?? throw new JsonException();
        } catch (Exception e) when (e is JsonException or HttpRequestException or IOException) {
            throw new DienstFehler("Der Server hat unverständlich geantwortet."); // Etwa die Anmeldeseite eines Hotel-WLANs.
        }
    }
}
