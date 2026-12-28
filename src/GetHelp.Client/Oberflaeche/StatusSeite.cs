using System.Globalization;
using GetHelp.Client.Dienst;
using SendHelp.Vertrag;

namespace GetHelp.Client.Oberflaeche;

/// <summary>Zeigt, wie es um eine Meldung steht, und nimmt Antworten auf Rückfragen an. Die Abfrage übernimmt <see cref="Infobereich"/>.</summary>
internal sealed class StatusSeite : Seite {
    private readonly Label _status, _worum, _fehler;
    private readonly StatCard _nummer, _gemeldet, _rueckruf;
    private readonly Sprechblasen _verlauf;
    private readonly ThemedTextBox _antwort;
    private readonly ThemedButton _wieder, _senden, _schliessen;
    private readonly Panel _antwortteil;
    private readonly Antwortfeld _feld;
    private readonly string _betreuer;
    private GesendeteMeldung? _meldung;

    public event Action? Schliessen;

    public Guid? MeldungId => _meldung?.Id;

    /// <summary>Es steht eine Antwort im Feld, die noch nicht gesendet ist.</summary>
    public bool Angefangen => Beantwortbar && _feld.Angefangen;
    public bool Sendet => _feld.Sendet;

    public void EntwurfUebernehmen(Entwurf entwurf) => _feld.Entwurf = entwurf;

    public override Control? Eingabe => Beantwortbar ? _antwort : _schliessen;

    // Nach dem Abschluss geht es mit "Problem besteht noch" weiter, nicht mit einer Antwort.
    private bool Beantwortbar => _meldung?.Auskunft is { Status: not MeldungsStatus.Erledigt, Nachrichten.Count: > 0 };

    public StatusSeite(Konfiguration konfiguration, Func<Guid, Task> wiederOeffnen, Func<Guid, NeueNachricht, Task<string?>> antworten) {
        _betreuer = konfiguration.Betreuer;
        (_status, _worum) = Rahmen.Seitenkopf(this, "", "");
        if (Rahmen.Kennzahlen(this, 90, "Abgleichnummer", "Gemeldet", "Rückruf") is [var nummer, var gemeldet, var rueckruf]) {
            (_nummer, _gemeldet, _rueckruf) = (nummer, gemeldet, rueckruf);
        } else {
            throw new InvalidOperationException();
        }
        Controls.Add(new IconLabel {
            Location = new Point(24, 146), Size = new Size(763, 22), Anchor = Ui.AnchorTop, Font = Ui.BaseFont, Tone = Tone.Muted,
            Text = $"{_betreuer} nennt dir die Abgleichnummer beim Rückruf. Kennt der Anrufer sie nicht, leg auf.",
        });

        // Ist keine Antwort möglich, bekommt der Verlauf den ganzen Platz.
        var mitte = new Panel { Location = new Point(4, 182), Size = new Size(799, 386), Anchor = Ui.AnchorAll };
        Controls.Add(mitte);
        var verlauf = new CardPanel { Title = " ", Size = new Size(799, 298), Dock = DockStyle.Fill };
        _antwortteil = new Panel { Size = new Size(799, 88), Dock = DockStyle.Bottom, Visible = false };
        mitte.Controls.Add(verlauf);
        mitte.Controls.Add(_antwortteil);
        _verlauf = new Sprechblasen { Location = new Point(20, 14), Size = new Size(763, verlauf.Height - 26), Anchor = Ui.AnchorAll };
        verlauf.Controls.Add(_verlauf);
        _antwort = Ui.MultiLine(_antwortteil, 20, 4, 763, 78);
        _antwort.Anchor = Ui.AnchorAll;
        _antwort.PlaceholderText = "Deine Antwort";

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

    public void Zeigen(GesendeteMeldung meldung) {
        if (meldung.Id != _meldung?.Id) {
            _feld.Entwurf = new Entwurf("", null);
        }
        _meldung = meldung;
        var auskunft = meldung.Auskunft;
        _status.Text = Statustext.Zu(auskunft).TrimEnd('.');
        _worum.Text = auskunft.Status == MeldungsStatus.Erledigt ? "Besteht das Problem noch, sag einfach Bescheid." : "Hier siehst du alles, was dazu geschrieben wurde.";
        _nummer.Value = auskunft.Abgleichnummer;
        _gemeldet.Value = Zeit(meldung.GeschriebenUm);
        _rueckruf.Visible = auskunft is { Status: MeldungsStatus.Rueckruf, RueckrufUm: not null };
        _rueckruf.Value = auskunft.RueckrufUm is { } um ? Zeit(um) : "";
        _senden.Visible = _antwortteil.Visible = Beantwortbar;
        _wieder.Visible = auskunft.Status == MeldungsStatus.Erledigt;
        _verlauf.Zeigen(Rueckfragen.Verlauf(meldung, _betreuer));
    }

    public void Leeren() {
        _meldung = null;
        _feld.Entwurf = new Entwurf("", null);
        _verlauf.Zeigen([]);
    }

    public void AnsEnde() => _verlauf.AnsEnde();

    public void Fehler(string text) {
        _fehler.ForeColor = AppTheme.Error;
        _fehler.Text = text;
    }

    private static string Zeit(DateTime utc) {
        var ort = utc.ToLocalTime();
        return (ort.Date == DateTime.Today ? "heute " : ort.ToString("dd.MM. ", CultureInfo.InvariantCulture)) + ort.ToString("HH:mm", CultureInfo.InvariantCulture);
    }
}
