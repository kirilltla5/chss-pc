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
    private const int ExpW = 580, ExpH = 180, IslW = 16, IslH = 120;

    [StructLayout(LayoutKind.Sequential)] private struct FT { public uint Lo, Hi; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out FT i, out FT k, out FT u);
    [StructLayout(LayoutKind.Sequential)] private struct MSX { public uint Len, Load; public ulong TP, AP, TPF, APF, TV, AV, AEV; }
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MSX m);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    private static ulong U(FT f) => ((ulong)f.Hi << 32) | f.Lo;
    private static int Clamp(int v, int a, int b) => Math.Max(a, Math.Min(b, v));
    private void ForceTopmost() { SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, 0x2 | 0x1 | 0x10); }

    private int themeIndex; private Theme T => Palate.Themes[themeIndex];
    private readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 20 };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private double lastT, statAcc, cpu, cpuS, ram, ramTotal, ramUsed, bpm = 68, phase, upAcc, downAcc, sampleAcc, outsideSince, insideSince, openT;
    private ulong pi, pk, pu; private bool havePrev;
    private readonly List<double> hist = new List<double>();
    private int beatInt, frame, gridStep = 12, statusLevel, volume = 7, maxScreenW = 540, uiHover = -1, uiDown = -1;
    private bool paused, soundOn = true, gridOn = true, dragging, inited, expandedState, pinned, autoStart, wasExpanded;
    private int side, anchorY, dragStartX, dragStartY, dragStartTop;
    private readonly Dictionary<int, SoundPlayer> beeps = new Dictionary<int, SoundPlayer>();
    private PerformanceCounter? qlCounter; private bool qlFailed; private double queue;
    private FormSettings? settings;
    private IslandForm island = null!;
    private Panel screen = null!;
    private static readonly Font UbFont = new Font("Consolas", 8F, FontStyle.Bold);

    public class IslandForm : Form
    {
        public Form1 F;
        public IslandForm(Form1 f)
        {
            F = f;
            FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; ShowInTaskbar = false;
            ClientSize = new Size(IslW, IslH); TopMost = true; Opacity = 0.85;
            BackColor = Color.FromArgb(8, 12, 9); DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            var path = new GraphicsPath();
            var r = new Rectangle(0, 0, IslW, IslH); int d = 8;
            path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure(); Region = new Region(path);
        }
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x00000080; cp.ExStyle &= ~0x00040000; cp.ExStyle |= 0x08000000; return cp; }
        }
        protected override void OnPaint(PaintEventArgs e) { F.PaintIsland(e.Graphics, ClientRectangle); }
    }

    private class EcgScreen : Panel
    {
        public Form1 F;
        public EcgScreen(Form1 f) { F = f; DoubleBuffered = true; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
        protected override void OnPaint(PaintEventArgs e) { F.PaintScreen(e.Graphics, ClientRectangle); }
    }

    public Form1()
    {
        Text = "ЧСС-ПК"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; ShowInTaskbar = false;
        ClientSize = new Size(ExpW, ExpH); Visible = false; Opacity = 0;
        var wa0 = Screen.PrimaryScreen!.WorkingArea;
        anchorY = wa0.Top + (wa0.Height - IslH) / 2; side = 0;
        TopMost = true;
        BackColor = Color.FromArgb(8, 12, 9); Font = new Font("Consolas", 9F); DoubleBuffered = true;

        island = new IslandForm(this);
        island.Location = new Point(wa0.Right - IslW, anchorY);

        screen = new EcgScreen(this);
        Controls.Add(screen);

        foreach (Control c in new Control[] { this, screen, island })
        { c.MouseDown += DragDown; c.MouseMove += DragMove; c.MouseUp += DragUp; }
        screen.MouseLeave += (s, e) => { if (uiHover != -1) { uiHover = -1; screen.Invalidate(); } };

        tick.Tick += (s, e) => Tick(); tick.Start();
        autoStart = ReadAutoStart();
        LayoutFrame();
        island.Show();
        ApplyTheme();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x00000080;
            cp.ExStyle &= ~0x00040000;
            cp.ExStyle |= 0x08000000;
            return cp;
        }
    }

    private Point SettingsAnchor(Rectangle wa, int mTop, int mLeft)
    {
        const int sh = 356;
        if (mTop - sh - 10 >= wa.Top + 4) return new Point(side == 0 ? wa.Right - 288 : wa.Left + 8, mTop - sh - 10);
        int sx = side == 0 ? mLeft - 288 : mLeft + ExpW + 8;
        sx = Clamp(sx, wa.Left + 4, wa.Right - 284);
        return new Point(sx, Clamp(mTop, wa.Top + 4, wa.Bottom - sh - 4));
    }

    private void OpenSettings()
    {
        if (settings == null || settings.IsDisposed) settings = new FormSettings(this);
        if (settings.Visible && !settings.IsClosing) { settings.RequestClose(); return; }
        var wa = Screen.FromHandle(Handle).WorkingArea;
        int mTop = Clamp(anchorY + IslH / 2 - ExpH / 2, wa.Top, wa.Bottom - ExpH);
        int mLeft = side == 0 ? wa.Right - ExpW : wa.Left;
        var sp = SettingsAnchor(wa, mTop, mLeft);
        settings.OpenAt(sp.X, sp.Y);
        settings.RefreshAll();
    }

    private void SyncQuick() { Invalidate(true); }
    private static Color Lighten(Color c) => Color.FromArgb(Math.Min(255, c.R + 14), Math.Min(255, c.G + 14), Math.Min(255, c.B + 14));

    private string[] UiLabels() => new[] { soundOn ? "ЗВУК: ВКЛ" : "ЗВУК: ВЫКЛ", "ТЕМА: " + T.Name, "⚙", "X", autoStart ? "АВТОЗАПУСК: ВКЛ" : "АВТОЗАПУСК: ВЫКЛ" };

    private Rectangle[] UiRects()
    {
        int W = ClientSize.Width, H = ClientSize.Height;
        int aw = TextRenderer.MeasureText(UiLabels()[4], UbFont).Width + 16;
        return new[]
        {
            new Rectangle(W - 260, 9, 86, 20),
            new Rectangle(W - 170, 9, 104, 20),
            new Rectangle(W - 62, 9, 30, 20),
            new Rectangle(W - 32, 9, 22, 20),
            new Rectangle(122, H - 30, aw, 20)
        };
    }

    private int HitUi(Point p)
    {
        if (!Visible || openT < 0.9) return -1;
        var rr = UiRects();
        for (int i = 0; i < rr.Length; i++) if (rr[i].Contains(p)) return i;
        return -1;
    }

    private void UiAct(int i)
    {
        switch (i)
        {
            case 0: soundOn = !soundOn; settings?.Sync(); break;
            case 1: ThemeIdx = (themeIndex + 1) % Palate.Themes.Length; break;
            case 2: OpenSettings(); break;
            case 3: Close(); break;
            case 4: AutoStartV = !autoStart; break;
        }
        Invalidate(true);
    }

    private void DragDown(object? s, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        int hit = s == screen ? HitUi(e.Location) : -1;
        if (hit >= 0) { uiDown = hit; ((Control)s!).Capture = true; return; }
        dragging = true; ((Control)s!).Capture = true;
        dragStartX = Cursor.Position.X; dragStartY = Cursor.Position.Y; dragStartTop = anchorY;
    }
    private void DragMove(object? s, MouseEventArgs e)
    {
        if (s == screen) { int h = HitUi(e.Location); if (h != uiHover) { uiHover = h; screen.Invalidate(); } }
        if (uiDown >= 0) return;
        if (!dragging) return;
        var wa = Screen.FromHandle(Handle).WorkingArea;
        anchorY = Clamp(dragStartTop + (Cursor.Position.Y - dragStartY), wa.Top, wa.Bottom - IslH);
        side = Cursor.Position.X < wa.Left + wa.Width / 2 ? 1 : 0;
    }
    private void DragUp(object? s, MouseEventArgs e)
    {
        if (uiDown >= 0)
        {
            if (s == screen && HitUi(e.Location) == uiDown) UiAct(uiDown);
            uiDown = -1; ((Control)s!).Capture = false; return;
        }
        if (dragging && Math.Abs(Cursor.Position.X - dragStartX) + Math.Abs(Cursor.Position.Y - dragStartY) < 4) pinned = !pinned;
        dragging = false; ((Control)s!).Capture = false;
    }

    private void LayoutFrame()
    {
        screen.SetBounds(0, 0, ClientSize.Width, ClientSize.Height);
        if (ClientSize.Width - 16 > maxScreenW) maxScreenW = ClientSize.Width - 16;
        using var path = new GraphicsPath();
        var r = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height); int d = 16;
        path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure(); Region = new Region(path);
    }

    private void ApplyTheme()
    {
        screen.BackColor = T.Bg;
        SyncQuick(); Invalidate(true); island.Invalidate();
    }

    private bool ReadAutoStart()
    {
        try { using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false); return key?.GetValue("ЧСС-ПК") != null; }
        catch { return false; }
    }
    private void WriteAutoStart(bool enable)
    {
        try
        {
            var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (key == null) key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (key == null) return;
            using (key) { if (enable) key.SetValue("ЧСС-ПК", $"\"{Application.ExecutablePath}\""); else key.DeleteValue("ЧСС-ПК", false); }
        }
        catch { }
    }

    private void ClearBeeps() { foreach (var p in beeps.Values) p.Dispose(); beeps.Clear(); }
    private void PlayBeep(int spo2)
    {
        int freq = (int)Math.Round((620 + spo2 * 4) / 20.0) * 20;
        bool alarm = statusLevel == 2;
        int key = freq * 2 + (alarm ? 1 : 0);
        if (!beeps.TryGetValue(key, out var p)) { p = MakeBeep(freq, volume / 10.0, alarm); beeps[key] = p; }
        p.Play();
    }

    private void Tick()
    {
        double now = clock.Elapsed.TotalSeconds; double dt = Math.Min(0.1, now - lastT); lastT = now; frame++;
        var wa = Screen.FromHandle(Handle).WorkingArea;
        if (!inited) { anchorY = wa.Top + (wa.Height - IslH) / 2; inited = true; }

        var islRect = new Rectangle(side == 0 ? wa.Right - IslW : wa.Left, Clamp(anchorY, wa.Top, wa.Bottom - IslH), IslW, IslH);
        var expRect = new Rectangle(side == 0 ? wa.Right - ExpW : wa.Left, Clamp(anchorY + IslH / 2 - ExpH / 2, wa.Top, wa.Bottom - ExpH), ExpW, ExpH);
        bool animating = openT > 0.005 && openT < 0.995;
        if (!animating)
        {
            bool inExp = Rectangle.Inflate(expRect, 16, 16).Contains(Cursor.Position);
            bool inIsl = Rectangle.Inflate(islRect, 6, 6).Contains(Cursor.Position);
            bool inSet = settings != null && settings.Visible && settings.Bounds.Contains(Cursor.Position);
            if (dragging) { outsideSince = 0; insideSince = 0; }
            else if (pinned || (settings != null && settings.Visible && !settings.IsClosing)) expandedState = true;
            else if (expandedState) { if (inExp || inIsl || inSet) outsideSince = 0; else { if (outsideSince == 0) outsideSince = now; else if (now - outsideSince > 0.25) expandedState = false; } }
            else { if (inIsl) { if (insideSince == 0) insideSince = now; else if (now - insideSince > 0.05) expandedState = true; } else insideSince = 0; }
        }
        if (expandedState != wasExpanded) { wasExpanded = expandedState; if (expandedState && TopMost) ForceTopmost(); }

        double target = expandedState ? 1 : 0;
        openT += (target - openT) * 0.16;
        if (openT < 0.005) openT = 0;
        if (openT > 0.995) openT = 1;
        double ease = openT * openT * (3 - 2 * openT);
        double vis = Math.Min(1, openT * 1.6);

        Visible = openT > 0.005;
        Opacity = vis;
        island.Opacity = Math.Max(0, 0.85 * (1 - vis));
        island.Visible = island.Opacity > 0.01;

        int mLeftFinal = side == 0 ? wa.Right - ExpW : wa.Left;
        int mOff = side == 0 ? wa.Right + 40 : wa.Left - ExpW - 40;
        int mTop = Clamp(anchorY + IslH / 2 - ExpH / 2, wa.Top, wa.Bottom - ExpH);
        if (Visible) { Left = mOff + (int)((mLeftFinal - mOff) * ease); Top = mTop; }
        int iLeft = side == 0 ? wa.Right - IslW : wa.Left;
        int iTop = Clamp(anchorY, wa.Top, wa.Bottom - IslH);
        if (island.Left != iLeft) island.Left = iLeft;
        if (island.Top != iTop) island.Top = iTop;
        island.TopMost = TopMost;
        if (!expandedState && settings != null && settings.Visible) settings.RequestClose();
        if (settings != null && !settings.IsDisposed && settings.Visible)
        {
            if (!expandedState || openT == 0) settings.RequestClose();
            else { var sp = SettingsAnchor(wa, mTop, mLeftFinal); settings.Follow(sp.X, sp.Y); }
        }

        statAcc += dt;
        if (statAcc >= 0.5)
        {
            statAcc = 0;
            if (GetSystemTimes(out FT i, out FT k, out FT u)) { ulong ui = U(i), uk = U(k), uu = U(u); if (havePrev) { ulong tot = (uk - pk) + (uu - pu); if (tot > 0) cpu = Math.Max(0, Math.Min(100, (double)(tot - (ui - pi)) * 100 / tot)); } pi = ui; pk = uk; pu = uu; havePrev = true; }
            var m = new MSX { Len = (uint)Marshal.SizeOf<MSX>() };
            if (GlobalMemoryStatusEx(ref m)) { ram = m.Load; ramTotal = m.TP / 1073741824.0; ramUsed = (m.TP - m.AP) / 1073741824.0; }
            if (!qlFailed)
            {
                try { if (qlCounter == null) qlCounter = new PerformanceCounter("Processor", "Processor Queue Length", "_Total"); queue = qlCounter.NextValue(); }
                catch { qlFailed = true; queue = 0; }
            }
        }
        cpuS += (cpu - cpuS) * Math.Min(1, dt / 2);
        bpm += (60 + cpuS * 0.5 - bpm) * Math.Min(1, dt / SmoothTau);
        bool starving = qlFailed ? cpuS >= 97 : (cpuS >= 80 && queue >= 2) || queue >= 5;
        int want = starving ? 2 : cpuS < 50 ? 0 : 1;
        if (want > statusLevel) { upAcc += dt; downAcc = 0; if (upAcc > (want == 2 ? 2.5 : 1.2)) { statusLevel = want; upAcc = 0; } }
        else if (want < statusLevel) { downAcc += dt; upAcc = 0; if (downAcc > 3) { statusLevel = want; downAcc = 0; } } else { upAcc = 0; downAcc = 0; }
        if (!paused)
        {
            sampleAcc += dt * SR; int n = (int)sampleAcc; sampleAcc -= n; double per = (bpm / 60) / SR;
            for (int j = 0; j < n; j++) { phase += per; hist.Add(Ecg(phase)); int bi = (int)phase; if (bi != beatInt) { beatInt = bi; if (soundOn && volume > 0) PlayBeep(Spo2()); } }
            int need = (int)(maxScreenW * (SR / Sweep)) + SR * 2; if (hist.Count > need) hist.RemoveRange(0, hist.Count - need);
        }
        if (Visible) screen.Invalidate();
        if (island.Visible) island.Invalidate();
    }

    private int Spo2() => (int)Math.Round(99 - Math.Max(0, Math.Min(14, (ram - 50) * 0.35)));
    private static double Ecg(double p) { double x = p - Math.Floor(p); double G(double c, double w, double a) => a * Math.Exp(-((x - c) * (x - c)) / (2 * w * w)); return G(.16, .022, .14) + G(.235, .007, -.14) + G(.25, .009, 1) + G(.268, .008, -.26) + G(.42, .035, .3); }
    private static double PeakAt(List<double> h, int center, int half) { double best = 0; int lo = Math.Max(0, center - half), hi = Math.Min(h.Count - 1, center + half); for (int j = lo; j <= hi; j++) if (Math.Abs(h[j]) > Math.Abs(best)) best = h[j]; return best; }

    public void PaintScreen(Graphics g, Rectangle r)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(T.Bg);
        using var fBig = new Font("Consolas", 18F, FontStyle.Bold);
        using var fSm = new Font("Consolas", 8.5F);
        using var fSt = new Font("Consolas", 10F, FontStyle.Bold);
        using var fTiny = new Font("Consolas", 7F);
        using var fUb = new Font("Consolas", 8F, FontStyle.Bold);
        void Txt(string s, Font fo, Color c, int x, int yy) { using var b = new SolidBrush(c); g.DrawString(s, fo, b, x, yy); }

        using (var bb = new SolidBrush(T.Panel)) g.FillRectangle(bb, 8, 8, r.Width - 16, 22);
        Txt(DateTime.Now.ToString("HH:mm:ss"), fSm, T.Text, 14, 13);
        var rects = UiRects();
        string[] labs = UiLabels();
        for (int i = 0; i < 5; i++)
        {
            using var fb2 = new SolidBrush(uiHover == i ? Lighten(T.Panel) : T.Panel);
            g.FillRectangle(fb2, rects[i]);
            using var ep2 = new Pen(i == 3 ? T.Danger : uiHover == i ? T.Main : T.Dim);
            g.DrawRectangle(ep2, rects[i]);
            Color lc = i == 3 ? T.Danger : (i == 0 && !soundOn) || (i == 4 && !autoStart) ? T.Dim : T.Main;
            TextRenderer.DrawText(g, labs[i], fUb, rects[i], lc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        int cw = (r.Width - 12) / 3;
        int spo2 = Spo2();
        Color spoC = spo2 >= 95 ? T.Second : spo2 >= 90 ? T.Warn : T.Danger;
        Color ramC = ram > 90 ? T.Danger : ram > 80 ? T.Warn : T.Second;
        for (int i = 0; i < 3; i++) { var cr = new Rectangle(6 + i * cw, 38, cw - 4, 52); using var pb = new SolidBrush(T.Panel); g.FillRectangle(pb, cr); using var pe = new Pen(T.Dim); g.DrawRectangle(pe, cr); }
        Txt("ЧСС · УД/МИН", fSm, T.Text, 12, 40); Txt(((int)bpm).ToString(), fBig, T.Main, 10, 50);
        Txt("ЦП " + (int)cpuS + "%", fTiny, Color.FromArgb(150, T.Text), 12, 72);
        int x2 = 6 + cw; Txt("SpO2 · >= 95%", fSm, T.Text, x2 + 8, 42); Txt(spo2 + "%", fBig, spoC, x2 + 6, 52);
        int x3 = 6 + 2 * cw; Txt("ОЗУ · ГБ", fSm, T.Text, x3 + 8, 42); Txt(ramUsed.ToString("0.0") + "/" + ramTotal.ToString("0.0"), fBig, ramC, x3 + 6, 52);

        var er = new Rectangle(6, 94, r.Width - 12, r.Height - 94 - 34);
        using (var lg = new LinearGradientBrush(er, Color.FromArgb(8, T.Main), T.Bg, 90f)) g.FillRectangle(lg, er);
        g.SetClip(er);
        if (gridOn) { using var minor = new Pen(Color.FromArgb(13, T.Main)); using var major = new Pen(Color.FromArgb(32, T.Main)); for (int x = er.X; x < er.Right; x += gridStep) g.DrawLine((x - er.X) % (gridStep * 5) == 0 ? major : minor, x, er.Y, x, er.Bottom); for (int yy = er.Y; yy < er.Bottom; yy += gridStep) g.DrawLine((yy - er.Y) % (gridStep * 5) == 0 ? major : minor, er.X, yy, er.Right, yy); }
        float mid = er.Y + er.Height * 0.55f, amp = er.Height * 0.95f * (float)Amp;
        double spp = SR / Sweep; int half = (int)Math.Ceiling(spp / 2.0); var pts = new PointF[er.Width];
        for (int i = 0; i < er.Width; i++) { int center = hist.Count - 1 - (int)Math.Round((er.Width - 1 - i) * spp + sampleAcc); pts[i] = new PointF(er.X + i, mid - (float)(PeakAt(hist, center, half) * amp)); }
        if (er.Width > 1)
        {
            float[] ws = { LineW * 3f, LineW }; int[] al = { Glow * 6, 255 };
            for (int p = 0; p < 2; p++) { using var pen = new Pen(Color.FromArgb(Math.Min(255, al[p]), T.Main), ws[p]) { LineJoin = LineJoin.Round }; g.DrawLines(pen, pts); }
            var h = pts[er.Width - 1];
            double frac = phase - Math.Floor(phase); double pulse = Math.Exp(-frac * 9);
            float rad = 3f + 2.5f * (float)pulse;
            using (var g1 = new SolidBrush(Color.FromArgb(40, T.Main))) g.FillEllipse(g1, h.X - rad * 2.4f, h.Y - rad * 2.4f, rad * 4.8f, rad * 4.8f);
            using (var g2 = new SolidBrush(Color.FromArgb(90, T.Main))) g.FillEllipse(g2, h.X - rad * 1.5f, h.Y - rad * 1.5f, rad * 3f, rad * 3f);
            using (var g3 = new SolidBrush(T.Main)) g.FillEllipse(g3, h.X - rad, h.Y - rad, rad * 2, rad * 2);
            using (var g4 = new SolidBrush(Color.White)) g.FillEllipse(g4, h.X - rad * 0.45f, h.Y - rad * 0.45f, rad * 0.9f, rad * 0.9f);
        }
        g.ResetClip();
        if (statusLevel == 2) { int a = 40 + (frame / 6 % 2) * 50; using var rp = new Pen(Color.FromArgb(a, T.Danger), 2); g.DrawRectangle(rp, er.X + 1, er.Y + 1, er.Width - 3, er.Height - 3); }
        string[] st = { "СТАБИЛЬНО", "НАГРУЗКА", "КРИТИЧНО" }; Color[] sc = { T.Main, T.Warn, T.Danger };
        using (var sb = new SolidBrush(Color.FromArgb(45, sc[statusLevel]))) g.FillRectangle(sb, 6, r.Height - 30, 110, 18);
        using (var sp = new Pen(sc[statusLevel])) g.DrawRectangle(sp, 6, r.Height - 30, 110, 18);
        Txt(st[statusLevel], fSt, sc[statusLevel], 12, r.Height - 28);
        Txt("v1.1.7 · 100 px/s", fSm, Color.FromArgb(150, T.Text), r.Width - 116, r.Height - 28);
        if (paused) { using var pb = new SolidBrush(Color.FromArgb(190, T.Bg)); g.FillRectangle(pb, er.X + er.Width / 2 - 45, er.Y + er.Height / 2 - 13, 90, 26); Txt("ПАУЗА", fSt, T.Warn, er.X + er.Width / 2 - 24, er.Y + er.Height / 2 - 9); }

    }

    public void PaintIsland(Graphics g, Rectangle r)
    {
        g.Clear(T.Bg);
        using var pb = new SolidBrush(Color.FromArgb(4, 7, 5)); g.FillRectangle(pb, 0, 0, r.Width, r.Height);
        using var bp = new Pen(Color.FromArgb(45, T.Dim), 1f); g.DrawRectangle(bp, 0, 0, r.Width - 1, r.Height - 1);
    }

    private static SoundPlayer MakeBeep(int freq, double vol, bool alarm)
    {
        int sr = 22050; double dur = alarm ? 0.16 : 0.08; int n = (int)(sr * dur);
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2);
        w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(sr); w.Write(sr * 2); w.Write((short)2); w.Write((short)16);
        w.Write(System.Text.Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
        double f = alarm ? freq * 1.3 : freq;
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)sr; double env;
            if (alarm) { double p1 = Math.Min(1, t / 0.003) * Math.Exp(-t * 60); double t2 = t - 0.085; double p2 = t2 < 0 ? 0 : Math.Min(1, t2 / 0.003) * Math.Exp(-t2 * 60); env = Math.Max(p1, p2); }
            else env = Math.Min(1, t / 0.003) * Math.Exp(-t * 55);
            double harm = alarm ? 0.35 : 0.12;
            double v = (Math.Sin(2 * Math.PI * f * t) + harm * Math.Sin(2 * Math.PI * f * 2 * t)) * env * 0.32 * vol;
            w.Write((short)(Math.Max(-1, Math.Min(1, v)) * 32767));
        }
        ms.Position = 0; return new SoundPlayer(ms);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public int ThemeIdx { get => themeIndex; set { themeIndex = Clamp(value, 0, Palate.Themes.Length - 1); ApplyTheme(); settings?.RefreshTheme(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string ThemeName => T.Name;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool GridOnV { get => gridOn; set { gridOn = value; screen.Invalidate(); settings?.Sync(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool SoundOnV { get => soundOn; set { soundOn = value; SyncQuick(); settings?.Sync(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool TopV { get => TopMost; set { TopMost = value; if (value) ForceTopmost(); settings?.Sync(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool PinnedV { get => pinned; set { pinned = value; if (!value) expandedState = false; settings?.Sync(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool PausedV { get => paused; set { paused = value; settings?.Sync(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public int VolumeV { get => volume; set { volume = value; ClearBeeps(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public int GridStepV { get => gridStep; set { gridStep = value; screen.Invalidate(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool AutoStartV { get => autoStart; set { autoStart = value; WriteAutoStart(value); SyncQuick(); } }
    public void DoExport()
    {
        try { using var bmp = new Bitmap(screen.Width, screen.Height); screen.DrawToBitmap(bmp, screen.ClientRectangle); string name = "ЧСС-ПК_" + DateTime.Now.ToString("HH-mm-ss") + ".png"; bmp.Save(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name), System.Drawing.Imaging.ImageFormat.Png); settings?.FlashExport("СОХРАНЕНО: " + name); }
        catch { settings?.FlashExport("ОШИБКА ЗАПИСИ"); }
    }
    public void DoReset() { themeIndex = 0; gridOn = true; soundOn = true; TopMost = true; pinned = false; paused = false; volume = 7; gridStep = 12; ClearBeeps(); ApplyTheme(); screen.Invalidate(); settings?.RefreshAll(); }

    protected override void OnFormClosed(FormClosedEventArgs e) { tick.Stop(); tick.Dispose(); ClearBeeps(); qlCounter?.Dispose(); island.Close(); settings?.Close(); base.OnFormClosed(e); }
}







