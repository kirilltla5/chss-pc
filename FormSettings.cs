using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ЧССПк;

internal class Theme { public string Name = ""; public Color Main, Dim, Second, Bg, Panel, Warn, Danger, Text; }

internal static class Palate
{
    internal static readonly Theme[] Themes =
    {
        new Theme { Name = "ЗЕЛЁНЫЙ", Main = Color.FromArgb(57,255,120), Dim = Color.FromArgb(24,100,50), Second = Color.FromArgb(0,220,255), Bg = Color.FromArgb(2,8,5), Panel = Color.FromArgb(7,20,12), Warn = Color.FromArgb(255,190,0), Danger = Color.FromArgb(255,70,70), Text = Color.FromArgb(185,255,205) },
        new Theme { Name = "ЯНТАРНЫЙ", Main = Color.FromArgb(255,176,0), Dim = Color.FromArgb(120,76,12), Second = Color.FromArgb(120,220,255), Bg = Color.FromArgb(10,6,0), Panel = Color.FromArgb(22,14,3), Warn = Color.FromArgb(255,220,80), Danger = Color.FromArgb(255,80,60), Text = Color.FromArgb(255,225,170) },
        new Theme { Name = "ЛАЗУРНЫЙ", Main = Color.FromArgb(64,190,255), Dim = Color.FromArgb(20,70,110), Second = Color.FromArgb(120,255,190), Bg = Color.FromArgb(2,6,10), Panel = Color.FromArgb(6,15,24), Warn = Color.FromArgb(255,190,0), Danger = Color.FromArgb(255,80,80), Text = Color.FromArgb(180,225,255) }
    };
}

public class FormSettings : Form
{
    private readonly Form1 o;
    private Theme T => Palate.Themes[o.ThemeIdx];
    private readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer { Interval = 20 };
    private double t; private bool closing; private int fx, fy;
    private int hover = -1, down = -1, sliderDrag = -1;
    private DateTime flashUntil; private string flashMsg = "";

