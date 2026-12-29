using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using SendHelp.Vertrag;
using Microsoft.Win32;

namespace GetHelp.Client.Diagnose;

/// <summary>Ein Abschnitt der Diagnose und wie er gelesen wird.</summary>
internal sealed record Abschnitt(string Schluessel, string Titel, Func<List<DiagnoseWert>> Lesen);

/// <summary>
/// Liest Systemdaten ohne Administratorrechte. Was nicht lesbar ist, erscheint als "nicht ermittelt",
/// nie als in Ordnung. Fenstertitel, Dateinamen, WLAN-Namen und Ereignistexte werden nicht gelesen.
/// </summary>
internal static class Systemdaten {
    public const string NichtErmittelt = "nicht ermittelt";
    private const int HoechstensFehler = 30;
    private static readonly string[] Platzhalter =
        ["To Be Filled By O.E.M.", "Default string", "System manufacturer", "System Product Name", "System Serial Number", "Not Specified"];
    private static readonly string[] VpnNamen = ["VPN", "WireGuard", "TAP-Windows", "Fortinet", "AnyConnect"];

    public static readonly IReadOnlyList<Abschnitt> Alle = [
        new(DiagnoseSchluessel.Fernwartung, "Fernwartung", Fernwartung),
        new(DiagnoseSchluessel.Geraet, "Gerät", Geraet),
        new(DiagnoseSchluessel.Windows, "Windows", WindowsStand),
        new(DiagnoseSchluessel.Leistung, "Speicher und Leistung", Leistung),
        new(DiagnoseSchluessel.Netzwerk, "Netzwerk", Netzwerk),
        new(DiagnoseSchluessel.Drucker, "Drucker", Drucker),
        new(DiagnoseSchluessel.Fehler, "Fehler der letzten 24 Stunden", Fehler),
    ];

    /// <summary>Liest einen Abschnitt. Ein Fehler oder eine Zeitüberschreitung ergibt "nicht ermittelt".</summary>
    public static async Task<DiagnoseGruppe> LesenAsync(Abschnitt abschnitt, TimeSpan hoechstens) {
        try {
            var werte = await Task.Run(abschnitt.Lesen).WaitAsync(hoechstens).ConfigureAwait(false);
            return new DiagnoseGruppe(abschnitt.Schluessel, abschnitt.Titel, werte);
        } catch (Exception) {
            // WMI und Treiber werfen vieles. Nichts davon darf eine Meldung verhindern.
            return new DiagnoseGruppe(abschnitt.Schluessel, abschnitt.Titel, [new("Status", NichtErmittelt)]);
        }
    }

    private static List<DiagnoseWert> Fernwartung() {
        var clients = AnyDesk.Suchen();
        var teamViewer = TeamViewer.Suchen();
        if (clients.Count == 0 && teamViewer is null) {
            return [new("AnyDesk und TeamViewer", "nicht gefunden")];
        }
        var dienste = Wmi("SELECT Name, State FROM Win32_Service WHERE Name LIKE 'AnyDesk%' OR Name LIKE 'TeamViewer%'")
            .ToDictionary(d => Text(d, "Name"), d => Text(d, "State"), StringComparer.OrdinalIgnoreCase);
        string Zustand(string dienst) => !dienste.TryGetValue(dienst, out var stand) ? " (nicht installiert)" : stand == "Running" ? "" : " (Dienst läuft nicht)";
        var werte = new List<DiagnoseWert>();
        foreach (var c in clients) {
            werte.Add(new(c.Bezeichnung, AnyDesk.Lesbar(c.Id) + Zustand(c.Dienst)));
            if (c.Alias is not null) {
                werte.Add(new(c.Bezeichnung + ", Alias", c.Alias));
            }
        }
        if (teamViewer is not null) {
            werte.Add(new("TeamViewer", AnyDesk.Lesbar(teamViewer) + Zustand("TeamViewer")));
        }
        return werte;
    }

    private static List<DiagnoseWert> Geraet() {
        var pc = Wmi("SELECT Manufacturer, Model, Domain, PartOfDomain FROM Win32_ComputerSystem").FirstOrDefault();
        var bios = Wmi("SELECT SerialNumber, SMBIOSBIOSVersion FROM Win32_BIOS").FirstOrDefault();
        return [
            new("Rechnername", Environment.MachineName),
            new("Benutzer", $@"{Environment.UserDomainName}\{Environment.UserName}"),
            new("Domäne", pc is null ? NichtErmittelt : pc["PartOfDomain"] is true ? Text(pc, "Domain") : "keine"),
            new("Hersteller", Text(pc, "Manufacturer")),
            new("Modell", Text(pc, "Model")),
            new("Seriennummer", Text(bios, "SerialNumber")),
            new("BIOS", Text(bios, "SMBIOSBIOSVersion")),
            new("Prozessor", Text(Wmi("SELECT Name FROM Win32_Processor").FirstOrDefault(), "Name")),
            .. Wmi("SELECT Name FROM Win32_VideoController").Select(g => new DiagnoseWert("Grafik", Text(g, "Name"))),
        ];
    }

