using Hilfeknopf.Client.Diagnose;
using Hilfeknopf.Client.Dienst;
using Hilfeknopf.Vertrag;

namespace Hilfeknopf.Client.Oberflaeche;

/// <summary>Eine Meldung schreiben. Zeigt vor dem Senden alles, was übertragen wird.</summary>
internal sealed class MeldeSeite : Seite {
    private static readonly TimeSpan DatenGelten = TimeSpan.FromMinutes(5);
    private readonly Dienstverbindung _dienst;
    private readonly Nachsender _nachsender;
    private readonly Zustand _zustand;
    private readonly Konfiguration _konfiguration;
    private readonly ThemedTextBox _text, _rueckruf, _mail, _vorschau;
    private readonly Label _hinweis, _servicezeit;
    private readonly ThemedButton _senden, _verwerfen;
    private readonly ThemedCheckBox _mitBild;
    private readonly List<(string Schluessel, ThemedCheckBox Haken)> _haken = [];
    private readonly Dictionary<Dringlichkeit, ThemedButton> _stufen = [];
    private Sammlung _sammlung = new(Systemdaten.Alle);
    private Dringlichkeit _dringlichkeit;
    private byte[]? _bild;
    private NeueMeldung? _versucht;
    private long? _gelesen;
    private bool _sendet;

    /// <summary>
    /// Was aus der Meldung wurde. Kommt auch, wenn der Kunde das Fenster während des Sendens geschlossen hat,
    /// aber nicht, solange er sie nach einer Ablehnung hier noch ändern kann.
    /// </summary>
    public event Action<Zustellung>? Beendet;

    public event Action? Verworfen;

    /// <summary>Hier steht etwas, das noch niemand bekommen hat.</summary>
    public bool Angefangen => !_sendet && !string.IsNullOrWhiteSpace(_text.Text);

    public override Control Eingabe => _text;

    public MeldeSeite(Dienstverbindung dienst, Nachsender nachsender, Zustand zustand, Konfiguration konfiguration) {
        (_dienst, _nachsender, _zustand, _konfiguration) = (dienst, nachsender, zustand, konfiguration);
        Rahmen.Seitenkopf(this, "Problem melden", "Was ist los?", "Beschreibe es kurz. Unten siehst du alles, was mitgeschickt wird.");
        _text = Ui.MultiLine(this, 24, 108, 763, 74);
        _text.Anchor = Ui.AnchorTop;
        _text.WordWrap = true;
        _text.MaxLength = Grenzen.Text;
        _text.AccessibleName = "Beschreibung";
        _text.PlaceholderText = "Zum Beispiel: Outlook öffnet sich nicht mehr.";

        var wie = Rahmen.Bereich(this, "Wie dringend ist es?", 194, 146, Ui.AnchorTop);
        Rahmen.Knopfreihe(wie, new Rectangle(20, 40, 763, 32),
            Stufe(Dringlichkeit.Arbeitsunfaehig, "Ich kann nicht arbeiten"), Stufe(Dringlichkeit.Stoert, "Stört"), Stufe(Dringlichkeit.Frage, "Frage"));
        Ui.Label(wie, "Rückruf unter", 17, 81);
        _rueckruf = Ui.TextBox(wie, 20, 102, 180);
        _rueckruf.MaxLength = Grenzen.Rueckrufnummer;
        _rueckruf.AccessibleName = "Rückrufnummer";
        Ui.Label(wie, "Antwort per E-Mail an", 207, 81);
        _mail = Ui.TextBox(wie, 210, 102, 280);
        _mail.MaxLength = Grenzen.Mail;
        _mail.AccessibleName = "E-Mail-Adresse für die Antwort";
        _servicezeit = Rahmen.Zeilentext(wie, "", 506, 102, 277, leise: true);
        _servicezeit.Anchor = Ui.AnchorTop;

        var was = Rahmen.Bereich(this, "Was wird gesendet?", 340, 227, Ui.AnchorAll);
        for (var i = 0; i < _sammlung.Abschnitte.Count; i++) {
            var abschnitt = _sammlung.Abschnitte[i];
            var haken = Ui.Check(was, abschnitt.Titel, 20, 40 + i * 24);
            haken.Checked = true;
            haken.CheckedChanged += (_, _) => {
                _sammlung.Waehlen(abschnitt.Schluessel, haken.Checked);
                VorschauZeigen();
            };
            _haken.Add((abschnitt.Schluessel, haken));
        }
        _mitBild = Ui.Check(was, "Bildschirmfoto", 20, 40 + _haken.Count * 24 + 6);
        _mitBild.CheckedChanged += async (_, _) => await BildWaehlenAsync();
        _vorschau = Ui.MultiLine(was, 275, 40, 508, 179);
        _vorschau.Anchor = Ui.AnchorAll;
        _vorschau.ReadOnly = true;
        _vorschau.Font = AppTheme.MonoFont;
        _vorschau.AccessibleName = "Vorschau der gesendeten Daten";

        _hinweis = Ui.Label(this, "", 24, 575, 500);
        _hinweis.Height = 48;
        _hinweis.Anchor = Ui.AnchorBottom;
        _senden = Ui.Button(null, "Senden", 120, ButtonKind.Primary, IconKind.Send);
        _senden.Click += async (_, _) => await SendenAsync();
        _verwerfen = Ui.Button(null, "Verwerfen", 110);
        _verwerfen.Click += (_, _) => Verworfen?.Invoke();
        Rahmen.Knopfzeile(this, 787, 583, _senden, _verwerfen);
        Leeren();
    }

