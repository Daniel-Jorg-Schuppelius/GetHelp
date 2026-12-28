using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using SendHelp.Vertrag;

namespace GetHelp.Client.Diagnose;

/// <summary>
/// Liest alle Abschnitte nebeneinander und hält fest, welche der Kunde abgewählt hat. Vorschau und
/// Übertragung kommen aus derselben Auswahl, damit nie etwas gesendet wird, das er nicht sieht.
/// </summary>
internal sealed class Sammlung(IReadOnlyList<Abschnitt> abschnitte) {
    public static readonly TimeSpan Hoechstdauer = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<string, DiagnoseGruppe> _gelesen = [];
    private readonly HashSet<string> _abgewaehlt = [];

    public IReadOnlyList<Abschnitt> Abschnitte => abschnitte;

    /// <summary>Muss aus dem Fenster heraus aufgerufen werden; <paramref name="geaendert"/> läuft dann auch dort.</summary>
    public Task LesenAsync(Action geaendert) => Task.WhenAll(abschnitte.Select(async a => {
        _gelesen[a.Schluessel] = await Systemdaten.LesenAsync(a, Hoechstdauer);
        geaendert();
    }));

    public void Waehlen(string schluessel, bool senden) {
        if (senden) {
            _abgewaehlt.Remove(schluessel);
        } else {
            _abgewaehlt.Add(schluessel);
        }
    }

    /// <summary>Was noch nicht gelesen ist, fehlt: Die Meldung wartet nicht auf die Diagnose.</summary>
    public SendHelp.Vertrag.Diagnose Auswahl() => new([.. abschnitte
        .Where(a => !_abgewaehlt.Contains(a.Schluessel) && _gelesen.ContainsKey(a.Schluessel))
        .Select(a => _gelesen[a.Schluessel])]);

    public JsonElement? AlsJson() => Auswahl() is { Gruppen.Count: > 0 } d
        ? JsonSerializer.SerializeToElement(d, JsonSerializerOptions.Web) : null;

    public string AlsText() {
        var text = new StringBuilder();
        foreach (var a in abschnitte.Where(a => !_abgewaehlt.Contains(a.Schluessel))) {
            text.AppendLine(a.Titel);
            if (_gelesen.TryGetValue(a.Schluessel, out var gruppe)) {
                foreach (var w in gruppe.Werte) {
                    text.Append("  ").Append(w.Name).Append(": ").AppendLine(w.Wert);
                }
            } else {
                text.AppendLine("  wird gelesen …");
            }
            text.AppendLine();
        }
        return text.ToString().TrimEnd();
    }
}