    private static List<DiagnoseWert> WindowsStand() {
        var system = Wmi("SELECT Caption, OSArchitecture FROM Win32_OperatingSystem").FirstOrDefault();
        using var version = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var laeuftSeit = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var werte = new List<DiagnoseWert> {
            new("Ausgabe", $"{Text(system, "Caption")}, {Text(system, "OSArchitecture")}"),
            new("Version", $"{version?.GetValue("DisplayVersion") ?? NichtErmittelt}, Build {version?.GetValue("CurrentBuildNumber")}.{version?.GetValue("UBR")}"),
            new("Letzter Neustart", $"{(DateTime.Now - laeuftSeit).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)} (läuft seit {Dauer(laeuftSeit)})"),
            new("Neustart ausstehend", NeustartAusstehend() ? "ja" : "nein"),
        };
        try {
            var schutz = Wmi("SELECT displayName FROM AntiVirusProduct", @"root\SecurityCenter2").Select(v => Text(v, "displayName")).Distinct().ToList();
            werte.Add(new("Virenschutz", schutz.Count > 0 ? string.Join(", ", schutz) : NichtErmittelt));
        } catch (ManagementException) {
            werte.Add(new("Virenschutz", NichtErmittelt)); // Auf Servern gibt es das Sicherheitscenter nicht.
        }
        return werte;
    }

    private static bool NeustartAusstehend() {
        const string windows = @"SOFTWARE\Microsoft\Windows\CurrentVersion\";
        using var komponenten = Registry.LocalMachine.OpenSubKey(windows + @"Component Based Servicing\RebootPending");
        using var update = Registry.LocalMachine.OpenSubKey(windows + @"WindowsUpdate\Auto Update\RebootRequired");
        return komponenten is not null || update is not null;
    }

    private static List<DiagnoseWert> Leistung() {
        var system = Wmi("SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem").FirstOrDefault();
        var last = Wmi("SELECT LoadPercentage FROM Win32_Processor").Select(p => Text(p, "LoadPercentage")).FirstOrDefault();
        var werte = new List<DiagnoseWert> {
            new("Arbeitsspeicher", system is null ? NichtErmittelt
                : Frei(Convert.ToDouble(system["FreePhysicalMemory"], CultureInfo.InvariantCulture) * 1024,
                       Convert.ToDouble(system["TotalVisibleMemorySize"], CultureInfo.InvariantCulture) * 1024)),
            new("Prozessorlast", last is null or NichtErmittelt ? NichtErmittelt : last + " %"),
        };
        foreach (var laufwerk in DriveInfo.GetDrives().Where(l => l.DriveType == DriveType.Fixed)) {
            try {
                werte.Add(new($"Laufwerk {laufwerk.Name[..1]}", Frei(laufwerk.AvailableFreeSpace, laufwerk.TotalSize)));
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                werte.Add(new($"Laufwerk {laufwerk.Name[..1]}", NichtErmittelt));
            }
        }
        // "OK" ist nur die grobe Selbstauskunft des Laufwerks, deshalb steht das dabei.
        werte.AddRange(Wmi("SELECT Model, Status FROM Win32_DiskDrive")
            .Select(d => new DiagnoseWert("Datenträger", $"{Text(d, "Model")}, meldet {Text(d, "Status")}")));
        return werte;
    }

    private static List<DiagnoseWert> Netzwerk() {
        var werte = new List<DiagnoseWert>();
        var vpn = false;
        foreach (var karte in NetworkInterface.GetAllNetworkInterfaces()) {
            if (karte.OperationalStatus != OperationalStatus.Up || karte.NetworkInterfaceType == NetworkInterfaceType.Loopback) {
                continue;
            }
            vpn |= IstVpn(karte);
            var ip = karte.GetIPProperties();
            var adressen = ip.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork).Select(a => a.Address.ToString()).ToList();
            if (adressen.Count == 0) {
                continue;
            }
            var gateway = ip.GatewayAddresses.Select(g => g.Address).Where(g => g.AddressFamily == AddressFamily.InterNetwork).ToList();
            var tempo = karte.Speed > 0 ? $", {karte.Speed / 1_000_000} MBit/s" : "";
            werte.Add(new(karte.Name, $"{string.Join(", ", adressen)}, Gateway {Liste(gateway)}, DNS {Liste(ip.DnsAddresses)}{tempo}"));
        }
        if (werte.Count == 0) {
            werte.Add(new("Verbindung", "keine"));
        }
        werte.Add(new("VPN", vpn ? "ja" : "nicht erkannt"));
        return werte;

