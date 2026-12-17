using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ЧССПк;

public partial class Form1 : Form
{
    private const double Amp = 0.5;
    private const int SmoothTau = 3, Glow = 6, LineW = 2, SR = 400;
    private const double Sweep = 100;
    private const int ExpW = 580, ExpH = 180, IslW = 16, IslH = 120, MonitorAt = 260;

    [StructLayout(LayoutKind.Sequential)] private struct FT { public uint Lo, Hi; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out FT i, out FT k, out FT u);
    [StructLayout(LayoutKind.Sequential)] private struct MSX { public uint Len, Load; public ulong TP, AP, TPF, APF, TV, AV, AEV; }
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MSX m);
    private static ulong U(FT f) => ((ulong)f.Hi << 32) | f.Lo;
    private static int Clamp(int v, int a, int b) => Math.Max(a, Math.Min(b, v));

    private int themeIndex; private Theme T => Palate.Themes[themeIndex];
    private readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 20 };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private double lastT, statAcc, cpu, cpuS, ram, ramTotal, ramUsed, bpm = 68, phase, upAcc, downAcc, sampleAcc, outsideSince, insideSince, contentFade;
    private ulong pi, pk, pu; private bool havePrev;
    private readonly List<double> hist = new List<double>();
    private int beatInt, frame, gridStep = 12, statusLevel, volume = 7, maxScreenW = 540;
    private bool paused, soundOn = true, gridOn = true, dragging, inited, expandedState, pinned, monitorMode, headerShown, autoStart;
    private int side, anchorY, dragStartX, dragStartY, dragStartTop;
    private readonly Dictionary<int, SoundPlayer> beeps = new Dictionary<int, SoundPlayer>();
    private Region? cachedRegion;
    private PerformanceCounter? qlCounter; private bool qlFailed; private double queue;
    private FormSettings? settings;

    private Panel header = null!, screen = null!;
    private Label clockLbl = null!;
    private Button bSound = null!, bTheme = null!, bGear = null!, bClose = null!, bAuto = null!;

    private class EcgScreen : Panel
    {
        public Form1 F;
        public EcgScreen(Form1 f) { F = f; DoubleBuffered = true; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
        protected override void OnPaint(PaintEventArgs e) { F.PaintScreen(e.Graphics, ClientRectangle); }
    }

    public Form1()
    {
        Text = "ЧСС-ПК";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        MinimumSize = new Size(IslW, IslH);
        ClientSize = new Size(IslW, IslH);

        var wa0 = Screen.PrimaryScreen!.WorkingArea;
        anchorY = wa0.Top + (wa0.Height - IslH) / 2;
        side = 0;
        Location = new Point(wa0.Right - IslW - 6, anchorY);
        TopMost = true;
        Opacity = 0.85;
        BackColor = Color.FromArgb(8, 12, 9);
        Font = new Font("Consolas", 9F);
        DoubleBuffered = true;

        header = new Panel { Height = 22, Visible = false };
        clockLbl = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Consolas", 9F) };
        bSound = MkBtn("ЗВУК: ВКЛ", 86);
        bTheme = MkBtn("ТЕМА: ЗЕЛЁНЫЙ", 104);
        bGear = MkBtn("⚙", 30);
        bClose = MkBtn("X", 22);
        header.Controls.AddRange(new Control[] { clockLbl, bSound, bTheme, bGear, bClose });

        screen = new EcgScreen(this);
        bAuto = new Button
        {
            Text = "АВТОЗАПУСК: ВЫКЛ",
            Width = 185,
            Height = 18,
            FlatStyle = FlatStyle.Flat,
            TabStop = false,
            Font = new Font("Consolas", 8F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            Padding = new Padding(8, 0, 8, 0),
            Visible = false
        };
        bAuto.FlatAppearance.BorderSize = 1;
        bAuto.MouseEnter += (s, e) => bAuto.BackColor = Lighten(T.Panel);
        bAuto.MouseLeave += (s, e) => bAuto.BackColor = T.Panel;
        bAuto.Click += (s, e) => AutoStartV = !autoStart;
        screen.Controls.Add(bAuto);

        Controls.Add(header);
        Controls.Add(screen);

        bClose.Click += (s, e) => Close();
        bGear.Click += (s, e) => OpenSettings();
        bSound.Click += (s, e) => { soundOn = !soundOn; SyncQuick(); settings?.Sync(); };
        bTheme.Click += (s, e) => { ThemeIdx = (themeIndex + 1) % Palate.Themes.Length; };

        foreach (Control c in new Control[] { this, header, clockLbl, screen })
        { c.MouseDown += DragDown; c.MouseMove += DragMove; c.MouseUp += DragUp; }

        tick.Tick += (s, e) => Tick();
        tick.Start();
        Resize += (s, e) => LayoutFrame();

        autoStart = ReadAutoStart();
        LayoutFrame();
        ApplyTheme();
        SyncQuick();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW: не показывать в панели задач и Alt+Tab
            cp.ExStyle &= ~0x00040000;  // убрать WS_EX_APPWINDOW
            cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE: не красть фокус, Alt+F4 не закроет пульс
            return cp;
        }
    }

    private void OpenSettings()
    {
        if (settings == null || settings.IsDisposed) settings = new FormSettings(this);
        settings.Show();
        settings.BringToFront();
        settings.RefreshAll();
    }

    private void SyncQuick()
    {
        bSound.Text = soundOn ? "ЗВУК: ВКЛ" : "ЗВУК: ВЫКЛ";
        bSound.ForeColor = soundOn ? T.Main : T.Dim;
        bTheme.Text = "ТЕМА: " + T.Name;
        bAuto.Text = autoStart ? "АВТОЗАПУСК: ВКЛ" : "АВТОЗАПУСК: ВЫКЛ";
        bAuto.ForeColor = autoStart ? T.Main : T.Dim;
    }

    private Button MkBtn(string text, int w)
    {
        var b = new Button
        {
            Text = text,
            Width = w,
            Height = 20,
            FlatStyle = FlatStyle.Flat,
            TabStop = false,
            Font = new Font("Consolas", 8F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            Padding = new Padding(0)
        };
        b.FlatAppearance.BorderSize = 1;
        b.MouseEnter += (s, e) => b.BackColor = Lighten(T.Panel);
        b.MouseLeave += (s, e) => b.BackColor = T.Panel;
        return b;
    }

    private static Color Lighten(Color c) => Color.FromArgb(Math.Min(255, c.R + 14), Math.Min(255, c.G + 14), Math.Min(255, c.B + 14));

    private void DragDown(object? s, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            dragging = true;
            ((Control)s!).Capture = true;
            dragStartX = Cursor.Position.X;
            dragStartY = Cursor.Position.Y;
            dragStartTop = anchorY;
        }
    }

    private void DragMove(object? s, MouseEventArgs e)
    {
        if (!dragging) return;
        var wa = Screen.FromHandle(Handle).WorkingArea;
        anchorY = Clamp(dragStartTop + (Cursor.Position.Y - dragStartY), wa.Top, wa.Bottom - IslH);
        side = Cursor.Position.X < wa.Left + wa.Width / 2 ? 1 : 0;
    }

    private void DragUp(object? s, MouseEventArgs e)
    {
        if (dragging && Math.Abs(Cursor.Position.X - dragStartX) + Math.Abs(Cursor.Position.Y - dragStartY) < 4)
            pinned = !pinned;
        dragging = false;
        ((Control)s!).Capture = false;
    }

    private void LayoutFrame()
    {
        int pad = 8;
        bool mm = Width >= MonitorAt;
        bool hs = mm && contentFade > 0.55;

        if (mm)
        {
            header.SetBounds(pad, pad, ClientSize.Width - 2 * pad, 22);
            header.Visible = hs;

            bClose.SetBounds(header.Width - 24, 1, 22, 20);
            bGear.SetBounds(header.Width - 54, 1, 30, 20);
            bTheme.SetBounds(header.Width - 162, 1, 104, 20);
            bSound.SetBounds(header.Width - 252, 1, 86, 20);
            clockLbl.SetBounds(4, 3, 90, 16);

            screen.SetBounds(pad, pad + 26, ClientSize.Width - 2 * pad, ClientSize.Height - pad - 26 - pad);
            bAuto.Visible = hs;
            bAuto.SetBounds(122, Math.Max(0, screen.Height - 22), 185, 18);

            if (screen.Width > maxScreenW) maxScreenW = screen.Width;
        }
        else
        {
            header.Visible = false;
            bAuto.Visible = false;
            screen.SetBounds(2, 2, Math.Max(4, Width - 4), Math.Max(4, Height - 4));
        }

        cachedRegion?.Dispose();
        var path = new GraphicsPath();
        var r = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
        int d = mm ? 16 : 8;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        cachedRegion = new Region(path);
        Region = cachedRegion;
    }

    private void ApplyTheme()
    {
        header.BackColor = T.Panel;
        screen.BackColor = T.Bg;
        clockLbl.ForeColor = T.Text;

        foreach (Control c in header.Controls)
            if (c is Button b) { b.ForeColor = T.Main; b.BackColor = T.Panel; b.FlatAppearance.BorderColor = T.Dim; }

        bClose.ForeColor = T.Danger;

        bAuto.BackColor = T.Panel;
        bAuto.FlatAppearance.BorderColor = T.Dim;

        SyncQuick();
        Invalidate(true);
    }

    private bool ReadAutoStart()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false);
            return key?.GetValue("ЧСС-ПК") != null;
        }
        catch { return false; }
    }

    private void WriteAutoStart(bool enable)
    {
        try
        {
            var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (key == null) key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (key == null) return;

            using (key)
            {
                if (enable) key.SetValue("ЧСС-ПК", $"\"{Application.ExecutablePath}\"");
                else key.DeleteValue("ЧСС-ПК", false);
            }
        }
        catch { }
    }

    private void ClearBeeps() { foreach (var p in beeps.Values) p.Dispose(); beeps.Clear(); }
    private void PlayBeep(int spo2) { int freq = (int)Math.Round((620 + spo2 * 4) / 20.0) * 20; if (!beeps.TryGetValue(freq, out var p)) { p = MakeBeep(freq, volume / 10.0); beeps[freq] = p; } p.Play(); }

    private void Tick()
    {
        double now = clock.Elapsed.TotalSeconds;
        double dt = Math.Min(0.1, now - lastT);
        lastT = now;
        frame++;

        var wa = Screen.FromHandle(Handle).WorkingArea;
        if (!inited) { anchorY = wa.Top + (wa.Height - IslH) / 2; inited = true; }

        bool animating = false;

        if (WindowState != FormWindowState.Minimized)
        {
            var islRect = new Rectangle(side == 0 ? wa.Right - IslW - 6 : wa.Left + 6, Clamp(anchorY, wa.Top, wa.Bottom - IslH), IslW, IslH);
            var expRect = new Rectangle(side == 0 ? wa.Right - ExpW - 6 : wa.Left + 6, Clamp(anchorY + IslH / 2 - ExpH / 2, wa.Top, wa.Bottom - ExpH), ExpW, ExpH);

            bool inExp = Rectangle.Inflate(expRect, 16, 16).Contains(Cursor.Position);
            bool inIsl = Rectangle.Inflate(islRect, 6, 6).Contains(Cursor.Position);

            if (dragging) { outsideSince = 0; insideSince = 0; }
            else if (pinned) expandedState = true;
            else if (expandedState)
            {
                if (inExp) outsideSince = 0;
                else { if (outsideSince == 0) outsideSince = now; else if (now - outsideSince > 0.25) expandedState = false; }
            }
            else
            {
                if (inIsl) { if (insideSince == 0) insideSince = now; else if (now - insideSince > 0.05) expandedState = true; }
                else insideSince = 0;
            }

            int tW = expandedState ? ExpW : IslW;
            int tH = expandedState ? ExpH : IslH;
            int tTop = expandedState ? Clamp(anchorY + IslH / 2 - ExpH / 2, wa.Top, wa.Bottom - ExpH) : Clamp(anchorY, wa.Top, wa.Bottom - IslH);
            int tLeft = side == 0 ? wa.Right - tW - 6 : wa.Left + 6;

            double k = 0.35;
            int nW = Width + (int)((tW - Width) * k); if (Math.Abs(tW - nW) < 2) nW = tW;
            int nH = Height + (int)((tH - Height) * k); if (Math.Abs(tH - nH) < 2) nH = tH;
            int nL = Left + (int)((tLeft - Left) * k); if (Math.Abs(tLeft - nL) < 2) nL = tLeft;
            int nT = Top + (int)((tTop - Top) * k); if (Math.Abs(tTop - nT) < 2) nT = tTop;

            if (nW != Width || nH != Height || nL != Left || nT != Top) animating = true;
            Width = nW; Height = nH; Left = nL; Top = nT;

            Opacity += ((expandedState ? 1.0 : 0.85) - Opacity) * 0.45;
        }

        contentFade += ((expandedState ? 1.0 : 0.0) - contentFade) * 0.22;
        if (contentFade < 0.003) contentFade = 0;
        if (contentFade > 0.997) contentFade = 1;

        bool mm = Width >= MonitorAt;
        bool hs = mm && contentFade > 0.55;

        if (mm != monitorMode || hs != headerShown)
        {
            monitorMode = mm;
            headerShown = hs;
            animating = true;
        }

        if (animating) LayoutFrame();

        statAcc += dt;
        if (statAcc >= 0.5)
        {
            statAcc = 0;
            if (GetSystemTimes(out FT i, out FT k, out FT u))
            {
                ulong ui = U(i), uk = U(k), uu = U(u);
                if (havePrev)
                {
                    ulong tot = (uk - pk) + (uu - pu);
                    if (tot > 0) cpu = Math.Max(0, Math.Min(100, (double)(tot - (ui - pi)) * 100 / tot));
                }
                pi = ui; pk = uk; pu = uu; havePrev = true;
            }

            var m = new MSX { Len = (uint)Marshal.SizeOf<MSX>() };
            if (GlobalMemoryStatusEx(ref m))
            {
                ram = m.Load;
                ramTotal = m.TP / 1073741824.0;
                ramUsed = (m.TP - m.AP) / 1073741824.0;
            }
            if (!qlFailed)
            {
                try
                {
                    if (qlCounter == null) qlCounter = new PerformanceCounter("Processor", "Processor Queue Length", "_Total");
                    queue = qlCounter.NextValue();
                }
                catch { qlFailed = true; queue = 0; }
            }
        }

        cpuS += (cpu - cpuS) * Math.Min(1, dt / 2);
        bpm += (60 + cpuS * 0.5 - bpm) * Math.Min(1, dt / SmoothTau);

        bool starving = qlFailed ? cpuS >= 97 : (cpuS >= 80 && queue >= 2) || queue >= 5;
        int want = starving ? 2 : cpuS < 50 ? 0 : 1;
        if (want > statusLevel) { upAcc += dt; downAcc = 0; if (upAcc > (want == 2 ? 2.5 : 1.2)) { statusLevel = want; upAcc = 0; } }
        else if (want < statusLevel) { downAcc += dt; upAcc = 0; if (downAcc > 3) { statusLevel = want; downAcc = 0; } }
        else { upAcc = 0; downAcc = 0; }

        if (!paused)
        {
            sampleAcc += dt * SR;
            int n = (int)sampleAcc; sampleAcc -= n;
            double per = (bpm / 60) / SR;
            for (int j = 0; j < n; j++)
            {
                phase += per;
                hist.Add(Ecg(phase));
                int bi = (int)phase;
                if (bi != beatInt)
                {
                    beatInt = bi;
                    if (soundOn && volume > 0) PlayBeep(Spo2());
                }
            }
            int need = (int)(maxScreenW * (SR / Sweep)) + SR * 2;
            if (hist.Count > need) hist.RemoveRange(0, hist.Count - need);
        }

        clockLbl.Text = DateTime.Now.ToString("HH:mm:ss");
        screen.Invalidate();
    }

    private int Spo2() => (int)Math.Round(99 - Math.Max(0, Math.Min(25, ram - 75)) * 0.35);

    private static double Ecg(double p)
    {
        double x = p - Math.Floor(p);
        double G(double c, double w, double a) => a * Math.Exp(-((x - c) * (x - c)) / (2 * w * w));
        return G(.16, .022, .14) + G(.235, .007, -.14) + G(.25, .009, 1) + G(.268, .008, -.26) + G(.42, .035, .3);
    }

    private static double PeakAt(List<double> h, int center, int half)
    {
        double best = 0;
        int lo = Math.Max(0, center - half), hi = Math.Min(h.Count - 1, center + half);
        for (int j = lo; j <= hi; j++) if (Math.Abs(h[j]) > Math.Abs(best)) best = h[j];
        return best;
    }

    public void PaintScreen(Graphics g, Rectangle r)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (!monitorMode)
        {
            PaintIsland(g, r);
            return;
        }

        double f = contentFade;
        g.Clear(T.Bg);
        if (f < 0.01) return;

        Color A(Color c) => Color.FromArgb((int)(c.A * f), c.R, c.G, c.B);

        using var fBig = new Font("Consolas", 18F, FontStyle.Bold);
        using var fSm = new Font("Consolas", 8.5F);
        using var fSt = new Font("Consolas", 10F, FontStyle.Bold);
        using var fTiny = new Font("Consolas", 7F);

        void Txt(string s, Font fo, Color c, int x, int yy)
        {
            using var b = new SolidBrush(A(c));
            g.DrawString(s, fo, b, x, yy);
        }

        int cw = (r.Width - 12) / 3;
        int spo2 = Spo2();
        Color spoC = spo2 >= 95 ? T.Second : spo2 >= 90 ? T.Warn : T.Danger;
        Color ramC = ram > 90 ? T.Danger : ram > 80 ? T.Warn : T.Second;

        for (int i = 0; i < 3; i++)
        {
            var cr = new Rectangle(6 + i * cw, 4, cw - 4, 52);
            using var pb = new SolidBrush(A(T.Panel));
            g.FillRectangle(pb, cr);
            using var pe = new Pen(A(T.Dim));
            g.DrawRectangle(pe, cr);
        }

        Txt("ЧСС · УД/МИН", fSm, T.Text, 12, 6);
        Txt(((int)bpm).ToString(), fBig, T.Main, 10, 16);
        Txt("ЦП " + (int)cpuS + "%", fTiny, Color.FromArgb(150, T.Text), 12, 38);

        int x2 = 6 + cw;
        Txt("SpO2 · >= 95%", fSm, T.Text, x2 + 8, 8);
        Txt(spo2 + "%", fBig, spoC, x2 + 6, 18);

        int x3 = 6 + 2 * cw;
        Txt("ОЗУ · ГБ", fSm, T.Text, x3 + 8, 8);
        Txt(ramUsed.ToString("0.0") + "/" + ramTotal.ToString("0.0"), fBig, ramC, x3 + 6, 18);

        var er = new Rectangle(6, 60, r.Width - 12, r.Height - 60 - 26);
        using (var lg = new LinearGradientBrush(er, A(Color.FromArgb(8, T.Main)), T.Bg, 90f))
            g.FillRectangle(lg, er);

        g.SetClip(er);

        if (gridOn)
        {
            using var minor = new Pen(A(Color.FromArgb(13, T.Main)));
            using var major = new Pen(A(Color.FromArgb(32, T.Main)));
            for (int x = er.X; x < er.Right; x += gridStep)
                g.DrawLine((x - er.X) % (gridStep * 5) == 0 ? major : minor, x, er.Y, x, er.Bottom);
            for (int yy = er.Y; yy < er.Bottom; yy += gridStep)
                g.DrawLine((yy - er.Y) % (gridStep * 5) == 0 ? major : minor, er.X, yy, er.Right, yy);
        }

        float mid = er.Y + er.Height * 0.55f;
        float amp = er.Height * 0.95f * (float)Amp;
        double spp = SR / Sweep;
        int half = (int)Math.Ceiling(spp / 2.0);
        var pts = new PointF[er.Width];

        for (int i = 0; i < er.Width; i++)
        {
            int center = hist.Count - 1 - (int)Math.Round((er.Width - 1 - i) * spp + sampleAcc);
            pts[i] = new PointF(er.X + i, mid - (float)(PeakAt(hist, center, half) * amp));
        }

        if (er.Width > 1)
        {
            float[] ws = { LineW * 3f, LineW };
            int[] al = { Glow * 6, 255 };

            for (int p = 0; p < 2; p++)
            {
                using var pen = new Pen(A(Color.FromArgb(Math.Min(255, al[p]), T.Main)), ws[p]) { LineJoin = LineJoin.Round };
                g.DrawLines(pen, pts);
            }

            var h = pts[er.Width - 1];
            double frac = phase - Math.Floor(phase);
            double pulse = Math.Exp(-frac * 9);
            float rad = 3f + 2.5f * (float)pulse;

            using (var g1 = new SolidBrush(A(Color.FromArgb(40, T.Main))))
                g.FillEllipse(g1, h.X - rad * 2.4f, h.Y - rad * 2.4f, rad * 4.8f, rad * 4.8f);
            using (var g2 = new SolidBrush(A(Color.FromArgb(90, T.Main))))
                g.FillEllipse(g2, h.X - rad * 1.5f, h.Y - rad * 1.5f, rad * 3f, rad * 3f);
            using (var g3 = new SolidBrush(A(T.Main)))
                g.FillEllipse(g3, h.X - rad, h.Y - rad, rad * 2, rad * 2);
            using (var g4 = new SolidBrush(A(Color.White)))
                g.FillEllipse(g4, h.X - rad * 0.45f, h.Y - rad * 0.45f, rad * 0.9f, rad * 0.9f);
        }

        g.ResetClip();

        if (statusLevel == 2)
        {
            int a = 40 + (frame / 6 % 2) * 50;
            using var rp = new Pen(A(Color.FromArgb(a, T.Danger)), 2);
            g.DrawRectangle(rp, er.X + 1, er.Y + 1, er.Width - 3, er.Height - 3);
        }

        string[] st = { "СТАБИЛЬНО", "НАГРУЗКА", "КРИТИЧНО" };
        Color[] sc = { T.Main, T.Warn, T.Danger };

        using (var sb = new SolidBrush(A(Color.FromArgb(45, sc[statusLevel]))))
            g.FillRectangle(sb, 6, r.Height - 22, 110, 18);
        using (var sp = new Pen(A(sc[statusLevel])))
            g.DrawRectangle(sp, 6, r.Height - 22, 110, 18);

        Txt(st[statusLevel], fSt, sc[statusLevel], 12, r.Height - 20);
        Txt("v1.0.0 · 100 px/s", fSm, Color.FromArgb(150, T.Text), r.Width - 116, r.Height - 20);

        if (paused)
        {
            using var pb = new SolidBrush(A(Color.FromArgb(190, T.Bg)));
            g.FillRectangle(pb, er.X + er.Width / 2 - 45, er.Y + er.Height / 2 - 13, 90, 26);
            Txt("ПАУЗА", fSt, T.Warn, er.X + er.Width / 2 - 24, er.Y + er.Height / 2 - 9);
        }

        using var fr = new Pen(A(T.Dim));
        g.DrawRectangle(fr, 0, 0, r.Width - 1, r.Height - 1);

        using var cp = new Pen(A(T.Main), 2);
        g.DrawLines(cp, new[] { new Point(0, 8), new Point(0, 0), new Point(8, 0) });
        g.DrawLines(cp, new[] { new Point(r.Width - 9, 0), new Point(r.Width - 1, 0), new Point(r.Width - 1, 8) });
        g.DrawLines(cp, new[] { new Point(0, r.Height - 9), new Point(0, r.Height - 1), new Point(8, r.Height - 1) });
        g.DrawLines(cp, new[] { new Point(r.Width - 9, r.Height - 1), new Point(r.Width - 1, r.Height - 1), new Point(r.Width - 1, r.Height - 9) });
    }

    private void PaintIsland(Graphics g, Rectangle r)
    {
        g.Clear(T.Bg);
        using var pb = new SolidBrush(Color.FromArgb(4, 7, 5));
        g.FillRectangle(pb, 0, 0, r.Width, r.Height);
        using var bp = new Pen(Color.FromArgb(45, T.Dim), 1f);
        g.DrawRectangle(bp, 0, 0, r.Width - 1, r.Height - 1);
    }

    private static SoundPlayer MakeBeep(int freq, double vol)
    {
        int sr = 22050, n = (int)(sr * 0.08);
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + n * 2);
        w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(sr);
        w.Write(sr * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write(System.Text.Encoding.ASCII.GetBytes("data"));
        w.Write(n * 2);

        for (int i = 0; i < n; i++)
        {
            double t = i / (double)sr;
            double env = Math.Min(1, t / 0.003) * Math.Exp(-t * 55);
            double v = (Math.Sin(2 * Math.PI * freq * t) + 0.12 * Math.Sin(2 * Math.PI * freq * 2 * t)) * env * 0.32 * vol;
            w.Write((short)(Math.Max(-1, Math.Min(1, v)) * 32767));
        }

        ms.Position = 0;
        return new SoundPlayer(ms);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public int ThemeIdx { get => themeIndex; set { themeIndex = Clamp(value, 0, Palate.Themes.Length - 1); ApplyTheme(); settings?.RefreshTheme(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string ThemeName => T.Name;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool GridOnV { get => gridOn; set { gridOn = value; screen.Invalidate(); settings?.Sync(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool SoundOnV { get => soundOn; set { soundOn = value; SyncQuick(); settings?.Sync(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool TopV { get => TopMost; set { TopMost = value; settings?.Sync(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool PinnedV { get => pinned; set { pinned = value; if (!value) expandedState = false; settings?.Sync(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool PausedV { get => paused; set { paused = value; settings?.Sync(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public int VolumeV { get => volume; set { volume = value; ClearBeeps(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public int GridStepV { get => gridStep; set { gridStep = value; screen.Invalidate(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool AutoStartV { get => autoStart; set { autoStart = value; WriteAutoStart(value); SyncQuick(); } }

    public void DoExport()
    {
        try
        {
            using var bmp = new Bitmap(screen.Width, screen.Height);
            screen.DrawToBitmap(bmp, screen.ClientRectangle);
            string name = "ЧСС-ПК_" + DateTime.Now.ToString("HH-mm-ss") + ".png";
            bmp.Save(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name), System.Drawing.Imaging.ImageFormat.Png);
            settings?.FlashExport("СОХРАНЕНО: " + name);
        }
        catch { settings?.FlashExport("ОШИБКА ЗАПИСИ"); }
    }

    public void DoReset()
    {
        themeIndex = 0;
        gridOn = true;
        soundOn = true;
        TopMost = true;
        pinned = false;
        paused = false;
        volume = 7;
        gridStep = 12;
        ClearBeeps();
        ApplyTheme();
        screen.Invalidate();
        settings?.RefreshAll();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        tick.Stop();
        tick.Dispose();
        ClearBeeps();
        cachedRegion?.Dispose();
        settings?.Close();
        base.OnFormClosed(e);
    }
}




