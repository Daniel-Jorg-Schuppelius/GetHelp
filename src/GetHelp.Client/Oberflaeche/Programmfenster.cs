using GetHelp.Client.Dienst;

namespace GetHelp.Client.Oberflaeche;

/// <summary>Das Fenster des Programms: Seitenleiste mit Logo, drei Seiten und eine Fußzeile, die immer die Telefonnummer zeigt.</summary>
internal sealed class Programmfenster : FuturisticForm {
    private readonly Seite[] _seiten;
    private Seite _aktuell;
    private NavItem? _navMelden, _navMeldung, _navComputer;
    private int _fragen;

    public MeldeSeite Melden { get; }
    public StatusSeite Status { get; }
    public WarteSeite Warten { get; }
    public LeereSeite Leer { get; } = new();
    public SystemSeite Computer { get; } = new();

    /// <summary>Der Kunde will seine Meldung sehen. Welche das ist, weiß der <see cref="Infobereich"/>.</summary>
    public event Action? MeldungGewuenscht;

    public Programmfenster(Konfiguration konfiguration, MeldeSeite melden, StatusSeite status, WarteSeite warten) {
        (Melden, Status, Warten) = (melden, status, warten);
        Text = "GetHelp";
        CaptionSubtitle = "Problem melden, Hilfe bekommen";
        Font = Ui.BaseFont;
        Icon = Programmsymbol.Laden();
        ClientSize = new Size(802, 697);
        StartPosition = FormStartPosition.CenterScreen;
        EnableSidebar = EnableMaximizeButton = AllowResize = true;
        ResizeMinimum = new Size(880, 640);
        SidebarLogo = Programmsymbol.Logo;

        _seiten = [Melden, Status, Warten, Leer, Computer];
        _aktuell = Melden;
        Controls.AddRange(_seiten);
        FooterControl = Rahmen.Fusszeile(802, new Label { Text = konfiguration.Betreuer }, new Label { Text = $"Telefon {konfiguration.Telefon}" });
        Controls.Add(FooterControl);

        Melden.Verworfen += () => {
            Melden.Leeren();
            Close();
            if (!IsDisposed) {
                Melden.Vorbereiten(); // Eine angefangene Antwort hat das Schließen verhindert.
            }
        };
        Leer.MeldenGewuenscht += () => Zeigen(Melden);
        Status.Schliessen += Close;
        Warten.Schliessen += Close;
        Zeigen(Melden);
    }

    /// <summary>Diese Seite hat der Kunde gerade vor sich, nicht nur im minimierten Fenster.</summary>
    public bool Sichtbar(Seite seite) => !IsDisposed && Visible && WindowState != FormWindowState.Minimized && _aktuell == seite;

    public void Zeigen(Seite seite) {
        _aktuell = seite;
        seite.Visible = true; // Erst die neue, sonst blitzt der leere Hintergrund auf.
        foreach (var andere in _seiten.Where(s => s != seite)) {
            andere.Visible = false;
        }
        Hervorheben();
        if (Visible) {
            SeiteOeffnen();
        }
    }

    /// <summary>So viele Rückfragen warten auf eine Antwort.</summary>
    public void FragenZeigen(int zahl) {
        _fragen = zahl;
        if (_navMeldung is not null) {
            _navMeldung.Count = zahl;
        }
    }

    public void NachVorn() {
        if (!Visible) {
            Show();
        }
        if (WindowState == FormWindowState.Minimized) {
            WindowState = FormWindowState.Normal;
        }
        Activate();
    }

    protected override void OnLoad(EventArgs e) {
        base.OnLoad(e);
        foreach (var seite in _seiten) {
            // Nur beim Melden braucht die Liste der Haken die volle Höhe.
            seite.ScrollenAb(new Size(670, seite == Melden ? 634 : 540));
        }
        _navMelden = AddNavItem(IconKind.Chat, "Problem melden", (_, _) => Zeigen(Melden));
        _navMeldung = AddNavItem(IconKind.Document, "Meine Meldung", (_, _) => MeldungGewuenscht?.Invoke());
        _navComputer = AddNavItem(IconKind.Monitor, "Dieser Computer", (_, _) => Zeigen(Computer));
        FragenZeigen(_fragen);
        Hervorheben();
        CenterToScreen();
    }

    protected override void OnShown(EventArgs e) {
        base.OnShown(e);
        SeiteOeffnen();
    }

    protected override void OnActivated(EventArgs e) {
        base.OnActivated(e);
        Rahmen.ImmerOben(this, false);
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        var offen = Status.Angefangen ? "Deine Antwort" : Melden.Angefangen ? "Deine Meldung" : null;
        if (e.CloseReason == CloseReason.UserClosing && offen is not null && AppDialog.Show(this,
                $"{offen} ist noch nicht gesendet. Trotzdem schließen?", "GetHelp", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) {
            e.Cancel = true;
        }
        base.OnFormClosing(e);
    }

    private void Hervorheben() =>
        SelectNavItem(_aktuell == Melden ? _navMelden : _aktuell == Computer ? _navComputer : _navMeldung);

    private void SeiteOeffnen() {
        _aktuell.Eingabe?.Select();
        if (_aktuell == Melden) {
            Melden.Vorbereiten();
        } else if (_aktuell == Computer) {
            Computer.Lesen();
        } else if (_aktuell == Warten) {
            Warten.VerbindungPruefen();
        } else if (_aktuell == Status) {
            Status.AnsEnde();
        }
    }
}

/// <summary>"Meine Meldung", solange es keine gibt.</summary>
internal sealed class LeereSeite : Seite {
    public event Action? MeldenGewuenscht;

    public LeereSeite() {
        Rahmen.Seitenkopf(this, "Noch keine Meldung", "Hier steht später, ob deine Meldung gelesen ist und wann der Rückruf kommt.");
        var melden = Ui.Button(this, "Problem melden", 150, ButtonKind.Primary);
        melden.Location = new Point(24, 90);
        melden.Click += (_, _) => MeldenGewuenscht?.Invoke();
    }
}
