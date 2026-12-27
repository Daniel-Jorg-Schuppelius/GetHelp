using System.Globalization;
using Hilfeknopf.Client.Dienst;
using Hilfeknopf.Vertrag;

namespace Hilfeknopf.Client.Oberflaeche;

/// <summary>Zeigt, wie es um eine Meldung steht, und nimmt Antworten auf Rückfragen an. Die Abfrage übernimmt <see cref="Infobereich"/>.</summary>
internal sealed class StatusSeite : Seite, IThemedControl {
    private readonly Label _oben, _status, _worum, _fehler;
    private readonly StatCard _nummer, _gemeldet, _rueckruf;
    private readonly ThemedTextBox _verlauf, _antwort;
    private readonly ThemedButton _wieder, _senden, _schliessen;
    private readonly Panel _antwortteil;
    private readonly Antwortfeld _feld;
    private readonly string _betreuer;
    private GesendeteMeldung? _meldung;

    public event Action? Schliessen;

    public Guid? MeldungId => _meldung?.Id;

    /// <summary>Es steht eine Antwort im Feld, die noch nicht gesendet ist.</summary>
    public bool Angefangen => Beantwortbar && _feld.Angefangen;

    public void EntwurfUebernehmen(Entwurf entwurf) => _feld.Entwurf = entwurf;

    public override Control? Eingabe => Beantwortbar ? _antwort : _schliessen;

    // Nach dem Abschluss geht es mit "Problem besteht noch" weiter, nicht mit einer Antwort.
    private bool Beantwortbar => _meldung?.Auskunft is { Status: not MeldungsStatus.Erledigt, Nachrichten.Count: > 0 };

    public StatusSeite(Konfiguration konfiguration, Func<Guid, Task> wiederOeffnen, Func<Guid, NeueNachricht, Task<string?>> antworten) {
        _betreuer = konfiguration.Betreuer;
        (_oben, _status, _worum) = Rahmen.Seitenkopf(this, "Meine Meldung", "", "");
        _oben.Tag = "nostyle"; // Die Farbe folgt dem Status.
        if (Rahmen.Kennzahlen(this, 112, "Abgleichnummer", "Gemeldet", "Rückruf") is [var nummer, var gemeldet, var rueckruf]) {
            (_nummer, _gemeldet, _rueckruf) = (nummer, gemeldet, rueckruf);
        } else {
            throw new InvalidOperationException();
        }
        Controls.Add(new IconLabel {
            Location = new Point(24, 166), Size = new Size(763, 22), Anchor = Ui.AnchorTop, Font = Ui.BaseFont, Tone = Tone.Muted,
            Text = $"{_betreuer} nennt dir die Abgleichnummer beim Rückruf. Kennt der Anrufer sie nicht, leg auf.",
        });

        // Ist keine Antwort möglich, bekommt der Verlauf den ganzen Platz.
        var mitte = new Panel { Location = new Point(4, 196), Size = new Size(799, 372), Anchor = Ui.AnchorAll };
        Controls.Add(mitte);
        var verlauf = new CardPanel { Title = "Verlauf", Size = new Size(799, 256), Dock = DockStyle.Fill };
        _antwortteil = new Panel { Size = new Size(799, 116), Dock = DockStyle.Bottom, Visible = false };
        mitte.Controls.Add(verlauf);
        mitte.Controls.Add(_antwortteil);
        _verlauf = Ui.MultiLine(verlauf, 20, 40, 763, verlauf.Height - 48);
        _verlauf.Anchor = Ui.AnchorAll;
        _verlauf.ReadOnly = _verlauf.WordWrap = true;
        _verlauf.AccessibleName = "Verlauf der Meldung";
        _verlauf.SizeChanged += (_, _) => AnsEnde(); // Kommt das Antwortfeld dazu, soll das Neueste sichtbar bleiben.
        Ui.Label(_antwortteil, "Deine Antwort", 17, 4).Font = Ui.HeaderFont;
        _antwort = Ui.MultiLine(_antwortteil, 20, 30, 763, 78);
        _antwort.Anchor = Ui.AnchorAll;

        _fehler = Ui.Label(this, "", 24, 575, 460);
        _fehler.Height = 48;
        _fehler.Anchor = Ui.AnchorBottom;
        _senden = Ui.Button(null, "Antwort senden", 140, ButtonKind.Primary);
        _senden.Click += async (_, _) => {
            if (_meldung is not null) {
                await _feld!.SendenAsync(_meldung.Id);
            }
        };
        _wieder = Ui.Button(null, "Problem besteht noch", 170);
        _wieder.Click += async (_, _) => {
            _fehler.Text = "";
            _wieder.Enabled = false;
            await wiederOeffnen(_meldung!.Id);
            _wieder.Enabled = true;
        };
        _schliessen = Ui.Button(null, "Schließen", 110);
        _schliessen.Click += (_, _) => Schliessen?.Invoke();
        Rahmen.Knopfzeile(this, 787, 583, _senden, _schliessen);
        _wieder.Location = new Point(_schliessen.Left - 10 - _wieder.Width, 583);
        _wieder.Anchor = _schliessen.Anchor;
        _wieder.TabIndex = _senden.TabIndex;
        Controls.Add(_wieder);
        _feld = new Antwortfeld(_antwort, _senden, _fehler, antworten);
    }

    public new void ApplyTheme() {
        base.ApplyTheme();
        _oben.ForeColor = _meldung is null or { Auskunft.Status: MeldungsStatus.Angekommen } ? AppTheme.Text : AppTheme.Success;
    }

    public void Zeigen(GesendeteMeldung meldung) {
        if (meldung.Id != _meldung?.Id) {
            _feld.Entwurf = new Entwurf("", null);
        }
        _meldung = meldung;
        var auskunft = meldung.Auskunft;
        _status.Text = Statustext.Zu(auskunft).TrimEnd('.');
        _worum.Text = meldung.Text.ReplaceLineEndings(" ");
        _nummer.Value = auskunft.Abgleichnummer;
        _gemeldet.Value = Zeit(meldung.GeschriebenUm);
        _rueckruf.Value = auskunft is { Status: MeldungsStatus.Rueckruf, RueckrufUm: { } um } ? Zeit(um) : "nicht vereinbart";
        _senden.Visible = _antwortteil.Visible = Beantwortbar;
        _wieder.Visible = auskunft.Status == MeldungsStatus.Erledigt;
        _schliessen.Kind = Beantwortbar ? ButtonKind.Secondary : ButtonKind.Primary;
        ApplyTheme();
        var text = Rueckfragen.Verlauf(meldung, _betreuer);
        if (_verlauf.Text != text) {
            _verlauf.Text = text;
            AnsEnde();
        }
    }

    public void AnsEnde() {
        _verlauf.Select(_verlauf.TextLength, 0);
        _verlauf.ScrollToCaret();
    }

    public void Fehler(string text) {
        _fehler.ForeColor = AppTheme.Error;
        _fehler.Text = text;
    }

    private static string Zeit(DateTime utc) {
        var ort = utc.ToLocalTime();
        return (ort.Date == DateTime.Today ? "heute " : ort.ToString("dd.MM. ", CultureInfo.InvariantCulture)) + ort.ToString("HH:mm", CultureInfo.InvariantCulture);
    }
}
