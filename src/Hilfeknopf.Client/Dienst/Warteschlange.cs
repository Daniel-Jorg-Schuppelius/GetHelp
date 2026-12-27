using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hilfeknopf.Vertrag;

namespace Hilfeknopf.Client.Dienst;

/// <param name="Angekommen">Die Meldung selbst ist beim Server, nur das Bildschirmfoto fehlt noch.</param>
internal sealed record WartendeMeldung(NeueMeldung Meldung, byte[]? Bild, bool Angekommen = false) {
    public DateTime GeschriebenUm => Meldung.GeschriebenUm!.Value.UtcDateTime;
}

/// <summary>
/// Meldungen, die noch zum Server müssen: je eine Datei, über DPAPI an den Windows-Benutzer gebunden.
/// </summary>
internal sealed class Warteschlange {
    /// <summary>So lange wird nachgesendet. Danach hat sich das Problem meist erledigt, oder der Kunde hat angerufen.</summary>
    public static readonly TimeSpan Frist = TimeSpan.FromHours(24);

    private const string Endung = ".dat";
    private static readonly byte[] Zusatz = Encoding.UTF8.GetBytes("Hilfeknopf.Warteschlange.v1");
    private readonly string _ordner;
    private readonly Lock _schloss = new();
    private readonly Dictionary<Guid, WartendeMeldung> _meldungen = [];

    public Warteschlange(string ordner) {
        _ordner = ordner;
        if (!Directory.Exists(ordner)) {
            return;
        }
        foreach (var datei in Directory.GetFiles(ordner)) {
            if (Laden(datei) is { } w) {
                _meldungen[w.Meldung.Id] = w;
            } else {
                AltesEntfernen(datei);
            }
        }
    }

    /// <summary>Älteste zuerst. Fehlt die Datei, hat eine zweite Sitzung desselben Benutzers sie gesendet oder gelöscht.</summary>
    public IReadOnlyList<WartendeMeldung> Alle() {
        lock (_schloss) {
            foreach (var id in _meldungen.Keys.Where(id => !File.Exists(Pfad(id))).ToList()) {
                _meldungen.Remove(id);
            }
            return [.. _meldungen.Values.OrderBy(w => w.GeschriebenUm)];
        }
    }

    public void Ablegen(WartendeMeldung w) {
        lock (_schloss) {
            Directory.CreateDirectory(_ordner);
            var pfad = Pfad(w.Meldung.Id);
            // Erst daneben schreiben: Ein Absturz mittendrin soll die Meldung nicht kosten.
            File.WriteAllBytes(pfad + ".neu", ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(w), Zusatz, DataProtectionScope.CurrentUser));
            File.Move(pfad + ".neu", pfad, overwrite: true);
            _meldungen[w.Meldung.Id] = w;
        }
    }

    public void Entfernen(Guid id) {
        lock (_schloss) {
            if (Directory.Exists(_ordner)) {
                File.Delete(Pfad(id));
            }
            _meldungen.Remove(id);
        }
    }

    private string Pfad(Guid id) => Path.Combine(_ordner, id + Endung);

    private static WartendeMeldung? Laden(string datei) {
        if (!datei.EndsWith(Endung, StringComparison.OrdinalIgnoreCase)) {
            return null;
        }
        try {
            var w = JsonSerializer.Deserialize<WartendeMeldung>(ProtectedData.Unprotect(File.ReadAllBytes(datei), Zusatz, DataProtectionScope.CurrentUser));
            return w?.Meldung?.GeschriebenUm is null ? null : w;
        } catch (Exception e) when (e is IOException or CryptographicException or JsonException or UnauthorizedAccessException) {
            return null;
        }
    }

    // Unlesbares kann nach einer Kennwortänderung später wieder lesbar sein, deshalb nicht sofort löschen.
    private static void AltesEntfernen(string datei) {
        try {
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(datei) > Frist) {
                File.Delete(datei);
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            // Beim nächsten Start wieder.
        }
    }
}
