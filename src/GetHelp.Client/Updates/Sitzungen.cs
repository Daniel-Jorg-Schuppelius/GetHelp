using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace GetHelp.Client.Updates;

/// <summary>
/// Findet die Windows-Sitzungen, in denen dieser Client läuft, und startet ihn dort nach dem Update wieder, mit den Rechten des
/// jeweiligen Benutzers. Das darf nur SYSTEM. Sonst fehlte GetHelp bei allen bis zur nächsten Anmeldung.
/// </summary>
internal static class Sitzungen {
    public static int Eigene() {
        using var ich = Process.GetCurrentProcess();
        return ich.SessionId;
    }

    public static IReadOnlyList<int> MitClient(string programm) {
        var gefunden = new SortedSet<int>();
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(programm))) {
            using (p) {
                try {
                    // Sitzung 0 gehört den Diensten, dort läuft höchstens das Update selbst.
                    if (p.SessionId > 0 && string.Equals(p.MainModule?.FileName, programm, StringComparison.OrdinalIgnoreCase)) {
                        gefunden.Add(p.SessionId);
                    }
                } catch (Exception e) when (e is Win32Exception or InvalidOperationException) {
                    // Gerade beendet.
                }
            }
        }
        return [.. gefunden];
    }

    public static string AlsText(IEnumerable<int> sitzungen) => string.Join(',', sitzungen.Select(s => s.ToString(CultureInfo.InvariantCulture)));

    public static IReadOnlyList<int> AusText(string text) => [.. text.Split(',')
        .Select(t => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var s) ? s : 0).Where(s => s > 0).Distinct()];

    /// <returns>Falsch, wenn sich der Benutzer inzwischen abgemeldet hat.</returns>
    public static bool Starten(int sitzung, string programm, string argumente) {
        if (!WTSQueryUserToken((uint)sitzung, out var benutzer)) {
            return false;
        }
        var umgebung = IntPtr.Zero;
        try {
            if (!CreateEnvironmentBlock(out umgebung, benutzer, false)) {
                umgebung = IntPtr.Zero;
                return false; // Ohne sie bekäme der Client APPDATA von SYSTEM und fände seine Daten nicht.
            }
            var start = new Startangaben { Groesse = Marshal.SizeOf<Startangaben>(), Arbeitsflaeche = @"winsta0\default" };
            if (!CreateProcessAsUser(benutzer, programm, $"\"{programm}\" {argumente}\0".ToCharArray(), IntPtr.Zero, IntPtr.Zero, false,
                    0x400 /* Umgebung in Unicode */, umgebung, Path.GetDirectoryName(programm), ref start, out var prozess)) {
                return false;
            }
            CloseHandle(prozess.Prozess);
            CloseHandle(prozess.Faden);
            return true;
        } finally {
            if (umgebung != IntPtr.Zero) {
                DestroyEnvironmentBlock(umgebung);
            }
            CloseHandle(benutzer);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Startangaben {
        public int Groesse;
        public string? Reserviert, Arbeitsflaeche, Titel;
        public int X, Y, Breite, Hoehe, Zeichenbreite, Zeichenhoehe, Farbe, Schalter;
        public short Anzeige, Reserviert2;
        public IntPtr Reserviert3, Eingabe, Ausgabe, Fehler;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Prozessangaben {
        public IntPtr Prozess, Faden;
        public int ProzessId, FadenId;
    }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQueryUserToken(uint sitzung, out IntPtr benutzer);

    [DllImport("userenv.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateEnvironmentBlock(out IntPtr umgebung, IntPtr benutzer, [MarshalAs(UnmanagedType.Bool)] bool erben);

    [DllImport("userenv.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyEnvironmentBlock(IntPtr umgebung);

    [DllImport("advapi32.dll", EntryPoint = "CreateProcessAsUserW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessAsUser(IntPtr benutzer, string programm, [In, Out] char[] befehl, IntPtr prozessrechte, IntPtr fadenrechte,
        [MarshalAs(UnmanagedType.Bool)] bool erben, uint schalter, IntPtr umgebung, string? ordner, ref Startangaben start, out Prozessangaben prozess);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr griff);
}
