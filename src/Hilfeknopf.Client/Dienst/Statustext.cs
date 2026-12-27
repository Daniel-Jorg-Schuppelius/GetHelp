using System.Globalization;
using Hilfeknopf.Vertrag;

namespace Hilfeknopf.Client.Dienst;

/// <summary>Was der Kunde zu einem Status liest. "Gelesen" steht nur da, wenn es jemand gelesen hat.</summary>
internal static class Statustext {
    public static string Zu(MeldungAuskunft a) => Zu(a, TimeZoneInfo.Local, DateTime.UtcNow);

    internal static string Zu(MeldungAuskunft a, TimeZoneInfo zone, DateTime jetztUtc) => a.Status switch {
        MeldungsStatus.Gesehen when a.BestaetigtPer == Weg.Telefon => $"Telefonisch informiert {Um(a.StatusUm, "um", zone, jetztUtc)}.",
        MeldungsStatus.Gesehen => $"Gelesen {Um(a.StatusUm, "um", zone, jetztUtc)}.",
        MeldungsStatus.Rueckruf => $"Rückruf {Um(a.RueckrufUm ?? a.StatusUm, "gegen", zone, jetztUtc)}.",
        MeldungsStatus.Erledigt => "Erledigt.",
        _ => "Angekommen, noch nicht gelesen.",
    };

    public static string Um(DateTime utc, string wort) => Um(utc, wort, TimeZoneInfo.Local, DateTime.UtcNow);

    // Das Datum erscheint nur, wenn es nicht heute ist.
    private static string Um(DateTime utc, string wort, TimeZoneInfo zone, DateTime jetztUtc) {
        var zeit = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
        var tag = zeit.Date == TimeZoneInfo.ConvertTimeFromUtc(jetztUtc, zone).Date
            ? "" : zeit.ToString("'am' dd.MM. ", CultureInfo.InvariantCulture);
        return $"{tag}{wort} {zeit.ToString("HH:mm", CultureInfo.InvariantCulture)} Uhr";
    }
}
