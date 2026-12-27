using Hilfeknopf.Vertrag;

namespace Hilfeknopf.Client.Dienst;

/// <summary>Was der Client aus den Nachrichten einer Meldung macht. Ohne Oberfläche.</summary>
internal static class Rueckfragen {
    private static readonly TimeSpan Oft = TimeSpan.FromDays(7), Hoechstens = TimeSpan.FromDays(60);

    /// <summary>Der Betreuer hat zuletzt geschrieben und wartet auf eine Antwort.</summary>
    public static bool Wartet(GesendeteMeldung m) =>
        m.Auskunft is { Status: not MeldungsStatus.Erledigt, Nachrichten: [.., { VomKunden: false }] };

    /// <summary>Die jüngste Meldung, bei der eine Antwort fehlt. Was der Client nicht mehr abfragt, zählt nicht: Dort käme sie womöglich zu spät.</summary>
    /// <param name="geloescht">Beim Betreuer gelöschte Meldungen, sie lassen sich nicht mehr beantworten.</param>
    public static GesendeteMeldung? Offene(IEnumerable<GesendeteMeldung> meldungen, DateTime jetzt, ICollection<Guid> geloescht) =>
        AlleOffenen(meldungen, jetzt, geloescht).FirstOrDefault();

    public static IEnumerable<GesendeteMeldung> AlleOffenen(IEnumerable<GesendeteMeldung> meldungen, DateTime jetzt, ICollection<Guid> geloescht) =>
        Abzufragen(meldungen, jetzt, auchAlte: true).Where(m => Wartet(m) && !geloescht.Contains(m.Id));

    /// <returns>Die jüngste Frage, die vorher noch nicht da war.</returns>
    public static string? Neue(MeldungAuskunft alt, MeldungAuskunft neu) {
        var bekannt = Letzte(alt);
        return neu.Nachrichten?.LastOrDefault(n => !n.VomKunden && n.Nr > bekannt)?.Text;
    }

    /// <summary>Listen vergleicht ein Record nur danach, ob es dieselbe ist, nicht nach ihrem Inhalt.</summary>
    public static bool Gleich(MeldungAuskunft a, MeldungAuskunft b) =>
        a with { Nachrichten = null } == b with { Nachrichten = null } && (a.Nachrichten ?? []).SequenceEqual(b.Nachrichten ?? []);

    public static int Letzte(MeldungAuskunft a) => a.Nachrichten is [.., var letzte] ? letzte.Nr : 0;

    /// <summary>Was offen ist. Nach einer Woche fragt der Client nur noch selten nach, nach zwei Monaten gar nicht mehr.</summary>
    public static List<GesendeteMeldung> Abzufragen(IEnumerable<GesendeteMeldung> meldungen, DateTime jetzt, bool auchAlte) => [.. meldungen.Where(m =>
        m.Auskunft.Status != MeldungsStatus.Erledigt && jetzt - m.GeschriebenUm < (auchAlte ? Hoechstens : Oft))];

    /// <summary>Die Fragen, auf die noch keine Antwort kam.</summary>
    public static IReadOnlyList<Nachricht> Unbeantwortet(MeldungAuskunft a) =>
        [.. (a.Nachrichten ?? []).Reverse().TakeWhile(n => !n.VomKunden).Reverse()];

    /// <summary>Die Meldung selbst und alles, was danach geschrieben wurde. Der Hinweis zum Status steht an seiner Stelle dazwischen.</summary>
    public static string Verlauf(GesendeteMeldung m, string betreuer) {
        var danach = (m.Auskunft.Nachrichten ?? []).Select(n => (n.Um, Wer: n.VomKunden ? "Du" : betreuer, n.Text));
        if (m.Auskunft.Hinweis is { } hinweis) {
            danach = danach.Append((m.Auskunft.StatusUm, betreuer, hinweis)).OrderBy(t => t.Item1);
        }
        return string.Join(Environment.NewLine + Environment.NewLine, danach.Prepend((m.GeschriebenUm, "Du", m.Text))
            .Select(t => $"{t.Item2}, {Statustext.Um(t.Item1, "um")}:{Environment.NewLine}{t.Item3.ReplaceLineEndings()}"));
    }

    public static string Kurz(string text) => text.Length > 200 ? text[..200] + " …" : text;
}
