using GetHelp.Client.Dienst;
using SendHelp.Vertrag;

namespace GetHelp.Client.Oberflaeche;

/// <summary>Geht bei einer Rückfrage von selbst unten rechts auf, ohne die Tastatur zu übernehmen. Zeigt nur Frage und Antwortfeld.</summary>
internal sealed class FrageFenster : FuturisticForm {
    private readonly Label _titel, _worum, _fehler;
    private readonly Sprechblasen _frage;
    private readonly ThemedTextBox _antwort;
    private readonly ThemedButton _senden, _spaeter;
    private readonly Antwortfeld _feld;
    private readonly string _betreuer, _anrufen;
    private GesendeteMeldung _meldung;
    private bool _gesendet, _ohneRueckfrage;

    /// <summary>Der Kunde will die ganze Meldung sehen.</summary>
    public event Action<Guid>? MeldungGewuenscht;

    public Guid MeldungId => _meldung.Id;
    public bool Angefangen => !_gesendet && _feld.Angefangen;
    public bool Sendet => _feld.Sendet;
    public Entwurf Entwurf => _feld.Entwurf;

    protected override bool ShowWithoutActivation => true;

    public FrageFenster(GesendeteMeldung meldung, Konfiguration konfiguration, Func<Guid, NeueNachricht, Task<string?>> antworten) {
        (_meldung, _betreuer, _anrufen) = (meldung, konfiguration.Betreuer, $"Oder anrufen: {konfiguration.Telefon}");
        Text = "GetHelp: Rückfrage";
        CaptionSubtitle = "Rückfrage";
        EnableMinimizeButton = false;
        ClientSize = new Size(500, 372);
        StartPosition = FormStartPosition.Manual;
        Font = Ui.BaseFont;
        Icon = Programmsymbol.Laden();

        _titel = Ui.Label(this, "", 22, 18, 454);
        (_titel.Font, _titel.Height) = (Ui.PageTitleFont, 28);
        _worum = Ui.Label(this, "", 23, 47, 453, subtle: true);
        (_worum.Font, _worum.Height) = (Ui.SubtitleFont, 20);
        Controls.Add(new Panel { Location = new Point(24, 78), Size = new Size(452, 1), Tag = "separator" });
        _frage = new Sprechblasen { Location = new Point(24, 92), Size = new Size(452, 90), AccessibleName = "Rückfrage", TabStop = false };
        Controls.Add(_frage);
        _antwort = Ui.MultiLine(this, 24, 190, 452, 78);
        _antwort.PlaceholderText = "Deine Antwort";
        _fehler = Ui.Label(this, "", 22, 276, 454, subtle: true);
        _fehler.Height = 34;

        var ganz = new LinkLabel { Text = "Ganze Meldung öffnen", Location = new Point(21, 330), AutoSize = true };
        ganz.LinkClicked += (_, _) => MeldungGewuenscht?.Invoke(_meldung.Id);
        Controls.Add(ganz);
        _senden = Ui.Button(this, "Antwort senden", 130, ButtonKind.Primary);
        _senden.Location = new Point(226, 322);
        _senden.Click += async (_, _) => await SendenAsync();
        _spaeter = Ui.Button(this, "Später", 110);
        _spaeter.Location = new Point(366, 322);
        _spaeter.Click += (_, _) => Close();
        CancelButton = _spaeter;
        _feld = new Antwortfeld(_antwort, _senden, _fehler, antworten);
        FrageZeigen();
    }

    /// <summary>Übernimmt einen neuen Stand. Wartet dort keine Frage mehr, schließt sich das Fenster.</summary>
    public void Zeigen(GesendeteMeldung meldung) {
        if (meldung.Id != _meldung.Id) {
            _feld.Entwurf = new Entwurf("", null);
        }
        _meldung = meldung;
        if (Rueckfragen.Wartet(meldung)) {
            FrageZeigen();
        } else if (!_feld.Sendet && !_gesendet && !_feld.Angefangen) {
            SchliessenOhneRueckfrage();
        }
    }

    public void SchliessenOhneRueckfrage() {
        _ohneRueckfrage = true;
        Close();
    }

    protected override void OnLoad(EventArgs e) {
        base.OnLoad(e); // Vergrößert das Fenster einmal auf den Bildschirm.
        var platz = Screen.PrimaryScreen!.WorkingArea;
        Location = new Point(Math.Max(platz.Left, platz.Right - Width - Dpi.S(16)), Math.Max(platz.Top, platz.Bottom - Height - Dpi.S(16)));
        ActiveControl = _antwort; // Focus() würde die Tastatur aus einem anderen Fenster herüberholen.
    }

    protected override void OnActivated(EventArgs e) {
        base.OnActivated(e);
        Rahmen.ImmerOben(this, false);
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        if (e.CloseReason == CloseReason.UserClosing && !_ohneRueckfrage && Angefangen && AppDialog.Show(this,
                "Deine Antwort ist noch nicht gesendet. Trotzdem schließen?", "GetHelp", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) {
            e.Cancel = true;
        }
        base.OnFormClosing(e);
    }

    private void FrageZeigen() {
        _gesendet = false;
        _titel.Text = $"{_betreuer} fragt nach";
        _worum.Text = $"Zu deiner Meldung: {_meldung.Text.ReplaceLineEndings(" ")}";
        _frage.Zeigen(Offene());
        _antwort.Visible = _senden.Visible = true;
        (_spaeter.Text, _spaeter.Kind) = ("Später", ButtonKind.Secondary);
        if (!_feld.Angefangen) {
            (_fehler.ForeColor, _fehler.Text) = (AppTheme.SubtleText, _anrufen);
        }
    }

    private Blase[] Offene() => [.. Rueckfragen.Unbeantwortet(_meldung.Auskunft).Select(n => Rueckfragen.Blase(n.Um, false, n.Text, _betreuer))];

    private async Task SendenAsync() {
        var (text, gefragt) = (_antwort.Text.Trim(), Offene());
        if (!await _feld.SendenAsync(_meldung.Id) || IsDisposed) {
            return;
        }
        if (Rueckfragen.Wartet(_meldung)) {
            FrageZeigen(); // Inzwischen kam schon die nächste Frage.
            return;
        }
        _gesendet = true;
        _titel.Text = "Antwort gesendet";
        _frage.Zeigen([.. gefragt, Rueckfragen.Blase(DateTime.UtcNow, true, text, _betreuer)]);
        _antwort.Visible = _senden.Visible = false;
        (_fehler.ForeColor, _fehler.Text) = (AppTheme.SubtleText, _anrufen);
        (_spaeter.Text, _spaeter.Kind) = ("Schließen", ButtonKind.Secondary);
        _spaeter.Select();
    }
}
