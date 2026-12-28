using System.Net;
using System.Runtime.InteropServices;
using GetHelp.Client.Dienst;
using GetHelp.Client.Oberflaeche;
using GetHelp.Client.Updates;
using SendHelp.Vertrag;

namespace GetHelp.Client;

/// <summary>Das Symbol im Infobereich: öffnet die Fenster und fragt den Status, solange etwas offen ist.</summary>
internal sealed class Infobereich : ApplicationContext {
    private readonly Konfiguration _konfiguration;
    private readonly Zustand _zustand;
    private static readonly TimeSpan Nachsendeabstand = TimeSpan.FromSeconds(30);
    private readonly Dienstverbindung _dienst;
    private readonly Nachsender _nachsender;
    private readonly NotifyIcon _symbol;
    private readonly ContextMenuStrip _menue = new() { Renderer = new ThemedMenuRenderer() };
    private readonly System.Windows.Forms.Timer _takt = new() { Interval = 10_000 };
    private readonly Tastenkuerzel _kuerzel;
    private readonly InArbeit _inArbeit = new(Sitzungen.Eigene());
    private Programmfenster? _fenster;
    private FrageFenster? _frage;
    /// <summary>Endgültig nicht angekommen und noch nicht weggeklickt. Steht sonst nirgends mehr.</summary>
    private Zustellung? _gescheitert;
    private readonly HashSet<Guid> _geloescht = [];
    private bool _fragtGerade, _sendetGerade, _startGeprueft;
    private long _zuletztGesendet;
    private long _naechstesLebenszeichen, _naechsteAlte;
    private Guid? _hinweisZu;

    public Infobereich(Konfiguration konfiguration, Zustand zustand, Dienstverbindung dienst, Nachsender nachsender) {
        (_konfiguration, _zustand, _dienst, _nachsender) = (konfiguration, zustand, dienst, nachsender);
        _menue.Items.Add("Problem melden", null, (_, _) => Melden());
        _menue.Items.Add("Meine Meldung", null, (_, _) => LetzteZeigen());
        _menue.Items.Add("Dieser Computer", null, (_, _) => Oeffnen(f => f.Computer));
        _menue.Items.Add(new ToolStripSeparator());
        _menue.Items.Add("Beenden", null, (_, _) => ExitThread());
        _menue.Opening += (_, _) => {
            _menue.ForeColor = AppTheme.Text;
            _menue.Items[1].Text = OffeneFrage is not null ? "Rückfrage beantworten" : "Meine Meldung";
            _menue.Items[1].Enabled = _gescheitert is not null || _zustand.Meldungen.Count > 0 || _nachsender.Wartende().Count > 0;
        };
        _symbol = new NotifyIcon {
            Icon = Programmsymbol.Laden(), Text = "GetHelp (Strg+Alt+H)", ContextMenuStrip = _menue, Visible = true,
        };
        _symbol.MouseClick += (_, e) => {
            if (e.Button == MouseButtons.Left) {
                Angeklickt();
            }
        };
        _symbol.BalloonTipClicked += (_, _) => HinweisOeffnen();
        _kuerzel = new Tastenkuerzel(Melden);
        _takt.Tick += (_, _) => _inArbeit.Setzen(Beschaeftigt);
        _takt.Tick += async (_, _) => await Task.WhenAll(StatusAbfragenAsync(), NachsendenAsync(), LebenszeichenAsync());
        _takt.Start();
    }

    private GesendeteMeldung? OffeneFrage => Rueckfragen.Offene(_zustand.Meldungen, DateTime.UtcNow, _geloescht);

    private Programmfenster? Offenes => _fenster is { IsDisposed: false } ? _fenster : null;

    /// <summary>Jemand benutzt gerade ein Fenster, oder es steht Angefangenes darin. Dann wartet ein Update.</summary>
    private bool Beschaeftigt => Form.ActiveForm is not null || _sendetGerade
        || Offenes is { } f && (f.Melden.Angefangen || f.Melden.Sendet || f.Status.Angefangen || f.Status.Sendet)
        || OffeneKleine is { } k && (k.Angefangen || k.Sendet);

    private FrageFenster? OffeneKleine => _frage is { IsDisposed: false } ? _frage : null;

    /// <summary>Zuerst die offene Rückfrage. Steht sie schon da, geht es zu einer neuen Meldung.</summary>
    private void Angeklickt() {
        if (OffeneFrage is { } gefragt && Offenes?.Status.Angefangen != true && !StehtDa(gefragt.Id)) {
            StatusZeigen(gefragt.Id);
        } else {
            Melden();
        }
    }