    /// <summary>Bereit für eine neue Meldung.</summary>
    public void Leeren() {
        _text.Clear();
        (_rueckruf.Text, _mail.Text) = (_zustand.Rueckruf ?? "", _zustand.Mail ?? "");
        _mitBild.Checked = false;
        foreach (var (_, haken) in _haken) {
            haken.Checked = true;
        }
        StufeWaehlen(Dringlichkeit.Stoert);
        (_versucht, _gelesen, _senden.Text, _hinweis.Text) = (null, null, "Senden", "");
        VorschauZeigen();
    }

    /// <summary>Liest die Daten des PCs neu, wenn sie fehlen oder zu alt sind.</summary>
    public async void Vorbereiten() {
        if (_sendet || (_gelesen is { } vorher && Environment.TickCount64 - vorher < DatenGelten.TotalMilliseconds)) {
            return;
        }
        _gelesen = Environment.TickCount64;
        var sammlung = _sammlung = new Sammlung(Systemdaten.Alle);
        foreach (var (schluessel, haken) in _haken) {
            sammlung.Waehlen(schluessel, haken.Checked);
        }
        await Task.WhenAll(sammlung.LesenAsync(VorschauZeigen), ServicezeitZeigenAsync());
    }

    private ThemedButton Stufe(Dringlichkeit stufe, string text) {
        var knopf = Ui.Button(null, text, 200);
        knopf.AccessibleRole = AccessibleRole.RadioButton;
        knopf.Click += (_, _) => StufeWaehlen(stufe);
        _stufen[stufe] = knopf;
        return knopf;
    }

    private void StufeWaehlen(Dringlichkeit gewaehlt) {
        _dringlichkeit = gewaehlt;
        foreach (var (stufe, knopf) in _stufen) {
            knopf.Kind = stufe == gewaehlt ? ButtonKind.Primary : ButtonKind.Secondary;
            knopf.AccessibleDescription = stufe == gewaehlt ? "ausgewählt" : "";
        }
    }

    private void VorschauZeigen() {
        if (!IsDisposed) {
            _vorschau.Text = _sammlung.AlsText() is { Length: > 0 } text ? text : "Es werden nur dein Text und die Rückrufnummer gesendet.";
        }
    }

    private async Task ServicezeitZeigenAsync() {
        try {
            var info = await _dienst.InfoAsync();
            if (!IsDisposed) {
                _servicezeit.ForeColor = AppTheme.SubtleText;
                _servicezeit.Text = string.Join(" ", new[] {
                    info is { Besetzt: false, WiederBesetztUm: { } um } ? $"Wieder besetzt {Statustext.Um(um, "um")}." : null,
                    info.Hinweis,
                }.Where(t => !string.IsNullOrWhiteSpace(t)));
            }
        } catch (DienstFehler e) {
            if (!IsDisposed) {
                _servicezeit.ForeColor = AppTheme.Error;
                _servicezeit.Text = e.Message;
            }
        }
    }

