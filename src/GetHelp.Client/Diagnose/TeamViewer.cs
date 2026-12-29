using System.Globalization;
using Microsoft.Win32;

namespace GetHelp.Client.Diagnose;

/// <summary>
/// Findet die ID von TeamViewer. Sie steht in der Registry und ist ohne Administratorrechte lesbar.
/// Nur sie wird gelesen: Im selben Schlüssel stehen auch Angaben zum Kennwort.
/// </summary>
internal static class TeamViewer {
    /// <returns>Null, wenn TeamViewer keine ID hat.</returns>
    public static string? Suchen() {
        // Ab Version 15 gibt es TeamViewer mit 64 Bit, ältere stehen im Bereich für 32 Bit.
        // Ohne Installation gestartet, liegt die ID beim Benutzer.
        foreach (var (bereich, sicht) in new[] {
            (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Default),
        }) {
            using var wurzel = RegistryKey.OpenBaseKey(bereich, sicht);
            using var schluessel = wurzel.OpenSubKey(@"SOFTWARE\TeamViewer");
            if (schluessel is not null && Lesen(schluessel) is { } id) {
                return id;
            }
        }
        return null;
    }

    internal static string? Lesen(RegistryKey schluessel) => Id(schluessel.GetValue("ClientID_64")) ?? Id(schluessel.GetValue("ClientID"));

    // Ein DWORD kommt mit Vorzeichen an, eine zehnstellige ID wäre sonst negativ.
    private static string? Id(object? wert) => wert switch {
        long and > 0 and var z => z.ToString(CultureInfo.InvariantCulture),
        int and not 0 and var z => unchecked((uint)z).ToString(CultureInfo.InvariantCulture),
        _ => null,
    };
}