    private bool ImFenster(Guid id) => Offenes is { } f && f.Status.MeldungId == id && f.Sichtbar(f.Status);

    private bool StehtDa(Guid id) => ImFenster(id) || OffeneKleine?.MeldungId == id;

    public void Melden() => Oeffnen(f => f.Melden);

    /// <summary>Legt das Fenster an, wenn es gerade keins gibt, und holt es mit dieser Seite nach vorn.</summary>
    private void Oeffnen(Func<Programmfenster, Seite> seite) {
        var fenster = Offenes ?? Anlegen();
        fenster.Zeigen(seite(fenster));
        fenster.NachVorn();
    }

    private Programmfenster Anlegen() {
        var melden = new MeldeSeite(_dienst, _nachsender, _zustand, _konfiguration);
        melden.Beendet += ergebnis => {
            _gescheitert = null;
            if (ergebnis.Ausgang is Ausgang.Angekommen or Ausgang.OhneBild) {
                StatusZeigen();
                if (ergebnis.Ausgang == Ausgang.OhneBild) {
                    BildFehltMelden();
                }
            } else {
                WartenZeigen(ergebnis);
            }
        };
        var warten = new WarteSeite(_konfiguration, _dienst, WartendeLoeschenAsync);
        warten.Schliessen += () => _gescheitert = null;
        _fenster = new Programmfenster(_konfiguration, melden, new StatusSeite(_konfiguration, WiederOeffnenAsync, AntwortenAsync), warten);
        _fenster.MeldungGewuenscht += LetzteZeigen;
        FragenZaehlen();
        return _fenster;
    }

    private void FragenZaehlen() => Offenes?.FragenZeigen(Rueckfragen.AlleOffenen(_zustand.Meldungen, DateTime.UtcNow, _geloescht).Count());

    private void HinweisOeffnen() {
        if (_hinweisZu is { } id) {
            StatusZeigen(id);
        } else {
            LetzteZeigen();
        }
    }

    /// <param name="zu">Die Meldung, die ein Klick auf den Hinweis öffnet.</param>
    private void Hinweisen(string text, ToolTipIcon art, Guid? zu = null, string? titel = null) {
        _hinweisZu = zu;
        _symbol.ShowBalloonTip(10_000, titel ?? _konfiguration.Betreuer, text, art);
    }

    private void LetzteZeigen() {
        if (OffeneFrage is { } gefragt) {
            StatusZeigen(gefragt.Id);
        } else if (_gescheitert is { } gescheitert) {
            WartenZeigen(gescheitert);
        } else if (_nachsender.Wartende() is [.., var wartet]) {
            WartenZeigen(new Zustellung(wartet, Ausgang.Wartet));
        } else {
            StatusZeigen();
        }
    }

    private void WartenZeigen(Zustellung z) {
        var seite = (Offenes ?? Anlegen()).Warten;
        if (z.Ausgang == Ausgang.Wartet) {
            seite.Warten(z.Meldung, z.Grund);
        } else {
            _gescheitert = z;
            seite.Gescheitert(z.Meldung, z.Grund);
        }
        Oeffnen(f => f.Warten);
    }

    private async Task WartendeLoeschenAsync(Guid id) {
        bool geloescht;
        try {
            geloescht = await _nachsender.LoeschenAsync(id);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            WartenZeigen(new Zustellung(_fenster!.Warten.Meldung!, Ausgang.Wartet, "Das Löschen hat nicht geklappt, bitte noch einmal versuchen."));
            return;
        }
        if (!geloescht) {
            StatusZeigen(); // Sie ist gerade noch angekommen.
        } else if (Offenes is { } f && f.Sichtbar(f.Warten)) {
            LetzteZeigen();
        }
    }

    private void BildFehltMelden() =>
        Hinweisen("Deine Meldung ist angekommen, das Bildschirmfoto aber nicht.", ToolTipIcon.Warning);

    private async Task NachsendenAsync() {
        if (_sendetGerade || (_zuletztGesendet != 0 && Environment.TickCount64 - _zuletztGesendet < Nachsendeabstand.TotalMilliseconds)) {
            return;
        }
        _sendetGerade = true;
        try {
            foreach (var z in await Task.Run(_nachsender.NachsendenAsync)) {
                Nachgesendet(z);
            }
        } finally {
            _sendetGerade = false;
            _zuletztGesendet = Environment.TickCount64;
        }
    }

