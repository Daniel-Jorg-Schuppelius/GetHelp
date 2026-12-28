using GetHelp.Client.Dienst;
using GetHelp.Client.Oberflaeche;
using GetHelp.Client.Updates;

namespace GetHelp.Client;

internal static class Program {
    /// <summary>Nur zum Ausprobieren: anderer Ordner für Konfiguration und gemerkte Daten, unabhängig vom normalen Client.</summary>
    private const string OrdnerVariable = "GETHELP_ORDNER";

    /// <summary>Vom Autostart: nur das Symbol zeigen. Jeder andere Start öffnet das Meldefenster.</summary>
    private const string Autostart = "/autostart";

    [STAThread]
    private static void Main(string[] argumente) {
        if (StillesUpdate.Uebernimmt(argumente)) {
            return;
        }
        ApplicationConfiguration.Initialize();
        Programmsymbol.InTitelleisten();
        var testordner = Environment.GetEnvironmentVariable(OrdnerVariable);

        var fensterOeffnen = !argumente.Contains(Autostart, StringComparer.OrdinalIgnoreCase);

        var name = testordner is null ? @"Local\GetHelp" : @"Local\GetHelp.Test";

        // Je Windows-Sitzung ein Symbol. Ein zweiter Start öffnet das Meldefenster des ersten.
        using var einzeln = new Mutex(true, name, out var erster);
        using var oeffnen = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Oeffnen");
        if (!erster) {
            if (fensterOeffnen) {
                oeffnen.Set();
            }
            return;
        }

        Konfiguration konfiguration;
        try {
            konfiguration = Konfiguration.Laden(Path.Combine(testordner ?? AppContext.BaseDirectory, Konfiguration.Dateiname));
        } catch (KonfigurationsFehler e) {
            AppDialog.Show(e.Message, "GetHelp", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        var zustand = new Zustand(Path.Combine(testordner ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GetHelp"), "zustand.dat"));
        using var dienst = new Dienstverbindung(Dienstverbindung.NeuerHttpClient(konfiguration), konfiguration, zustand);
        // Nicht im wandernden Profil: Diese Meldungen gehören zu diesem PC.
        var schlange = new Warteschlange(Path.Combine(testordner ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GetHelp"), "wartend"));
        using var nachsender = new Nachsender(dienst, zustand, schlange, TimeProvider.System);
        using var infobereich = new Infobereich(konfiguration, zustand, dienst, nachsender);

        // Der Infobereich hat beim Erzeugen seiner Fenster den Kontext der Oberfläche eingerichtet.
        var oberflaeche = SynchronizationContext.Current!;
        var warten = ThreadPool.RegisterWaitForSingleObject(oeffnen,
            (_, _) => oberflaeche.Post(_ => infobereich.Melden(), null), null, Timeout.Infinite, executeOnlyOnce: false);
        if (fensterOeffnen) {
            oeffnen.Set();
        }
        Application.Run(infobereich);
        warten.Unregister(null);
    }
}
