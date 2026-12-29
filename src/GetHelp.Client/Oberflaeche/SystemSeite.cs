using GetHelp.Client.Diagnose;

namespace GetHelp.Client.Oberflaeche;

/// <summary>"Dieser Computer": Nummern für die Fernwartung und Systemdaten zum Vorlesen oder Kopieren. Sendet nichts.</summary>
internal sealed class SystemSeite : Seite {
    private readonly Computerblatt _daten;
    private readonly ThemedButton _kopieren;
    private Sammlung? _sammlung;

    public override Control Eingabe => _kopieren;

    public SystemSeite() {
        Rahmen.Seitenkopf(this, "Dieser Computer", "Die Nummer für die Fernwartung braucht dein IT-Betreuer zum Verbinden. Ein Klick kopiert eine Angabe, gesendet wird hier nichts.");
        _daten = new Computerblatt(mitUeberblick: true) { Location = new Point(24, 88), Size = new Size(763, 481), Anchor = Ui.AnchorAll, AccessibleName = "Systemdaten" };
        Controls.Add(_daten);

        _kopieren = Ui.Button(null, "Alles kopieren", 140, ButtonKind.Primary, IconKind.Copy);
        _kopieren.Click += (_, _) => Zwischenablage.Kopieren(_daten.AlsText());
        var speichern = Ui.Button(null, "Als Datei speichern …", 170);
        speichern.Click += (_, _) => Speichern();
        Rahmen.Knopfzeile(this, 787, 583, _kopieren, speichern);
    }

    /// <summary>Jedes Öffnen der Seite zeigt den Stand von jetzt.</summary>
    public async void Lesen() {
        var sammlung = _sammlung = new Sammlung(Systemdaten.Alle);
        await sammlung.LesenAsync(() => {
            if (!IsDisposed && sammlung == _sammlung) {
                var gruppen = sammlung.Anzeige();
                _daten.Zeigen(gruppen, hinweise: Systemzeile.Auffaelliges(gruppen));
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