        static string Liste(ICollection<IPAddress> adressen) => adressen.Count > 0 ? string.Join(", ", adressen) : "keins";
    }

    private static bool IstVpn(NetworkInterface karte) =>
        karte.NetworkInterfaceType == NetworkInterfaceType.Ppp ||
        VpnNamen.Any(name => karte.Description.Contains(name, StringComparison.OrdinalIgnoreCase));

    private static List<DiagnoseWert> Drucker() {
        var drucker = Wmi("SELECT Name, Default, WorkOffline, PrinterStatus, DetectedErrorState FROM Win32_Printer").Select(d => {
            var zustand = d["WorkOffline"] is true ? "offline" : Druckerfehler(d["DetectedErrorState"]);
            return new DiagnoseWert(Text(d, "Name"), zustand + (d["Default"] is true ? ", Standarddrucker" : ""));
        }).ToList();
        return drucker.Count > 0 ? drucker : [new("Drucker", "keine")];
    }

    private static string Druckerfehler(object? code) => Convert.ToInt32(code ?? 0, CultureInfo.InvariantCulture) switch {
        3 => "wenig Papier", 4 => "kein Papier", 5 => "wenig Toner", 6 => "kein Toner", 7 => "Klappe offen", 8 => "Papierstau",
        9 => "offline", 10 => "Wartung nötig", 11 => "Ausgabefach voll", _ => "kein Fehler gemeldet",
    };

    private static List<DiagnoseWert> Fehler() {
        var werte = new List<DiagnoseWert>();
        foreach (var protokoll in new[] { "System", "Application" }) {
            // Stufe 1 und 2: kritisch und Fehler. Der Text des Ereignisses wird nicht gelesen.
            var abfrage = new EventLogQuery(protokoll, PathType.LogName,
                "*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= 86400000]]]") { ReverseDirection = true };
            using var leser = new EventLogReader(abfrage);
            var ereignisse = new List<(string Quelle, int Nummer, DateTime? Um)>();
            while (ereignisse.Count < 2000 && leser.ReadEvent() is { } e) {
                using (e) {
                    ereignisse.Add((e.ProviderName ?? "?", e.Id, e.TimeCreated));
                }
            }
            werte.AddRange(ereignisse.GroupBy(e => (e.Quelle, e.Nummer)).OrderByDescending(g => g.Count()).Take(HoechstensFehler / 2)
                .Select(g => new DiagnoseWert($"{g.Key.Quelle} {g.Key.Nummer}",
                    $"{g.Count()}-mal, zuletzt {g.Max(e => e.Um)?.ToString("dd.MM. HH:mm", CultureInfo.InvariantCulture)} ({protokoll})")));
        }
        return werte.Count > 0 ? werte : [new("Fehler", "keine gefunden")];
    }

    private static List<ManagementBaseObject> Wmi(string abfrage, string bereich = @"root\cimv2") {
        using var suche = new ManagementObjectSearcher(bereich, abfrage);
        suche.Options.Timeout = TimeSpan.FromSeconds(5);
        using var treffer = suche.Get();
        return [.. treffer.Cast<ManagementBaseObject>()];
    }

    private static string Text(ManagementBaseObject? objekt, string feld) => Brauchbar(objekt?[feld]?.ToString());

    /// <summary>Bei selbst gebauten PCs steht im BIOS oft nur ein Platzhalter statt Hersteller und Seriennummer.</summary>
    internal static string Brauchbar(string? wert) =>
        string.IsNullOrWhiteSpace(wert) || Platzhalter.Contains(wert.Trim(), StringComparer.OrdinalIgnoreCase) ? NichtErmittelt : wert.Trim();

    internal static string Frei(double frei, double gesamt) => string.Create(CultureInfo.GetCultureInfo("de-DE"),
        $"{frei / 1073741824:0.0} von {gesamt / 1073741824:0.0} GB frei ({(gesamt > 0 ? frei / gesamt : 0):0%})");

    private static string Dauer(TimeSpan zeit) => zeit.TotalDays >= 1 ? $"{(int)zeit.TotalDays} Tagen" : $"{(int)zeit.TotalHours} Std.";
}
