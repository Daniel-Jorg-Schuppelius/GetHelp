using System.ComponentModel;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Hilfeknopf.Vertrag;

namespace Hilfeknopf.Client.Diagnose;

/// <summary>Kurzdiagnose zum Vorlesen am Telefon: Wo auf dem Weg zum Server hört es auf?</summary>
internal static class Verbindung {
    private static readonly TimeSpan JeSchritt = TimeSpan.FromSeconds(3);

    /// <param name="server">Prüft den Server auf demselben Weg wie eine Meldung, also auch über einen Proxy.</param>
    public static async Task<IReadOnlyList<DiagnoseWert>> PruefenAsync(string adresse, Func<Task<bool>> server) {
        var karten = NetworkInterface.GetAllNetworkInterfaces().Where(k => k.OperationalStatus == OperationalStatus.Up
            && k.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            && k.GetIPProperties().UnicastAddresses.Any(IstV4)).ToList();
        // Virtuelle Karten haben meist kein Gateway und würden nur verwirren.
        if (karten.Where(k => Gateways(k).Any()).ToList() is { Count: > 0 } mitGateway) {
            karten = mitGateway;
        }
        var gateway = karten.SelectMany(Gateways).FirstOrDefault();
        var schritte = await Task.WhenAll(
            gateway is null ? Task.FromResult("keins") : Schritt(() => PingAsync(gateway), $"{gateway} antwortet", $"{gateway} antwortet nicht"),
            Schritt(async () => (await Dns.GetHostAddressesAsync(new Uri(adresse).Host)).Length > 0, "geht", "geht nicht"),
            Schritt(server, "erreichbar", "nicht erreichbar")).ConfigureAwait(false);
        return [
            new("Rechner", Environment.MachineName),
            new("Netzwerk", karten.Count == 0 ? "nicht verbunden" : string.Join(", ", karten.Select(k => Art(k.NetworkInterfaceType)).Distinct())),
            new("IP-Adresse", karten.Count == 0 ? "keine" : string.Join(", ", karten.SelectMany(k => k.GetIPProperties().UnicastAddresses.Where(IstV4)).Select(a => a.Address))),
            new("Gateway", schritte[0]),
            new("Namensauflösung", schritte[1]),
            new("Server", schritte[2]),
        ];
    }

    private static bool IstV4(UnicastIPAddressInformation a) => a.Address.AddressFamily == AddressFamily.InterNetwork;

    private static IEnumerable<IPAddress> Gateways(NetworkInterface karte) => karte.GetIPProperties().GatewayAddresses
        .Select(g => g.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));

    private static string Art(NetworkInterfaceType art) => art switch {
        NetworkInterfaceType.Wireless80211 => "WLAN",
        NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet => "Kabel",
        NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2 => "Mobilfunk",
        _ => "andere Verbindung",
    };

    private static async Task<bool> PingAsync(IPAddress ziel) {
        using var ping = new Ping();
        return (await ping.SendPingAsync(ziel, (int)JeSchritt.TotalMilliseconds - 500).ConfigureAwait(false)).Status == IPStatus.Success;
    }

    private static async Task<string> Schritt(Func<Task<bool>> pruefen, string ja, string nein) {
        try {
            return await Task.Run(pruefen).WaitAsync(JeSchritt).ConfigureAwait(false) ? ja : nein;
        } catch (Exception e) when (e is TimeoutException or SocketException or PingException or Win32Exception or InvalidOperationException) {
            return nein;
        }
    }
}