    private async Task BildWaehlenAsync() {
        _bild = null;
        if (!_mitBild.Checked || FindForm() is not { } fenster) {
            _mitBild.Text = "Bildschirmfoto";
            return;
        }
        // Das eigene Fenster würde genau das verdecken, worum es geht.
        fenster.Opacity = 0;
        await Task.Delay(300);
        Bitmap? aufnahme = null;
        try {
            aufnahme = BildFenster.Aufnehmen();
        } catch (System.ComponentModel.Win32Exception) {
            // Gesperrter Bildschirm oder getrennte Remotesitzung.
        } finally {
            fenster.Opacity = 1;
        }
        byte[]? bild = null;
        if (aufnahme is not null) {
            using var pruefen = new BildFenster(aufnahme);
            pruefen.ShowDialog(fenster);
            bild = pruefen.Ergebnis;
        }
        _mitBild.Checked = bild is not null;
        (_bild, _mitBild.Text) = (bild, bild is not null ? "Bildschirmfoto (geprüft)" : "Bildschirmfoto");
    }

    private async Task SendenAsync() {
        if (string.IsNullOrWhiteSpace(_text.Text)) {
            Warnen("Bitte beschreibe kurz, was los ist.");
            _text.Focus();
            return;
        }
        if (_mail.Text.Trim() is { Length: > 0 } mail && !Mailadresse.Gueltig(mail)) {
            Warnen("Die E-Mail-Adresse stimmt so nicht. Bitte prüfen oder leer lassen.");
            _mail.Focus();
            return;
        }
        Gesperrt(true);
        _hinweis.ForeColor = AppTheme.Text;
        _hinweis.Text = "Wird gesendet …";
        var meldung = Zusammenstellen();
        _zustand.ErreichbarMerken(meldung.Rueckruf, meldung.Mail);
        var bild = _bild;
        var ergebnis = await Task.Run(() => _nachsender.SendenAsync(meldung, bild));
        if (!IsDisposed) {
            Gesperrt(false);
            if (ergebnis.Ausgang == Ausgang.Abgelehnt) {
                Warnen($"Nicht gesendet: {ergebnis.Grund} Bitte anrufen: {_konfiguration.Telefon}");
                _senden.Text = "Noch einmal";
                return;
            }
            Leeren();
        }
        Beendet?.Invoke(ergebnis);
    }

    // Das Fenster bleibt nach dem Senden offen. Was jetzt noch dazukäme, ginge beim Leeren verloren.
    private void Gesperrt(bool ja) {
        _sendet = ja;
        _text.ReadOnly = _rueckruf.ReadOnly = _mail.ReadOnly = ja;
        _senden.Enabled = _verwerfen.Enabled = !ja;
    }

    // Kam nur die Antwort nicht an, darf ein zweiter Versuch keine zweite Meldung ergeben: gleiche Id.
    // Hat der Kunde inzwischen etwas geändert, ist es eine neue Meldung, sonst ginge die Änderung verloren.
    private NeueMeldung Zusammenstellen() {
        var (text, rueckruf, mail) = (_text.Text.Trim(), _rueckruf.Text.Trim(), _mail.Text.Trim());
        if (_versucht is null || _versucht.Text != text || _versucht.Rueckruf != rueckruf || _versucht.Mail != mail || _versucht.Dringlichkeit != _dringlichkeit) {
            _versucht = new NeueMeldung(Guid.NewGuid(), DateTimeOffset.UtcNow, _dringlichkeit, text, rueckruf, null) { Mail = mail };
        }
        return _versucht with { Diagnose = _sammlung.AlsJson() };
    }

    private void Warnen(string text) {
        _hinweis.ForeColor = AppTheme.Error;
        _hinweis.Text = text;
    }
}
