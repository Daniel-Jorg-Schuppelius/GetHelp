using System.Text.Json;

namespace GetHelp.Client.Dienst;

/// <summary>
/// Vorgaben des Betreuers aus gethelp.json neben der Exe. Dort darf nur ein Administrator schreiben.
/// Die Telefonnummer kommt bewusst von hier und nie vom Server, damit niemand sie austauschen kann.
/// </summary>
/// <param name="Kundencode">Nur, wenn der Installer den Server nicht erreicht hat. Sonst hat er ihn schon eingetauscht.</param>
/// <param name="Geraet">Der dauerhafte Zugang dieses PCs. Damit melden sich seine Benutzer an.</param>
internal sealed record Konfiguration(string Server, string? Kundencode, string Telefon, string Betreuer, string? Geraet = null) {
    public const string Dateiname = "gethelp.json";

    public static Konfiguration Laden(string pfad) {
        if (!File.Exists(pfad)) {
            throw new KonfigurationsFehler($"Die Datei {Dateiname} fehlt neben dem Programm.");
        }
        Konfiguration? k;
        try {
            k = JsonSerializer.Deserialize<Konfiguration>(File.ReadAllText(pfad));
        } catch (JsonException) {
            throw new KonfigurationsFehler($"Die Datei {Dateiname} ist kein gültiges JSON.");
        }
        if (k is null || new[] { k.Server, k.Telefon, k.Betreuer }.Any(string.IsNullOrWhiteSpace) ||
            string.IsNullOrWhiteSpace(k.Kundencode) && string.IsNullOrWhiteSpace(k.Geraet)) {
            throw new KonfigurationsFehler($"In {Dateiname} müssen Server, Telefon, Betreuer und der Zugang dieses PCs stehen.");
        }
        if (!SendHelp.Vertrag.Serveradresse.Erlaubt(k.Server)) {
            throw new KonfigurationsFehler("Die Adresse des Servers muss mit https:// beginnen.");
        }
        return k;
    }
}

internal sealed class KonfigurationsFehler(string message) : Exception(message);
