using System.Diagnostics;
using System.Security.Principal;

namespace GetHelp.Client.Updates;

/// <summary>
/// Das Update im Hintergrund. Die Aufgabe „GetHelp Update“, die der Installer anlegt, startet es einmal am Tag als SYSTEM.
/// Dem Kunden zeigt es nichts, sein Verlauf steht im Ordner update neben dem Programm.
/// </summary>
internal static class StillesUpdate {
    public const string Suchen = "/update";
    /// <summary>Danach folgen die Sitzungen. So ruft der Installer das Programm auf, wenn er fertig oder gescheitert ist.</summary>
    public const string Starten = "/starten=";

    private static readonly TimeSpan Abstand = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Hoechstens = TimeSpan.FromHours(4);

    /// <returns>Wahr, wenn der Aufruf hierher gehörte. Dann öffnet sich kein Fenster.</returns>
    public static bool Uebernimmt(string[] argumente) {
        var suchen = argumente.Contains(Suchen, StringComparer.OrdinalIgnoreCase);
        var starten = argumente.FirstOrDefault(a => a.StartsWith(Starten, StringComparison.OrdinalIgnoreCase));
        if (!suchen && starten is null) {
            return false;
        }
        using var ich = WindowsIdentity.GetCurrent();
        if (!ich.IsSystem) {
            return true; // Ein normaler Benutzer dürfte hier ohnehin nichts austauschen.
        }
        var programm = Environment.ProcessPath!;
        // Unter Programme dürfen nur Administratoren schreiben. In TEMP könnte jemand dem Installer etwas unterschieben.
        var ordner = Path.Combine(AppContext.BaseDirectory, "update");
        if (starten is not null) {
            foreach (var sitzung in Sitzungen.AusText(starten[Starten.Length..])) {
                Notieren(ordner, Sitzungen.Starten(sitzung, programm, "/autostart") ? $"In Sitzung {sitzung} gestartet." : $"Sitzung {sitzung} gibt es nicht mehr.");
            }
            return true;
        }
        try {
            SuchenAsync(programm, ordner).GetAwaiter().GetResult();
        } catch (Exception e) when (e is UpdateFehler or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) {
            Notieren(ordner, e.Message);
        }
        return true;
    }

    private static async Task SuchenAsync(string programm, string ordner) {
        Directory.CreateDirectory(ordner);
        using var updates = new Programmupdate(Programmupdate.NeuerHttpClient("GetHelp"), "Daniel-Jorg-Schuppelius", "GetHelp", v => $"GetHelp-Setup-{v}.exe", programm);
        if (await updates.SuchenAsync(Programmupdate.Laufende).ConfigureAwait(false) is not { } neu) {
            Aufraeumen(ordner, behalten: null);
            return;
        }
        var setup = Path.Combine(ordner, $"GetHelp-Setup-{neu}.exe");
        Aufraeumen(ordner, behalten: setup);
        if (!File.Exists(setup)) {
            await updates.LadenAsync(neu, setup).ConfigureAwait(false);
        } else {
            updates.Pruefen(setup, neu); // Gestern geladen, aber es war immer jemand beim Schreiben.
        }
        if (!await FreiAsync(() => Sitzungen.MitClient(programm).Any(InArbeit.In), Abstand, Hoechstens).ConfigureAwait(false)) {
            Notieren(ordner, $"{neu} liegt bereit, aber es schreibt gerade jemand. Morgen wieder.");
            return;
        }
        var sitzungen = Sitzungen.AlsText(Sitzungen.MitClient(programm));
        Notieren(ordner, $"{Programmupdate.Laufende} wird durch {neu} ersetzt.");
        // Der Installer beendet auch dieses Programm. Deshalb startet er danach die Clients und nicht der Aufruf hier.
        Process.Start(new ProcessStartInfo(setup) {
            ArgumentList = { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", $"/LOG={Path.Combine(ordner, "installer.log")}", $"/SITZUNGEN={sitzungen}" },
            UseShellExecute = false,
        })!.Dispose();
    }

    /// <summary>Zweimal hintereinander frei: Der Client meldet nur alle zehn Sekunden, ob jemand schreibt.</summary>
    internal static async Task<bool> FreiAsync(Func<bool> inArbeit, TimeSpan abstand, TimeSpan hoechstens) {
        var beginn = Stopwatch.StartNew();
        var vorherFrei = false;
        while (true) {
            var frei = !inArbeit();
            if (frei && vorherFrei) {
                return true;
            }
            if (beginn.Elapsed >= hoechstens) {
                return false;
            }
            vorherFrei = frei;
            await Task.Delay(abstand).ConfigureAwait(false);
        }
    }

    private static void Aufraeumen(string ordner, string? behalten) {
        foreach (var alt in Directory.EnumerateFiles(ordner, "GetHelp-Setup-*").Where(d => !string.Equals(d, behalten, StringComparison.OrdinalIgnoreCase))) {
            Programmupdate.Weg(alt);
        }
    }

    private static void Notieren(string ordner, string text) {
        try {
            var datei = new FileInfo(Path.Combine(ordner, "update.log"));
            if (datei is { Exists: true, Length: > 100_000 }) {
                datei.Delete();
            }
            File.AppendAllText(datei.FullName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            // Ohne Verlauf geht es auch.
        }
    }
}
