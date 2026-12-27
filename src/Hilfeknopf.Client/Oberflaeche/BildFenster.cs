using System.Drawing.Imaging;
using Hilfeknopf.Vertrag;

namespace Hilfeknopf.Client.Oberflaeche;

/// <summary>Zeigt das Bildschirmfoto vor dem Senden. Mit gezogener Maus wird geschwärzt.</summary>
internal sealed class BildFenster : FuturisticForm {
    private readonly Bitmap _original;
    private readonly List<Rectangle> _schwarz = [];
    private readonly Leinwand _leinwand;
    private Rectangle _neu;
    private Point _start;

    /// <summary>Das Bild mit fest eingerechneten Schwärzungen, wenn der Kunde zugestimmt hat.</summary>
    public byte[]? Ergebnis { get; private set; }

    public BildFenster(Bitmap original) {
        _original = original;
        Text = CaptionSubtitle = "Bildschirmfoto prüfen";
        ClientSize = new Size(960, 640);
        StartPosition = FormStartPosition.CenterScreen;
        Font = Ui.BaseFont;
        ShowInTaskbar = false;
        EnableMinimizeButton = false;

        Ui.PageHeader(this, "Bildschirmfoto prüfen", "Ziehe mit der Maus über alles, was nicht mitgeschickt werden soll.");
        _leinwand = new Leinwand { Location = new Point(24, 78), Size = new Size(912, 498), Cursor = Cursors.Cross };
        _leinwand.Paint += Zeichnen;
        _leinwand.MouseDown += (_, e) => _start = InsBild(e.Location);
        _leinwand.MouseMove += (_, e) => {
            if (e.Button == MouseButtons.Left) {
                Ziehen(e.Location);
            }
        };
        _leinwand.MouseUp += (_, e) => {
            // Bei schnellem Ziehen fehlt die letzte Bewegung; ohne diese Zeile bliebe dort ein Rest sichtbar.
            Ziehen(e.Location);
            if (_neu is { Width: > 2, Height: > 2 }) {
                _schwarz.Add(_neu);
            }
            _neu = Rectangle.Empty;
            _leinwand.Invalidate();
        };
        Controls.Add(_leinwand);

        var uebernehmen = Ui.Button(this, "Bild mitschicken", 150, ButtonKind.Primary);
        uebernehmen.Location = new Point(666, 590);
        uebernehmen.Click += (_, _) => {
            Ergebnis = Verkleinert(Geschwaerzt(_original, _schwarz));
            DialogResult = DialogResult.OK;
        };
        var zurueck = Ui.Button(this, "Letzte Schwärzung zurück", 200);
        zurueck.Location = new Point(24, 590);
        zurueck.Click += (_, _) => {
            if (_schwarz.Count > 0) {
                _schwarz.RemoveAt(_schwarz.Count - 1);
                _leinwand.Invalidate();
            }
        };
        var ohne = Ui.Button(this, "Ohne Bild", 110);
        ohne.Location = new Point(826, 590);
        ohne.DialogResult = DialogResult.Cancel;
        CancelButton = ohne;
    }

    /// <summary>Alle Bildschirme zusammen.</summary>
    public static Bitmap Aufnehmen() {
        var flaeche = SystemInformation.VirtualScreen;
        var bild = new Bitmap(flaeche.Width, flaeche.Height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(bild);
        g.CopyFromScreen(flaeche.Location, Point.Empty, flaeche.Size);
        return bild;
    }

    /// <summary>Malt die Flächen in die Bildpunkte. Darunter bleibt nichts zurück, was sich wiederherstellen ließe.</summary>
    internal static Bitmap Geschwaerzt(Bitmap original, IEnumerable<Rectangle> flaechen) {
        var bild = new Bitmap(original.Width, original.Height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(bild);
        g.DrawImage(original, new Rectangle(Point.Empty, original.Size), new Rectangle(Point.Empty, original.Size), GraphicsUnit.Pixel);
        foreach (var flaeche in flaechen) {
            g.FillRectangle(Brushes.Black, flaeche);
        }
        return bild;
    }

    /// <summary>PNG, solange es unter die Grenze des Servers passt, sonst JPEG und zur Not kleiner.</summary>
    internal static byte[] Verkleinert(Bitmap bild) {
        using (bild) {
            var daten = Als(bild, ImageFormat.Png);
            for (var teiler = 1; daten.Length > Grenzen.ScreenshotBytes || (long)bild.Width * bild.Height / teiler / teiler > Grenzen.ScreenshotBildpunkte; teiler++) {
                using var kleiner = new Bitmap(bild, Math.Max(1, bild.Width / teiler), Math.Max(1, bild.Height / teiler));
                daten = Als(kleiner, ImageFormat.Jpeg);
            }
            return daten;
        }
    }

    private static byte[] Als(Bitmap bild, ImageFormat format) {
        using var puffer = new MemoryStream();
        bild.Save(puffer, format);
        return puffer.ToArray();
    }

    private RectangleF Ausschnitt() {
        var faktor = Math.Min((float)_leinwand.Width / _original.Width, (float)_leinwand.Height / _original.Height);
        var (breite, hoehe) = (_original.Width * faktor, _original.Height * faktor);
        return new RectangleF((_leinwand.Width - breite) / 2, (_leinwand.Height - hoehe) / 2, breite, hoehe);
    }

    private Point InsBild(Point maus) {
        var a = Ausschnitt();
        return new Point(
            Math.Clamp((int)((maus.X - a.X) * _original.Width / a.Width), 0, _original.Width),
            Math.Clamp((int)((maus.Y - a.Y) * _original.Height / a.Height), 0, _original.Height));
    }

    private void Ziehen(Point maus) {
        var p = InsBild(maus);
        _neu = Rectangle.FromLTRB(Math.Min(p.X, _start.X), Math.Min(p.Y, _start.Y), Math.Max(p.X, _start.X), Math.Max(p.Y, _start.Y));
        _leinwand.Invalidate();
    }

    private void Zeichnen(object? sender, PaintEventArgs e) {
        var a = Ausschnitt();
        e.Graphics.DrawImage(_original, a);
        var faktor = a.Width / _original.Width;
        foreach (var r in _schwarz.Append(_neu)) {
            e.Graphics.FillRectangle(Brushes.Black, a.X + r.X * faktor, a.Y + r.Y * faktor, r.Width * faktor, r.Height * faktor);
        }
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            _original.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class Leinwand : Panel {
        public Leinwand() => DoubleBuffered = true;
    }
}
