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

internal class TSlider : Control
{
    public int Min, Max, Val; public Color Main, Dim, Bg; public event Action<int>? Changed;
    public TSlider() { Height = 16; DoubleBuffered = true; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Bg);
        int y = Height / 2, x0 = 5, x1 = Width - 6;
        using var tp = new Pen(Dim, 2); g.DrawLine(tp, x0, y, x1, y);
        float t = (Val - Min) / (float)(Max - Min); int fx = x0 + (int)((x1 - x0) * t);
        using var fp = new Pen(Color.FromArgb(150, Main), 2); g.DrawLine(fp, x0, y, fx, y);
        using var gp = new Pen(Color.FromArgb(70, Main), 3); g.DrawRectangle(gp, fx - 4, y - 7, 8, 14);
        using var tb = new SolidBrush(Main); g.FillRectangle(tb, fx - 3, y - 6, 6, 12);
    }
    private void Set(Point p) { int x0 = 5, x1 = Width - 6; float t = Math.Max(0, Math.Min(1, (p.X - x0) / (float)(x1 - x0))); int v = Min + (int)Math.Round(t * (Max - Min)); if (v != Val) { Val = v; Changed?.Invoke(Val); Invalidate(); } }
    protected override void OnMouseDown(MouseEventArgs e) { Capture = true; Set(e.Location); }
    protected override void OnMouseMove(MouseEventArgs e) { if (Capture) Set(e.Location); }
    protected override void OnMouseUp(MouseEventArgs e) { Capture = false; }
}

public class FormSettings : Form
{
    private readonly Form1 o;
    private Theme T => Palate.Themes[o.ThemeIdx];
    private Panel head = null!, body = null!;
    private Label title = null!, hint = null!;
    private Button bClose = null!, bGrid = null!, bSound = null!, bTop = null!, bPin = null!, bPause = null!, bTheme = null!, bExport = null!, bReset = null!;
    private TSlider sGrid = null!, sVol = null!;
    private Label vGrid = null!, vVol = null!;
    private bool drag; private Point doff;
    private DateTime flashUntil;

