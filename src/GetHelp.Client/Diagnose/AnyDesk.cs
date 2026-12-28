namespace GetHelp.Client.Diagnose;

internal sealed record AnyDeskClient(string Bezeichnung, string Id, string? Alias, string Dienst);

/// <summary>
/// Findet die IDs aller AnyDesk-Clients. Auf einem PC können mehrere laufen: das normale AnyDesk und
/// angepasste Clients, jeder mit eigener ID. Installierte legen ihre Daten unter ProgramData ab, der
/// normale direkt in "AnyDesk", ein angepasster in "AnyDesk\ad_NAME".
/// </summary>
internal static class AnyDesk {
    private const string Datei = "system.conf";

    public static List<AnyDeskClient> Suchen() {
        var installiert = Suchen(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AnyDesk"));
        // Ohne Installation gestartet, liegt die ID im Profil. Neben einer Installation wäre sie veraltet.
        return installiert.Count > 0 ? installiert : Suchen(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AnyDesk"));
    }

    internal static List<AnyDeskClient> Suchen(string ordner) {
        var clients = new List<AnyDeskClient>();
        if (!Directory.Exists(ordner)) {
            return clients;
        }
        // Angepasste zuerst: Die hat in der Regel der Betreuer eingerichtet.
        foreach (var unterordner in Directory.GetDirectories(ordner, "ad_*").Order(StringComparer.OrdinalIgnoreCase)) {
            var name = Path.GetFileName(unterordner)["ad_".Length..];
            Hinzufuegen(clients, unterordner, $"AnyDesk ({name})", $"AnyDesk-{name}");
        }
        Hinzufuegen(clients, ordner, "AnyDesk", "AnyDesk");
        return clients;
    }

    private static void Hinzufuegen(List<AnyDeskClient> clients, string ordner, string bezeichnung, string dienst) {
        var pfad = Path.Combine(ordner, Datei);
        if (!File.Exists(pfad)) {
            return;
        }
        try {
            // AnyDesk hält die Datei offen und schreibt hinein.
            using var strom = new FileStream(pfad, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var leser = new StreamReader(strom);
            if (Lesen(leser) is var (id, alias)) {
                clients.Add(new AnyDeskClient(bezeichnung, id, alias, dienst));
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            // Dann fehlt dieser Client in der Liste.
        }
    }

    /// <summary>
    /// Übernimmt nur ID und Alias. In derselben Datei steht der Hashwert des Kennworts für den
    /// unbeaufsichtigten Zugriff; er darf den PC nie verlassen.
    /// </summary>
    internal static (string Id, string? Alias)? Lesen(TextReader leser) {
        string? id = null, alias = null;
        while (leser.ReadLine() is { } zeile) {
            if (Wert(zeile, "ad.anynet.id=") is { } i && i.All(char.IsAsciiDigit) && i.Trim('0').Length > 0) {
                id = i;
            } else if (Wert(zeile, "ad.anynet.alias=") is { } a) {
                alias = a;
            }
        }
        return id is null ? null : (id, alias);
    }

    private static string? Wert(string zeile, string anfang) =>
        zeile.StartsWith(anfang, StringComparison.Ordinal) && zeile[anfang.Length..].Trim() is { Length: > 0 } wert ? wert : null;

    public static string Lesbar(string id) => SendHelp.Vertrag.AnyDeskZiel.Lesbar(id);
}