    private async Task LebenszeichenAsync() {
        if (Environment.TickCount64 < _naechstesLebenszeichen) {
            return;
        }
        _naechstesLebenszeichen = Environment.TickCount64 + (long)TimeSpan.FromHours(1).TotalMilliseconds;
        if (await _dienst.LebenszeichenAsync()) {
            _naechstesLebenszeichen = Environment.TickCount64 + (long)TimeSpan.FromDays(1).TotalMilliseconds;
        }
    }

    private void Nachgesendet(Zustellung z) {
        var offen = Offenes is { } f && f.Sichtbar(f.Warten) && f.Warten.Meldung?.Meldung.Id == z.Meldung.Meldung.Id;
        if (z.Ausgang is Ausgang.Abgelehnt or Ausgang.Abgelaufen) {
            WartenZeigen(z);
        } else if (z.Ausgang == Ausgang.OhneBild) {
            BildFehltMelden();
        } else if (!offen) {
            Hinweisen("Deine Meldung ist jetzt angekommen.", ToolTipIcon.Info);
        }
        if (offen && z.Ausgang is (Ausgang.Angekommen or Ausgang.OhneBild)) {
            StatusZeigen(z.Meldung.Meldung.Id);
        }
    }

    /// <param name="id">Sonst die neueste.</param>
    private void StatusZeigen(Guid? id = null) {
        if (_zustand.Meldungen is not [var neueste, ..]) {
            Oeffnen(f => f.Leer);
            return;
        }
        var status = (Offenes ?? Anlegen()).Status;
        if (!status.Angefangen) { // Eine halb geschriebene Antwort geht vor.
            status.Zeigen(_zustand.Meldungen.FirstOrDefault(m => m.Id == id) ?? neueste);
            if (OffeneKleine is { Sendet: false } kleine && kleine.MeldungId == status.MeldungId) {
                status.EntwurfUebernehmen(kleine.Entwurf); // Was im kleinen Fenster schon dasteht, geht mit.
                kleine.SchliessenOhneRueckfrage();
            }
        }
        Oeffnen(f => f.Status);
    }

    /// <summary>Zeigt die Frage von selbst, ohne die Tastatur an sich zu ziehen.</summary>
    private void FrageZeigen(GesendeteMeldung meldung) {
        if (ImFenster(meldung.Id)) {
            Rahmen.NachVorn(_fenster!);
            return;
        }
        if (OffeneKleine is not { } kleine) {
            _frage = kleine = new FrageFenster(meldung, _konfiguration, AntwortenAsync);
            kleine.MeldungGewuenscht += id => StatusZeigen(id);
        } else if (kleine.MeldungId != meldung.Id) {
            if (kleine.Angefangen || kleine.Sendet) {
                return; // Wer gerade eine andere Frage beantwortet, sieht nur den Hinweis.
            }
            kleine.Zeigen(meldung);
        }
        Rahmen.NachVorn(kleine);
    }

    private async Task WiederOeffnenAsync(Guid id) {
        try {
            var auskunft = await _dienst.WiederOeffnenAsync(id);
            Uebernehmen(_zustand.Meldungen.First(m => m.Id == id), auskunft);
        } catch (DienstFehler e) {
            Offenes?.Status.Fehler($"{e.Message} Bitte anrufen: {_konfiguration.Telefon}");
        }
    }

    /// <returns>Den Grund, wenn es nicht geklappt hat.</returns>
    private async Task<string?> AntwortenAsync(Guid id, NeueNachricht antwort) {
        try {
            var auskunft = await _dienst.AntwortenAsync(id, antwort);
            if (_zustand.Meldungen.FirstOrDefault(m => m.Id == id) is { } meldung) {
                Uebernehmen(meldung, auskunft);
            }
            return null;
        } catch (DienstFehler e) {
            return $"{(e.Status == HttpStatusCode.Conflict ? "Hier geht keine Antwort mehr." : e.Message)} Bitte anrufen: {_konfiguration.Telefon}";
        }
    }