    public FormSettings(Form1 owner)
    {
        o = owner; Text = "Настройки"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(260, 338); BackColor = Color.FromArgb(8, 12, 9); Font = new Font("Consolas", 9F); DoubleBuffered = true;
        var wa = Screen.FromHandle(o.Handle).WorkingArea; Location = new Point(Math.Max(wa.Left, wa.Right - 280), wa.Top + 40);

        head = new Panel { Bounds = new Rectangle(0, 0, 260, 26) };
        title = new Label { Text = "НАСТРОЙКИ", AutoSize = false, Bounds = new Rectangle(8, 4, 200, 18), TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Consolas", 10F, FontStyle.Bold) };
        bClose = MkBtn("X", 24); bClose.Bounds = new Rectangle(230, 3, 24, 20);
        head.Controls.AddRange(new Control[] { title, bClose });
        body = new Panel { Bounds = new Rectangle(0, 26, 260, 312) };
        Controls.Add(body); Controls.Add(head);

        int y = 8;
        sGrid = Slider("ШАГ СЕТКИ", 8, 24, o.GridStepV, v => v + " px", v => { o.GridStepV = v; }, ref y, out vGrid);
        bGrid = MkBtn("", 244); bGrid.Bounds = new Rectangle(8, y, 244, 24); y += 28;
        bTheme = MkBtn("", 244); bTheme.Bounds = new Rectangle(8, y, 244, 24); y += 30;
        sVol = Slider("ГРОМКОСТЬ БИПА", 0, 10, o.VolumeV, v => v + " / 10", v => { o.VolumeV = v; }, ref y, out vVol);
        bSound = MkBtn("", 244); bSound.Bounds = new Rectangle(8, y, 244, 24); y += 28;
        bTop = MkBtn("", 120); bTop.Bounds = new Rectangle(8, y, 120, 24);
        bPin = MkBtn("", 116); bPin.Bounds = new Rectangle(132, y, 116, 24); y += 28;
        bPause = MkBtn("", 244); bPause.Bounds = new Rectangle(8, y, 244, 24); y += 28;
        bExport = MkBtn("СОХРАНИТЬ КАДР PNG", 244); bExport.Bounds = new Rectangle(8, y, 244, 24); y += 28;
        bReset = MkBtn("СБРОС НАСТРОЕК", 244); bReset.Bounds = new Rectangle(8, y, 244, 24); y += 30;
        hint = new Label { AutoSize = false, Bounds = new Rectangle(8, y, 244, 40), Font = new Font("Consolas", 7.5F) };

        body.Controls.AddRange(new Control[] { bGrid, bTheme, bSound, bTop, bPin, bPause, bExport, bReset, hint });

        bClose.Click += (s, e) => Hide();
        bGrid.Click += (s, e) => { o.GridOnV = !o.GridOnV; };
        bTheme.Click += (s, e) => { o.ThemeIdx = (o.ThemeIdx + 1) % Palate.Themes.Length; };
        bSound.Click += (s, e) => { o.SoundOnV = !o.SoundOnV; };
        bTop.Click += (s, e) => { o.TopV = !o.TopV; };
        bPin.Click += (s, e) => { o.PinnedV = !o.PinnedV; };
        bPause.Click += (s, e) => { o.PausedV = !o.PausedV; };
        bExport.Click += (s, e) => o.DoExport();
        bReset.Click += (s, e) => o.DoReset();

        foreach (Control c in new Control[] { this, head, title, body }) { c.MouseDown += Dn; c.MouseMove += Mv; c.MouseUp += Up; }
        var tm = new System.Windows.Forms.Timer { Interval = 100 }; tm.Tick += (s, e) => { if (flashUntil != default && DateTime.Now > flashUntil) { flashUntil = default; Sync(); } }; tm.Start();
        ApplyTheme();
    }

    private TSlider Slider(string cap, int min, int max, int val, Func<int, string> fmt, Action<int> apply, ref int y, out Label value)
    {
        var c = new Label { Text = cap, AutoSize = false, Bounds = new Rectangle(8, y, 130, 14), Font = new Font("Consolas", 8F) };
        value = new Label { Text = fmt(val), AutoSize = false, TextAlign = ContentAlignment.MiddleRight, Bounds = new Rectangle(140, y, 112, 14), Font = new Font("Consolas", 8F) };
        var s = new TSlider { Min = min, Max = max, Val = val, Bounds = new Rectangle(6, y + 15, 248, 16) };
        var v = value; s.Changed += n => { apply(n); v.Text = fmt(n); };
        body.Controls.Add(c); body.Controls.Add(value); body.Controls.Add(s); y += 34; return s;
    }
    private Button MkBtn(string text, int w) { var b = new Button { Text = text, Width = w, Height = 24, FlatStyle = FlatStyle.Flat, TabStop = false, Font = new Font("Consolas", 9F, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter, Padding = new Padding(0) }; b.FlatAppearance.BorderSize = 1; b.MouseEnter += (s, e) => b.BackColor = Lighten(T.Panel); b.MouseLeave += (s, e) => b.BackColor = T.Panel; return b; }
    private static Color Lighten(Color c) => Color.FromArgb(Math.Min(255, c.R + 14), Math.Min(255, c.G + 14), Math.Min(255, c.B + 14));

    private void Dn(object? s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) { drag = true; ((Control)s!).Capture = true; doff = new Point(Cursor.Position.X - Left, Cursor.Position.Y - Top); } }
    private void Mv(object? s, MouseEventArgs e) { if (drag) Location = new Point(Cursor.Position.X - doff.X, Cursor.Position.Y - doff.Y); }
    private void Up(object? s, MouseEventArgs e) { drag = false; ((Control)s!).Capture = false; }

    public void RefreshTheme() { ApplyTheme(); }
    public void RefreshAll() { sGrid.Val = o.GridStepV; vGrid.Text = o.GridStepV + " px"; sVol.Val = o.VolumeV; vVol.Text = o.VolumeV + " / 10"; sGrid.Invalidate(); sVol.Invalidate(); Sync(); }
    public void FlashExport(string msg) { flashUntil = DateTime.Now.AddSeconds(3); bExport.Text = msg; }

    public void Sync()
    {
        bGrid.Text = "СЕТКА: " + (o.GridOnV ? "ВКЛ" : "ВЫКЛ"); bGrid.ForeColor = o.GridOnV ? T.Main : T.Dim;
        bTheme.Text = "ТЕМА: " + o.ThemeName;
        bSound.Text = "ЗВУК: " + (o.SoundOnV ? "ВКЛ" : "ВЫКЛ"); bSound.ForeColor = o.SoundOnV ? T.Main : T.Dim;
        bTop.Text = "ПОВЕРХ: " + (o.TopV ? "ВКЛ" : "ВЫКЛ"); bTop.ForeColor = o.TopV ? T.Main : T.Dim;
        bPin.Text = "ПИН: " + (o.PinnedV ? "ВКЛ" : "ВЫКЛ"); bPin.ForeColor = o.PinnedV ? T.Main : T.Dim;
        bPause.Text = o.PausedV ? "ПУСК" : "ПАУЗА"; bPause.ForeColor = T.Main;
        bExport.ForeColor = T.Main; bReset.ForeColor = T.Main;
        if (flashUntil == default) bExport.Text = "СОХРАНИТЬ КАДР PNG";
        hint.Text = "ЧСС = НАГРУЗКА ЦП · SpO2 = СВОБОДА ОЗУ\nОЗУ = ЗАНЯТО / ВСЕГО · ЛЕНТА = 100 px/s\nКЛИК ПО ФОНУ МОНИТОРА = ПИН";
    }

    private void ApplyTheme()
    {
        head.BackColor = T.Panel; body.BackColor = T.Bg; title.ForeColor = T.Main;
        bClose.ForeColor = T.Danger; hint.ForeColor = Color.FromArgb(160, T.Text);
        foreach (Control c in body.Controls)
        {
            c.BackColor = T.Bg;
            if (c is Label l && l != hint) l.ForeColor = T.Text;
            if (c is TSlider sl) { sl.Main = T.Main; sl.Dim = T.Dim; sl.Bg = T.Bg; sl.Invalidate(); }
            if (c is Button b) { b.BackColor = T.Panel; b.ForeColor = T.Main; b.FlatAppearance.BorderColor = T.Dim; }
        }
        foreach (Control c in head.Controls) if (c is Button b) { b.BackColor = T.Panel; b.FlatAppearance.BorderColor = T.Dim; }
        Sync(); Invalidate(true);
    }
}
