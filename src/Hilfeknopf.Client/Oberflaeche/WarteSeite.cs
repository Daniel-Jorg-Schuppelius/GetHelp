using Hilfeknopf.Client.Diagnose;
using Hilfeknopf.Client.Dienst;

namespace Hilfeknopf.Client.Oberflaeche;

/// <summary>Zeigt eine Meldung, die nicht beim Server ist: Sie wartet noch, oder sie kommt nicht mehr an.</summary>
internal sealed class WarteSeite : Seite, IThemedControl {
    private readonly Konfiguration _konfiguration;
    private readonly Dienstverbindung _dienst;
    private readonly Label _oben, _titel, _worum, _erklaerung;
    private readonly ThemedTextBox _verbindung;
    private readonly ThemedButton _loeschen, _schliessen;
    private bool _prueft;

    public event Action? Schliessen;

    public WartendeMeldung? Meldung { get; private set; }

    public override Control Eingabe => _schliessen;

    public WarteSeite(Konfiguration konfiguration, Dienstverbindung dienst, Func<Guid, Task> loeschen) {
        (_konfiguration, _dienst) = (konfiguration, dienst);
        (_oben, _titel, _worum) = Rahmen.Seitenkopf(this, "Meine Meldung", "", "");
        _oben.Tag = "nostyle";
        _erklaerung = Ui.Label(this, "", 21, 112, 766);
        _erklaerung.Height = 72;
        _erklaerung.Anchor = Ui.AnchorTop;

        var anrufen = Rahmen.Bereich(this, "Eilt es? Bitte anrufen", 196, 96, Ui.AnchorTop);
        var telefon = Ui.Label(anrufen, konfiguration.Telefon, 13, 34, 770);
        telefon.Font = Ui.HeroFont;
        telefon.Height = 50;

        var vorlesen = Rahmen.Bereich(this, "Zum Vorlesen am Telefon", 300, 258, Ui.AnchorAll);
        _verbindung = Ui.MultiLine(vorlesen, 20, 40, 763, 210);
        _verbindung.Anchor = Ui.AnchorAll;
        _verbindung.ReadOnly = true;
        _verbindung.Font = AppTheme.MonoFont;
        _verbindung.AccessibleName = "Kurzdiagnose der Verbindung";

        _loeschen = Ui.Button(this, "Meldung löschen", 160, ButtonKind.Danger, IconKind.Trash);
        _loeschen.Location = new Point(24, 583);
        _loeschen.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        _loeschen.Click += async (_, _) => {
            _loeschen.Enabled = false;
            await loeschen(Meldung!.Meldung.Id);
        };
        _schliessen = Ui.Button(null, "Schließen", 110, ButtonKind.Primary);
        _schliessen.Click += (_, _) => Schliessen?.Invoke();
        Rahmen.Knopfzeile(this, 787, 583, _schliessen);
    }

    public new void ApplyTheme() {
        base.ApplyTheme();
        _oben.ForeColor = _loeschen.Visible ? AppTheme.Warning : AppTheme.Error;
    }

    public void Warten(WartendeMeldung meldung, string? grund) {
        Meldung = meldung;
        _titel.Text = "Noch nicht gesendet";
        _worum.Text = meldung.Meldung.Text!.ReplaceLineEndings(" ");
        _erklaerung.Text = $"{grund ?? "Der Server war zuletzt nicht erreichbar."} Deine Meldung geht von selbst hinaus, sobald es wieder klappt. "
            + $"Versucht wird es bis {(meldung.GeschriebenUm + Warteschlange.Frist).ToLocalTime():dd.MM. HH:mm} Uhr. Der PC muss dafür an und du angemeldet sein.";
        _loeschen.Visible = _loeschen.Enabled = true;
        _oben.ForeColor = AppTheme.Warning;
    }

    /// <summary>Endgültig nicht angekommen. Gespeichert ist die Meldung dann nicht mehr, nur diese Seite zeigt sie noch.</summary>
    public void Gescheitert(WartendeMeldung meldung, string? grund) {
        Meldung = meldung;
        _titel.Text = "Nicht gesendet";
        _worum.Text = meldung.Meldung.Text!.ReplaceLineEndings(" ");
        _erklaerung.Text = $"{grund} Deine Meldung ist nicht angekommen und wird nicht mehr gesendet. Bitte ruf an.";
        _loeschen.Visible = false;
        _oben.ForeColor = AppTheme.Error;
    }

    public async void VerbindungPruefen() {
        if (_prueft) {
            return;
        }
        _prueft = true;
        _verbindung.Text = $"Rechner: {Environment.MachineName}{Environment.NewLine}Verbindung wird geprüft …";
        var werte = await Verbindung.PruefenAsync(_konfiguration.Server, () => _dienst.ErreichbarAsync());
        _prueft = false;
        if (!IsDisposed) {
            _verbindung.Text = string.Join(Environment.NewLine, werte.Select(w => $"{w.Name + ":",-17}{w.Wert}"));
        }
    }
}
