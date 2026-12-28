using System.Security.Cryptography;
using System.Text;

namespace GetHelp.Client.Dienst;

/// <summary>
/// Wo der Client seine Daten hinlegt: je Zugang des PCs ein eigener Ordner. Nach einem neuen Kundencode gehört der PC womöglich
/// zu einem anderen Kunden. Dann darf nichts vom bisherigen zu sehen sein und nichts unter dessen Schlüssel hinausgehen.
/// Bewusst nicht im wandernden Profil: Der Zugang gilt nur für diesen PC.
/// </summary>
internal sealed class Speicherort(string wurzel, Konfiguration konfiguration) {
    private const int Laenge = 16;
    private readonly string _ordner = Path.Combine(wurzel, Kennung(string.IsNullOrWhiteSpace(konfiguration.Geraet) ? konfiguration.Kundencode! : konfiguration.Geraet));

    public string Zustand => Path.Combine(_ordner, "zustand.dat");
    public string Wartend => Path.Combine(_ordner, "wartend");

    /// <param name="bisher">Bis 0.12.0 lagen Schlüssel und Meldungen hier, ohne Bezug zum Zugang.</param>
    public void FremdesEntfernen(string bisher) {
        Versuchen(() => {
            foreach (var alt in Directory.Exists(wurzel) ? Directory.GetDirectories(wurzel) : []) {
                if (!alt.Equals(_ordner, StringComparison.OrdinalIgnoreCase) && Unserer(Path.GetFileName(alt))) {
                    Versuchen(() => Directory.Delete(alt, recursive: true));
                }
            }
        });
        foreach (var datei in new[] { "zustand.dat", "zustand.dat.neu" }) {
            Versuchen(() => File.Delete(Path.Combine(bisher, datei)));
        }
        Versuchen(() => {
            if (Directory.Exists(bisher) && !Directory.EnumerateFileSystemEntries(bisher).Any()) {
                Directory.Delete(bisher);
            }
        });
    }

    private static bool Unserer(string name) => name == "wartend" || (name.Length == Laenge && name.All(char.IsAsciiHexDigitLower));

    // Der Zugang selbst soll nicht im Namen eines Ordners stehen.
    private static string Kennung(string zugang) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(zugang)))[..Laenge];

    private static void Versuchen(Action loeschen) {
        try {
            loeschen();
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            // Noch in Benutzung: beim nächsten Start wieder. Gelesen wird es ohnehin nicht mehr.
        }
    }
}