    private async Task StatusAbfragenAsync() {
        if (_fragtGerade) {
            return;
        }
        _fragtGerade = true;
        try {
            var auchAlte = Environment.TickCount64 >= _naechsteAlte;
            if (auchAlte) {
                _naechsteAlte = Environment.TickCount64 + (long)TimeSpan.FromMinutes(30).TotalMilliseconds;
            }
            foreach (var meldung in Rueckfragen.Abzufragen(_zustand.Meldungen, DateTime.UtcNow, auchAlte)) {
                try {
                    var auskunft = await _dienst.AuskunftAsync(meldung.Id, Rueckfragen.Letzte(meldung.Auskunft));
                    // Ging inzwischen eine Antwort hinaus, ist diese Auskunft womöglich schon überholt.
                    if (_zustand.Meldungen.Any(m => ReferenceEquals(m, meldung))) {
                        Uebernehmen(meldung, auskunft);
                    }
                } catch (DienstFehler e) when (e.Status is not null and not HttpStatusCode.Unauthorized) {
                    // Etwa beim Betreuer gelöscht. Die anderen Meldungen gehen trotzdem weiter.
                    if (e.Status == HttpStatusCode.NotFound) {
                        _geloescht.Add(meldung.Id);
                        FragenZaehlen();
                    }
                }
            }
        } catch (DienstFehler) {
            // Der zuletzt bekannte Stand bleibt stehen, in zehn Sekunden kommt der nächste Versuch.
        } finally {
            _fragtGerade = false;
        }
        AbgemeldetZeigen();
        // Erst nach der Abfrage: Vielleicht ist die Meldung inzwischen erledigt oder gelöscht.
        if (!_startGeprueft) {
            _startGeprueft = true;
            if (OffeneFrage is { } gefragt) {
                FrageZeigen(gefragt);
            }
        }
    }

    /// <summary>Kennt der Server den Arbeitsplatz nicht mehr, sind die Meldungen vergessen. Dann darf auch kein Fenster sie noch zeigen.</summary>
    private void AbgemeldetZeigen() {
        if (_zustand.Meldungen.Count > 0) {
            return;
        }
        OffeneKleine?.SchliessenOhneRueckfrage();
        if (Offenes is { Status.MeldungId: not null } fenster) {
            fenster.Status.Leeren();
            FragenZaehlen();
            if (fenster.Sichtbar(fenster.Status)) {
                fenster.Zeigen(fenster.Leer);
            }
        }
    }

    private void Uebernehmen(GesendeteMeldung meldung, MeldungAuskunft auskunft) {
        if (Rueckfragen.Gleich(auskunft, meldung.Auskunft)) {
            return;
        }
        var neu = meldung with { Auskunft = auskunft };
        _zustand.Merken(neu);
        FragenZaehlen();
        if (Offenes?.Status is { } status && status.MeldungId == neu.Id) {
            status.Zeigen(neu);
        }
        // Vor dem Übernehmen merken: Ist die Frage beantwortet, schließt sich das kleine Fenster dabei.
        var stehtDa = StehtDa(neu.Id);
        if (OffeneKleine is { } kleine && kleine.MeldungId == neu.Id) {
            kleine.Zeigen(neu);
        }
        if (Rueckfragen.Neue(meldung.Auskunft, auskunft) is { } frage) {
            // Wer das Fenster gerade benutzt, sieht die Frage schon.
            if (!stehtDa || Form.ActiveForm is null) {
                FrageZeigen(neu);
                Hinweisen(Rueckfragen.Kurz(frage), ToolTipIcon.Info, neu.Id, $"Rückfrage von {_konfiguration.Betreuer}");
            }
        } else if (!stehtDa) {
            Hinweisen(Statustext.Zu(auskunft), ToolTipIcon.Info, neu.Id);
        }
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            _takt.Dispose();
            _kuerzel.Dispose();
            _inArbeit.Dispose();
            _symbol.Dispose();
            _menue.Dispose();
            _fenster?.Dispose();
            _frage?.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>Strg+Alt+H im ganzen System. Hat ein anderes Programm die Tasten belegt, bleibt nur das Symbol.</summary>
    private sealed partial class Tastenkuerzel : NativeWindow, IDisposable {
        private const int WmHotkey = 0x0312;
        private const uint StrgAltOhneWiederholung = 0x0001 | 0x0002 | 0x4000;
        private readonly Action _gedrueckt;

        public Tastenkuerzel(Action gedrueckt) {
            _gedrueckt = gedrueckt;
            CreateHandle(new CreateParams());
            RegisterHotKey(Handle, 1, StrgAltOhneWiederholung, (uint)Keys.H);
        }

        protected override void WndProc(ref Message m) {
            if (m.Msg == WmHotkey) {
                _gedrueckt();
            }
            base.WndProc(ref m);
        }

        public void Dispose() {
            UnregisterHotKey(Handle, 1);
            DestroyHandle();
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(IntPtr fenster, int id, uint zusatztasten, uint taste);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterHotKey(IntPtr fenster, int id);
    }
}
