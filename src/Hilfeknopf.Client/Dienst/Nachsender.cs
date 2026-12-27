using System.Net;
using Hilfeknopf.Vertrag;

namespace Hilfeknopf.Client.Dienst;

internal enum Ausgang {
    /// <summary>Beim Server. Ein Bildschirmfoto folgt, falls es noch wartet.</summary>
    Angekommen,
    /// <summary>Beim Server, aber das Bildschirmfoto kommt nicht mehr an.</summary>
    OhneBild,
    Wartet,
    /// <summary>Der Server will die Meldung nicht. Ein neuer Versuch ändert daran nichts.</summary>
    Abgelehnt,
    Abgelaufen,
}

/// <param name="Grund">Für den Kunden gedacht, wenn etwas nicht geklappt hat.</param>
internal sealed record Zustellung(WartendeMeldung Meldung, Ausgang Ausgang, string? Grund = null);

/// <summary>
/// Bringt Meldungen zum Server, sofort oder später. Jede liegt schon vor dem ersten Versuch auf der Platte.
/// Doppelt kommt keine an: Die Id bleibt bei jedem Versuch gleich, und der Server kennt sie dann schon.
/// </summary>
internal sealed class Nachsender(Dienstverbindung dienst, Zustand zustand, Warteschlange schlange, TimeProvider uhr) : IDisposable {
    private readonly SemaphoreSlim _einzeln = new(1, 1);

    /// <summary>Was der Kunde noch zurücknehmen kann, älteste zuerst.</summary>
    public IReadOnlyList<WartendeMeldung> Wartende() => [.. schlange.Alle().Where(w => !w.Angekommen)];

    public async Task<Zustellung> SendenAsync(NeueMeldung meldung, byte[]? bild) {
        await _einzeln.WaitAsync().ConfigureAwait(false);
        try {
            var w = new WartendeMeldung(meldung, bild);
            var gespeichert = true;
            try {
                schlange.Ablegen(w);
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                gespeichert = false; // Platte voll: wenigstens den direkten Weg versuchen.
            }
            var ergebnis = await ZustellenAsync(w).ConfigureAwait(false);
            return ergebnis is { Ausgang: Ausgang.Wartet } && !gespeichert ? ergebnis with { Ausgang = Ausgang.Abgelehnt } : ergebnis;
        } finally {
            _einzeln.Release();
        }
    }

    /// <summary>Versucht alles Wartende noch einmal und liefert nur, was sich dabei geändert hat.</summary>
    public async Task<IReadOnlyList<Zustellung>> NachsendenAsync() {
        await _einzeln.WaitAsync().ConfigureAwait(false);
        try {
            var ergebnisse = new List<Zustellung>();
            var erreichbar = true;
            foreach (var w in schlange.Alle()) {
                Zustellung ergebnis;
                if (uhr.GetUtcNow().UtcDateTime - w.GeschriebenUm > Warteschlange.Frist) {
                    schlange.Entfernen(w.Meldung.Id);
                    ergebnis = new(w, w.Angekommen ? Ausgang.OhneBild : Ausgang.Abgelaufen, "Der Server war 24 Stunden lang nicht erreichbar.");
                } else if (erreichbar) {
                    ergebnis = await ZustellenAsync(w).ConfigureAwait(false);
                    erreichbar = ergebnis.Ausgang != Ausgang.Wartet;
                } else {
                    continue;
                }
                // Kommt nur noch das Foto nach, weiß der Kunde schon Bescheid.
                if (ergebnis.Ausgang != Ausgang.Wartet && !(w.Angekommen && ergebnis.Ausgang == Ausgang.Angekommen)) {
                    ergebnisse.Add(ergebnis);
                }
            }
            return ergebnisse;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return []; // Etwa ein Virenscanner auf der Datei. Beim nächsten Mal wieder.
        } finally {
            _einzeln.Release();
        }
    }

    /// <returns>Falsch, wenn die Meldung in der Zwischenzeit angekommen ist.</returns>
    public async Task<bool> LoeschenAsync(Guid id) {
        await _einzeln.WaitAsync().ConfigureAwait(false);
        try {
            if (Wartende().All(w => w.Meldung.Id != id)) {
                return false;
            }
            schlange.Entfernen(id);
            return true;
        } finally {
            _einzeln.Release();
        }
    }

    public void Dispose() => _einzeln.Dispose();

    private async Task<Zustellung> ZustellenAsync(WartendeMeldung w) {
        try {
            if (!w.Angekommen) {
                var auskunft = await dienst.MeldenAsync(w.Meldung).ConfigureAwait(false);
                zustand.Merken(new GesendeteMeldung(w.Meldung.Id, w.Meldung.Text!, w.GeschriebenUm, auskunft));
                w = w with { Angekommen = true };
                if (w.Bild is not null) {
                    schlange.Ablegen(w);
                }
            }
            if (w.Bild is not null) {
                await dienst.BildSendenAsync(w.Meldung.Id, w.Bild).ConfigureAwait(false);
            }
            schlange.Entfernen(w.Meldung.Id);
            return new(w, Ausgang.Angekommen);
        } catch (DienstFehler e) when (Voruebergehend(e.Status)) {
            return new(w, w.Angekommen ? Ausgang.Angekommen : Ausgang.Wartet, e.Message);
        } catch (DienstFehler e) {
            schlange.Entfernen(w.Meldung.Id);
            return new(w, w.Angekommen ? Ausgang.OhneBild : Ausgang.Abgelehnt, e.Message);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return new(w, w.Angekommen ? Ausgang.Angekommen : Ausgang.Wartet, "Der PC kann die Meldung gerade nicht speichern.");
        }
    }

    private static bool Voruebergehend(HttpStatusCode? status) =>
        status is null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError;
}