    public FormSettings(Form1 owner)
    {
        o = owner; Owner = owner;
        Text = "Настройки"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; ShowInTaskbar = false;
        ClientSize = new Size(280, 356); TopMost = true; Opacity = 0; Visible = false;
        BackColor = Color.FromArgb(8, 12, 9); DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        KeyPreview = true;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) RequestClose(); };
        using (var path = RoundRect(new Rectangle(0, 0, 280, 356), 14)) Region = new Region(path);

        MouseDown += (s, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            var sr = SliderRects();
            for (int i = 0; i < 2; i++) if (sr[i].Contains(e.Location)) { sliderDrag = i; SetSlider(i, e.X); Capture = true; return; }
            int h = HitBtn(e.Location);
            if (h >= 0) { down = h; Capture = true; }
        };
        MouseMove += (s, e) =>
        {
            if (sliderDrag >= 0) { SetSlider(sliderDrag, e.X); return; }
            int h = HitBtn(e.Location);
            if (h < 0) { var sr = SliderRects(); for (int i = 0; i < 2; i++) if (sr[i].Contains(e.Location)) h = 100 + i; }
            if (h != hover) { hover = h; Invalidate(); }
        };
        MouseUp += (s, e) =>
        {
            if (down >= 0) { if (HitBtn(e.Location) == down) Act(down); down = -1; }
            sliderDrag = -1; Capture = false;
        };
        MouseLeave += (s, e) => { if (hover != -1) { hover = -1; Invalidate(); } };

        anim.Tick += (s, e) => Step(); anim.Start();
    }

    public bool IsClosing => closing;
    public void OpenAt(int x, int y) { fx = x; fy = y; closing = false; t = 0; Opacity = 0; Location = new Point(x, y + 70); Visible = true; BringToFront(); Invalidate(); }
    public void Follow(int x, int y) { fx = x; fy = y; }
    public void RequestClose() { closing = true; }
    public void RefreshTheme() { Invalidate(); }
    public void RefreshAll() { Invalidate(); }
    public void FlashExport(string msg) { flashUntil = DateTime.Now.AddSeconds(3); flashMsg = msg; Invalidate(); }
    public void Sync()
    {
        if (flashUntil != default && DateTime.Now > flashUntil) flashUntil = default;
        Invalidate();
    }

    private void Step()
    {
        if (!Visible) return;
        double target = closing ? 0 : 1;
        t += (target - t) * 0.22;
        if (closing && t < 0.01) { t = 0; Opacity = 0; Visible = false; return; }
        if (!closing && t > 0.99) t = 1;
        double ease = t * t * (3 - 2 * t);
        Opacity = ease;
        Location = new Point(fx, fy + (int)((1 - ease) * 70));
    }

    private Rectangle[] UiRects() => new[]
    {
        new Rectangle(248, 4, 24, 18),
        new Rectangle(8, 84, 264, 22),
        new Rectangle(8, 108, 264, 22),
        new Rectangle(8, 188, 264, 22),
        new Rectangle(8, 232, 128, 22),
        new Rectangle(144, 232, 128, 22),
        new Rectangle(8, 256, 264, 22),
        new Rectangle(8, 280, 264, 22),
        new Rectangle(8, 304, 264, 22)
    };
    private Rectangle[] SliderRects() => new[] { new Rectangle(8, 64, 264, 16), new Rectangle(8, 168, 264, 16) };

    private string[] UiLabels() => new[]
    {
        "X",
        "СЕТКА: " + (o.GridOnV ? "ВКЛ" : "ВЫКЛ"),
        "ТЕМА: " + o.ThemeName,
        "ЗВУК: " + (o.SoundOnV ? "ВКЛ" : "ВЫКЛ"),
        "ПОВЕРХ: " + (o.TopV ? "ВКЛ" : "ВЫКЛ"),
        "ПИН: " + (o.PinnedV ? "ВКЛ" : "ВЫКЛ"),
        o.PausedV ? "ПУСК" : "ПАУЗА",
        flashUntil != default ? flashMsg : "СОХРАНИТЬ КАДР PNG",
        "СБРОС НАСТРОЕК"
    };

    private int HitBtn(Point p) { var rr = UiRects(); for (int i = 0; i < rr.Length; i++) if (rr[i].Contains(p)) return i; return -1; }

    private void SetSlider(int i, int x)
    {
        var r = SliderRects()[i];
        float tt = Math.Max(0, Math.Min(1, (x - r.X - 5) / (float)(r.Width - 11)));
        if (i == 0) o.GridStepV = 8 + (int)Math.Round(tt * 16);
        else o.VolumeV = (int)Math.Round(tt * 10);
        Invalidate();
    }

    private void Act(int i)
    {
        switch (i)
        {
            case 0: RequestClose(); break;
            case 1: o.GridOnV = !o.GridOnV; break;
            case 2: o.ThemeIdx = (o.ThemeIdx + 1) % Palate.Themes.Length; break;
            case 3: o.SoundOnV = !o.SoundOnV; break;
            case 4: o.TopV = !o.TopV; break;
            case 5: o.PinnedV = !o.PinnedV; break;
            case 6: o.PausedV = !o.PausedV; break;
            case 7: o.DoExport(); break;
            case 8: o.DoReset(); break;
        }
        Invalidate();
    }

    private static GraphicsPath RoundRect(Rectangle r, int d)
    {
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
    private static Color Lighten(Color c) => Color.FromArgb(Math.Min(255, c.R + 14), Math.Min(255, c.G + 14), Math.Min(255, c.B + 14));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(T.Bg);
        using var fTitle = new Font("Consolas", 10F, FontStyle.Bold);
        using var fSec = new Font("Consolas", 8F, FontStyle.Bold);
        using var fCap = new Font("Consolas", 8F);
        using var fBtn = new Font("Consolas", 9F, FontStyle.Bold);
        using var fHint = new Font("Consolas", 7.5F);

        using (var hb = new SolidBrush(T.Panel)) g.FillRectangle(hb, 0, 0, Width, 26);
        TextRenderer.DrawText(g, "НАСТРОЙКИ", fTitle, new Rectangle(12, 0, 200, 26), T.Main, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        TextRenderer.DrawText(g, "— ВИД —", fSec, new Rectangle(8, 32, 264, 16), T.Dim, TextFormatFlags.Left);
        TextRenderer.DrawText(g, "— ЗВУК —", fSec, new Rectangle(8, 136, 264, 16), T.Dim, TextFormatFlags.Left);
        TextRenderer.DrawText(g, "— ОКНО —", fSec, new Rectangle(8, 216, 264, 16), T.Dim, TextFormatFlags.Left);

        PaintSlider(g, fCap, 0, "ШАГ СЕТКИ", o.GridStepV, 8, 24, o.GridStepV + " px", 48);
        PaintSlider(g, fCap, 1, "ГРОМКОСТЬ БИПА", o.VolumeV, 0, 10, o.VolumeV + " / 10", 152);

        var rr = UiRects(); var labs = UiLabels();
        for (int i = 0; i < rr.Length; i++)
        {
            bool off = (i == 1 && !o.GridOnV) || (i == 3 && !o.SoundOnV) || (i == 4 && !o.TopV) || (i == 5 && !o.PinnedV);
            using var fb = new SolidBrush(hover == i ? Lighten(T.Panel) : T.Panel);
            g.FillRectangle(fb, rr[i]);
            using var ep = new Pen(i == 0 ? T.Danger : hover == i ? T.Main : T.Dim);
            g.DrawRectangle(ep, rr[i]);
            Color lc = i == 0 ? T.Danger : off ? T.Dim : T.Main;
            TextRenderer.DrawText(g, labs[i], fBtn, rr[i], lc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        TextRenderer.DrawText(g, "ЧСС = ЦП · SpO2 = СВОБОДА ОЗУ · ЛЕНТА 100 px/s\n⚙ / Esc / X ЗАКРЫВАЮТ · УХОДИТ ВМЕСТЕ С МОНИТОРОМ", fHint, new Rectangle(8, 330, 264, 24), Color.FromArgb(160, T.Text), TextFormatFlags.WordBreak);
        using var bp = new Pen(T.Dim);
        using var gp = RoundRect(new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1), 14);
        g.DrawPath(bp, gp);
    }

    private void PaintSlider(Graphics g, Font f, int i, string cap, int val, int min, int max, string valText, int y)
    {
        TextRenderer.DrawText(g, cap, f, new Rectangle(8, y, 150, 14), T.Text, TextFormatFlags.Left);
        TextRenderer.DrawText(g, valText, f, new Rectangle(160, y, 112, 14), T.Main, TextFormatFlags.Right);
        var r = SliderRects()[i];
        int yy = r.Y + 8, x0 = r.X + 5, x1 = r.Right - 6;
        using var tp = new Pen(T.Dim, 2); g.DrawLine(tp, x0, yy, x1, yy);
        float tt = (val - min) / (float)(max - min); int fx2 = x0 + (int)((x1 - x0) * tt);
        using var fp = new Pen(Color.FromArgb(150, T.Main), 2); g.DrawLine(fp, x0, yy, fx2, yy);
        bool hot = hover == 100 + i || sliderDrag == i;
        using var gp2 = new Pen(Color.FromArgb(hot ? 140 : 70, T.Main), 3); g.DrawRectangle(gp2, fx2 - 4, yy - 7, 8, 14);
        using var tb = new SolidBrush(T.Main); g.FillRectangle(tb, fx2 - 3, yy - 6, 6, 12);
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { anim.Stop(); anim.Dispose(); base.OnFormClosed(e); }
}
