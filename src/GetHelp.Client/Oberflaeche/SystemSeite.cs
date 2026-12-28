using GetHelp.Client.Diagnose;

namespace GetHelp.Client.Oberflaeche;

/// <summary>"Dieser Computer": AnyDesk-ID und Systemdaten zum Vorlesen oder Kopieren. Sendet nichts.</summary>
internal sealed class SystemSeite : Seite {
    // Mehr passen nicht nebeneinander; die Liste darunter zeigt immer alle.
    private const int Hoechstens = 3;
    private readonly Datenblatt _daten;
    private readonly ThemedButton _kopieren;
    private readonly Label _keins;
    private readonly StatCard[] _namen;
    private readonly ThemedButton[] _knoepfe;
    private Sammlung? _sammlung;

    public override Control Eingabe => _kopieren;

    public SystemSeite() {
        Rahmen.Seitenkopf(this, $"Dieser Computer: {Environment.MachineName}", "Diese Daten bleiben auf dem PC, bis du sie selbst kopierst oder speicherst.");
        _keins = Ui.Label(this, "AnyDesk wurde auf diesem PC nicht gefunden.", 21, 102, subtle: true);
        var plaetze = Enumerable.Range(0, Hoechstens).Select(i => {
            var name = new StatCard { Location = new Point(24 + i * 254, 90), Size = new Size(200, 46), LeadingRule = i > 0, Visible = false };
            Controls.Add(name);
            var knopf = Ui.Button(this, "", 32, icon: IconKind.Copy);
            knopf.Location = new Point(name.Right + 4, 100);
            knopf.Visible = false;
            knopf.BringToFront();
            knopf.Click += (_, _) => Zwischenablage.Kopieren((string)knopf.Tag!);
            return (name, knopf);
        }).ToArray();
        (_namen, _knoepfe) = ([.. plaetze.Select(p => p.name)], [.. plaetze.Select(p => p.knopf)]);

        var bereich = Rahmen.Bereich(this, "Systemdaten", 152, 416, Ui.AnchorAll);
        _daten = new Datenblatt { Location = new Point(20, 42), Size = new Size(763, 366), Anchor = Ui.AnchorAll, AccessibleName = "Systemdaten" };
        bereich.Controls.Add(_daten);

        _kopieren = Ui.Button(null, "Alles kopieren", 140, ButtonKind.Primary, IconKind.Copy);
        _kopieren.Click += (_, _) => Zwischenablage.Kopieren(_daten.AlsText());
        var speichern = Ui.Button(null, "Als Datei speichern …", 170);
        speichern.Click += (_, _) => Speichern();
        Rahmen.Knopfzeile(this, 787, 583, _kopieren, speichern);
    }

    /// <summary>Jedes Öffnen der Seite zeigt den Stand von jetzt.</summary>
    public async void Lesen() {
        var clients = AnyDesk.Suchen();
        _keins.Visible = clients.Count == 0;
        for (var i = 0; i < Hoechstens; i++) {
            var client = i < clients.Count ? clients[i] : null;
            _namen[i].Visible = _knoepfe[i].Visible = client is not null;
            if (client is not null) {
                (_namen[i].Caption, _namen[i].Value) = (client.Bezeichnung, AnyDesk.Lesbar(client.Id));
                (_knoepfe[i].Tag, _knoepfe[i].AccessibleName) = (client.Id, $"ID von {client.Bezeichnung} kopieren");
                _knoepfe[i].Left = _namen[i].TextRight + Dpi.S(12); // Direkt hinter der Nummer, die er kopiert.
            }
        }
        var sammlung = _sammlung = new Sammlung(Systemdaten.Alle);
        await sammlung.LesenAsync(() => {
            if (!IsDisposed && sammlung == _sammlung) {
                _daten.Zeigen(sammlung.Anzeige());
            }
        });
    }

    private void Speichern() {
        using var dialog = new SaveFileDialog { FileName = $"System {Environment.MachineName}.txt", Filter = "Textdatei|*.txt" };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) {
            return;
        }
        try {
            File.WriteAllText(dialog.FileName, _daten.AlsText());
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            AppDialog.Show(FindForm(), "Die Datei ließ sich nicht speichern.", "Speichern", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
