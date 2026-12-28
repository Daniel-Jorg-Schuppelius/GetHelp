using GetHelp.Client.Diagnose;
using GetHelp.Client.Dienst;
using SendHelp.Vertrag;

namespace GetHelp.Client.Oberflaeche;

/// <summary>Zeigt eine Meldung, die nicht beim Server ist: Sie wartet noch, oder sie kommt nicht mehr an.</summary>
internal sealed class WarteSeite : Seite, IThemedControl {
    private readonly Konfiguration _konfiguration;
    private readonly Dienstverbindung _dienst;
    private readonly Label _titel, _worum, _erklaerung;
    private readonly Datenblatt _verbindung;
    private readonly ThemedButton _loeschen, _schliessen;
    private bool _prueft, _gescheitert;

    public event Action? Schliessen;

    public WartendeMeldung? Meldung { get; private set; }

    public override Control Eingabe => _schliessen;

    public WarteSeite(Konfiguration konfiguration, Dienstverbindung dienst, Func<Guid, Task> loeschen) {
        (_konfiguration, _dienst) = (konfiguration, dienst);
        (_titel, _worum) = Rahmen.Seitenkopf(this, "", "");
        _titel.Tag = "nostyle";
        _erklaerung = Ui.Label(this, "", 21, 84, 766);
        _erklaerung.Height = 64;
        _erklaerung.Anchor = Ui.AnchorTop;

        var anrufen = Rahmen.Bereich(this, "Eilt es? Bitte anrufen", 158, 82, Ui.AnchorTop);
        var telefon = Ui.Label(anrufen, konfiguration.Telefon, 15, 36, 768);
        telefon.Font = Ui.SeitenFont;
        telefon.Height = 34;

        var vorlesen = Rahmen.Bereich(this, "Zum Vorlesen am Telefon", 250, 308, Ui.AnchorAll);
        _verbindung = new Datenblatt { Location = new Point(20, 42), Size = new Size(763, 258), Anchor = Ui.AnchorAll, AccessibleName = "Kurzdiagnose der Verbindung" };
        vorlesen.Controls.Add(_verbindung);

        _loeschen = Ui.Button(this, "Meldung löschen", 160, ButtonKind.Danger, IconKind.Trash);
        _loeschen.Location = new Point(24, 583);
        _loeschen.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        _loeschen.Click += async (_, _) => {
            _loeschen.Enabled = false;
            await loeschen(Meldung!.Meldung.Id);
        };
        _schliessen = Ui.Button(null, "Schließen", 110);
        _schliessen.Click += (_, _) => Schliessen?.Invoke();
        Rahmen.Knopfzeile(this, 787, 583, _schliessen);
    }

    public new void ApplyTheme() {
        base.ApplyTheme();
        _titel.ForeColor = _gescheitert ? AppTheme.Error : AppTheme.Warning;
    }

    public void Warten(WartendeMeldung meldung, string? grund) {
        Meldung = meldung;
        _titel.Text = "Noch nicht gesendet";
        _worum.Text = meldung.Meldung.Text!.ReplaceLineEndings(" ");
        _erklaerung.Text = $"{grund ?? "Der Server war zuletzt nicht erreichbar."} Deine Meldung geht von selbst hinaus, sobald es wieder klappt. "
            + $"Versucht wird es bis {(meldung.GeschriebenUm + Warteschlange.Frist).ToLocalTime():dd.MM. HH:mm} Uhr. Der PC muss dafür an und du angemeldet sein.";
        _loeschen.Visible = _loeschen.Enabled = true;
        (_gescheitert, _titel.ForeColor) = (false, AppTheme.Warning);
    }

    /// <summary>Endgültig nicht angekommen. Gespeichert ist die Meldung dann nicht mehr, nur diese Seite zeigt sie noch.</summary>
    public void Gescheitert(WartendeMeldung meldung, string? grund) {
        Meldung = meldung;
        _titel.Text = "Nicht gesendet";
        _worum.Text = meldung.Meldung.Text!.ReplaceLineEndings(" ");
        _erklaerung.Text = $"{grund} Deine Meldung ist nicht angekommen und wird nicht mehr gesendet. Bitte ruf an.";
        _loeschen.Visible = false;
        (_gescheitert, _titel.ForeColor) = (true, AppTheme.Error);
    }

    public async void VerbindungPruefen() {
        if (_prueft) {
            return;
        }
        _prueft = true;
        Zeigen([new("Rechner", Environment.MachineName), new("Verbindung", "wird geprüft …")]);
        var werte = await Verbindung.PruefenAsync(_konfiguration.Server, () => _dienst.ErreichbarAsync());
        _prueft = false;
        if (!IsDisposed) {
            Zeigen(werte);
        }
    }

    private void Zeigen(IReadOnlyList<DiagnoseWert> werte) => _verbindung.Zeigen([new DiagnoseGruppe("", "", werte)]);
}
