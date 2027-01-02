using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace PocketAI
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            try { SetCurrentProcessExplicitAppUserModelID("OffLineAI.Desktop"); } catch (Exception) { }
            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\OfflineAI_Launcher", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("OffLineAI 已经在运行了，请在任务栏或系统托盘中查看。", "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                string appDir = Application.StartupPath;
                string libDir = Path.Combine(appDir, "app");
                try { SetDllDirectory(libDir); } catch (Exception) { }
                AppDomain.CurrentDomain.AssemblyResolve += delegate(object s, ResolveEventArgs ev)
                {
                    try
                    {
                        string name = new System.Reflection.AssemblyName(ev.Name).Name;
                        string p = Path.Combine(libDir, name + ".dll");
                        if (File.Exists(p)) return System.Reflection.Assembly.LoadFrom(p);
                    }
                    catch (Exception) { }
                    return null;
                };
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int SetCurrentProcessExplicitAppUserModelID(string AppID);
    }

    public class FlatBtn : Button
    {
        public Color FillColor = Color.FromArgb(23, 23, 23);
        public Color FillHover = Color.FromArgb(56, 56, 56);
        public Color FillDown = Color.FromArgb(86, 86, 86);
        public Color DisabledFill = Color.FromArgb(236, 236, 234);
        public Color TextColor = Color.White;
        public Color DisabledText = Color.FromArgb(165, 165, 162);
        public Color BorderColor = Color.Transparent;
        public int Radius = 10;
        private bool hover = false;
        private bool down = false;

        public FlatBtn()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.White;
            Cursor = Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { hover = false; down = false; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Parent != null ? Parent.BackColor : Color.White);
            Color fill = !Enabled ? DisabledFill : (down ? FillDown : (hover ? FillHover : FillColor));
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = RoundPath(r, Radius))
            {
                using (SolidBrush br = new SolidBrush(fill)) g.FillPath(br, path);
                if (BorderColor != Color.Transparent)
                {
                    using (Pen pen = new Pen(BorderColor, 1F)) g.DrawPath(pen, path);
                }
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height),
                Enabled ? TextColor : DisabledText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        public static GraphicsPath RoundPath(Rectangle r, int radius)
        {
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0) { GraphicsPath p0 = new GraphicsPath(); p0.AddRectangle(r); return p0; }
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    public class ModelChoice
    {
        public string Kind = "local";
        public string Id = "";
        public string Name = "";
        public string File = "";
        public int Ctx = 4096;
        public double MinRamGB = 0;
        public override string ToString() { return Kind == "cloud" ? Name + "  ·  在线" : Name; }
    }


    public class StartupProgressForm : Form
    {
        private readonly Bitmap brandWord;
        private readonly System.Windows.Forms.Timer anim;
        private readonly Stopwatch logoClock = new Stopwatch();
        private double shown = 0;
        private double target = 0;
        private string statusText = "正在启动…";
        private bool allowClose = false;
        private bool logoDone = false;
        private const double LogoFlightStartMs = 120.0;
        private const double LogoImpactMs = 660.0;
        private const double LogoGapMs = 260.0;
        private const double LogoDotSettleMs = 290.0;
        private const double LogoSpinStartMs = 1020.0;
        private const double LogoSpinMs = 860.0;
        private const double LogoWordDelayMs = 1280.0;
        private const double LogoWordMs = 600.0;
        private const double LogoTotalMs = LogoWordDelayMs + LogoWordMs;
        private const double LogoImpactAngle = -38.5;
        private const double LogoFinalGapDeg = 27.0;

        public StartupProgressForm(Icon icon)
        {
            Text = "OffLineAI";
            ClientSize = new Size(420, 150);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ControlBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            ShowInTaskbar = false;
            ShowIcon = false;
            if (icon != null) this.Icon = icon;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            brandWord = LoadResBitmap("brand_wordmark_web.png");
            anim = new System.Windows.Forms.Timer();
            anim.Interval = 16;
            anim.Tick += delegate
            {
                if (!logoDone && logoClock.Elapsed.TotalMilliseconds >= LogoTotalMs) logoDone = true;
                if (shown < target)
                {
                    double step = Math.Max(0.35, (target - shown) * 0.10);
                    shown = Math.Min(target, shown + step);
                }
                Invalidate();
                if (shown >= target && logoDone) anim.Stop();
            };
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            logoClock.Restart();
            logoDone = false;
            if (!anim.Enabled) anim.Start();
        }
        private static Bitmap LoadResBitmap(string name)
        {
            try
            {
                using (Stream st = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                {
                    if (st == null) return null;
                    using (Image im = Image.FromStream(st)) return new Bitmap(im);
                }
            }
            catch (Exception) { return null; }
        }
        public void PostProgress(int pct, string text)
        {
            if (IsDisposed) return;
            try
            {
                if (InvokeRequired) BeginInvoke(new Action(delegate { ApplyProgress(pct, text); }));
                else ApplyProgress(pct, text);
            }
            catch (Exception) { }
        }
        public void SetProgress(int pct, string text)
        {
            ApplyProgress(pct, text);
        }
        private void ApplyProgress(int pct, string text)
        {
            if (pct < 0) pct = 0;
            if (pct > 100) pct = 100;
            target = pct;
            if (text != null && text.Length > 0) statusText = text;
            Invalidate();
            if (!anim.Enabled) anim.Start();
        }
        public void FinishAndClose()
        {
            allowClose = true;
            try { Close(); } catch (Exception) { }
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!allowClose && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; return; }
            base.OnFormClosing(e);
        }
        private static double Clamp01(double v)
        {
            return v < 0 ? 0 : (v > 1 ? 1 : v);
        }
        private static double EaseOutCubic(double p)
        {
            p = 1.0 - Clamp01(p);
            return 1.0 - p * p * p;
        }
        private static double Smoother(double p)
        {
            p = Clamp01(p);
            return p * p * p * (p * (p * 6.0 - 15.0) + 10.0);
        }
        private static double EaseOutBack(double p, double s)
        {
            p = Clamp01(p) - 1.0;
            return 1.0 + p * p * ((s + 1.0) * p + s);
        }
        private static void DrawLogoMark(Graphics g, RectangleF box, double ms)
        {
            float S = box.Width;
            int rad = (int)Math.Round(S * 0.24f);
            Rectangle boxI = new Rectangle((int)Math.Round(box.X), (int)Math.Round(box.Y), (int)Math.Round(S), (int)Math.Round(S));
            using (GraphicsPath bg = FlatBtn.RoundPath(boxI, rad))
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(23, 23, 23))) g.FillPath(b, bg);
                GraphicsState clip = g.Save();
                g.SetClip(bg, CombineMode.Intersect);

                float cx = box.X + S / 2f;
                float cy = box.Y + S / 2f;
                float rr = S * 0.286f;
                float penW = S * 0.078f;
                double impactRad = LogoImpactAngle * Math.PI / 180.0;
                float ux = (float)Math.Cos(impactRad);
                float uy = (float)Math.Sin(impactRad);
                float ipX = cx + ux * rr;
                float ipY = cy + uy * rr;

                float gapDeg = 0f;
                float dotX = 0f, dotY = 0f, dotR = 0f;
                bool showDot = false;
                float spinDeg = 0f;
                float ringScale = 1f;
                float offX = 0f, offY = 0f;
                float trailP = -1f;
                float flashP = -1f, shockP = -1f, sparkP = -1f;
                float settleP = 1f;

                if (ms < LogoFlightStartMs)
                {
                    double ap = Clamp01(ms / LogoFlightStartMs);
                    ringScale = 0.94f + 0.06f * (float)EaseOutCubic(ap);
                }
                else if (ms < LogoImpactMs)
                {
                    double fp = Clamp01((ms - LogoFlightStartMs) / (LogoImpactMs - LogoFlightStartMs));
                    trailP = (float)fp;
                    double ep = fp * fp;
                    double startRadius = S * 0.56;
                    double curRadius = startRadius + (rr - startRadius) * ep;
                    dotX = cx + ux * (float)curRadius;
                    dotY = cy + uy * (float)curRadius;
                    dotR = S * (float)(0.056 + 0.014 * fp);
                    showDot = true;
                }
                else
                {
                    double post = ms - LogoImpactMs;
                    double gp = Clamp01(post / LogoGapMs);
                    gapDeg = (float)(LogoFinalGapDeg * EaseOutBack(gp, 2.2));
                    settleP = (float)Clamp01(post / LogoDotSettleMs);
                    double se = 1.0 - Math.Pow(1.0 - settleP, 4.0);
                    float fx = cx + S * 0.085f;
                    float fy = cy - S * 0.082f;
                    double wob = Math.Sin(settleP * Math.PI * 2.0) * (1.0 - settleP) * 0.012 * S;
                    dotX = ipX + (fx - ipX) * (float)se - uy * (float)wob;
                    dotY = ipY + (fy - ipY) * (float)se + ux * (float)wob;
                    dotR = S * (float)(0.068 + (0.050 - 0.068) * se);
                    showDot = true;

                    double jp = Clamp01(post / 340.0);
                    float pulse = (float)(Math.Sin(jp * Math.PI) * (1.0 - jp * 0.35));
                    ringScale = 1f + 0.05f * pulse;
                    offX = -ux * S * 0.018f * pulse;
                    offY = -uy * S * 0.018f * pulse;

                    double sp = Clamp01((ms - LogoSpinStartMs) / LogoSpinMs);
                    spinDeg = (float)(360.0 * Smoother(sp));

                    if (post < 90.0) flashP = (float)(post / 90.0);
                    if (post < 280.0) shockP = (float)(post / 280.0);
                    if (post < 420.0) sparkP = (float)(post / 420.0);
                }

                GraphicsState st = g.Save();
                g.TranslateTransform(cx + offX, cy + offY);
                g.RotateTransform(spinDeg);
                g.ScaleTransform(ringScale, ringScale);
                g.TranslateTransform(-cx, -cy);

                RectangleF ring = new RectangleF(cx - rr, cy - rr, rr * 2f, rr * 2f);
                using (Pen pen = new Pen(Color.White, penW))
                {
                    pen.StartCap = LineCap.Flat;
                    pen.EndCap = LineCap.Flat;
                    if (gapDeg < 0.05f) g.DrawEllipse(pen, ring);
                    else g.DrawArc(pen, ring, (float)(LogoImpactAngle + gapDeg / 2.0), 360f - gapDeg);
                }

                if (trailP > 0f)
                {
                    for (int k = 4; k >= 1; k--)
                    {
                        double fp = trailP - k * 0.045;
                        if (fp <= 0) continue;
                        double ep = fp * fp;
                        double startRadius = S * 0.56;
                        double curRadius = startRadius + (rr - startRadius) * ep;
                        float tx = cx + ux * (float)curRadius;
                        float ty = cy + uy * (float)curRadius;
                        float tr = S * (float)(0.056 + 0.014 * fp) * (1f - 0.16f * k);
                        int ta = 76 - k * 15;
                        using (SolidBrush tb = new SolidBrush(Color.FromArgb(ta, 255, 255, 255)))
                            g.FillEllipse(tb, tx - tr, ty - tr, tr * 2f, tr * 2f);
                    }
                }

                if (showDot)
                {
                    using (SolidBrush wb = new SolidBrush(Color.White))
                        g.FillEllipse(wb, dotX - dotR, dotY - dotR, dotR * 2f, dotR * 2f);
                }

                if (flashP >= 0f)
                {
                    float fr = S * 0.074f * (0.7f + 0.3f * (1f - flashP));
                    int fa = (int)(215 * (1f - flashP));
                    if (fa > 0)
                    {
                        using (SolidBrush fb = new SolidBrush(Color.FromArgb(fa, 255, 255, 255)))
                            g.FillEllipse(fb, ipX - fr, ipY - fr, fr * 2f, fr * 2f);
                    }
                }
                if (shockP >= 0f)
                {
                    float se = (float)EaseOutCubic(shockP);
                    float sr = S * (0.075f + 0.215f * se);
                    int sa = (int)(235 * (1f - shockP) * (1f - shockP));
                    float sw = Math.Max(1.2f, S * 0.032f * (1f - shockP * 0.72f));
                    if (sa > 0)
                    {
                        using (Pen shp = new Pen(Color.FromArgb(sa, 255, 255, 255), sw))
                            g.DrawEllipse(shp, ipX - sr, ipY - sr, sr * 2f, sr * 2f);
                    }
                }
                if (sparkP >= 0f)
                {
                    float se = (float)EaseOutCubic(sparkP);
                    for (int i = 0; i < 7; i++)
                    {
                        double ang = (LogoImpactAngle + (i - 3) * 26.0) * Math.PI / 180.0;
                        double dist = S * (0.145 + 0.02 * ((i * 3) % 4)) * se;
                        float px = ipX + (float)(Math.Cos(ang) * dist);
                        float py = ipY + (float)(Math.Sin(ang) * dist);
                        float pr = S * (i == 0 || i == 6 ? 0.024f : 0.031f) * (1f - 0.7f * sparkP);
                        int pa = (int)(235 * Math.Pow(1.0 - sparkP, 1.5));
                        if (pa > 0 && pr > 0.2f)
                        {
                            using (SolidBrush pb = new SolidBrush(Color.FromArgb(pa, 255, 255, 255)))
                                g.FillEllipse(pb, px - pr, py - pr, pr * 2f, pr * 2f);
                        }
                    }
                }
                g.Restore(st);
                g.Restore(clip);
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.White);
            int left = 28, top = 14, size = 42;
            int wh = 26;
            int ww = brandWord != null ? (int)Math.Round((double)wh * brandWord.Width / brandWord.Height) : 0;
            double ms = logoClock.IsRunning ? logoClock.Elapsed.TotalMilliseconds : LogoTotalMs;
            double wordP = Clamp01((ms - LogoWordDelayMs) / LogoWordMs);
            double wordE = 1 - Math.Pow(1 - wordP, 3);
            DrawLogoMark(g, new RectangleF(left, top, size, size), ms);
            int wx = left + size + 10;
            int wy = top + (size - wh) / 2 + 1;
            if (brandWord != null)
            {
                if (wordE > 0.001)
                {
                    float revealW = (float)(ww * wordE);
                    GraphicsState gs = g.Save();
                    g.SetClip(new RectangleF(wx, 0, revealW, ClientSize.Height));
                    float offX = (float)((1.0 - wordE) * 5.0);
                    g.DrawImage(brandWord, new Rectangle(wx + (int)Math.Round(offX), wy, ww, wh));
                    g.Restore(gs);
                }
            }
            else if (wordE > 0.001)
            {
                using (Font bf = new Font("Segoe UI", 19F, FontStyle.Bold))
                using (SolidBrush br = new SolidBrush(Color.FromArgb((int)(255 * wordE), 23, 23, 23)))
                    g.DrawString("OffLineAI", bf, br, wx, top + 5);
            }
            using (Font tf = new Font("Microsoft YaHei UI", 7.5F))
            {
                TextRenderer.DrawText(g, "开源免费离线ai启动器", tf, new Point(left, top + size + 4), Color.FromArgb(152, 152, 148), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
            int by = 112, bh = 5, bw = ClientSize.Width - 56;
            using (Font sf = new Font("Microsoft YaHei UI", 11F))
            using (Font pf = new Font("Microsoft YaHei UI", 9.5F))
            {
                TextRenderer.DrawText(g, statusText, sf, new Rectangle(28, 78, bw - 46, 24), Color.FromArgb(23, 23, 23), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                string pct = ((int)Math.Round(shown)).ToString() + "%";
                TextRenderer.DrawText(g, pct, pf, new Rectangle(ClientSize.Width - 28 - 44, 78, 44, 24), Color.FromArgb(115, 115, 115), TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            Rectangle track = new Rectangle(28, by, bw, bh);
            using (GraphicsPath tp = FlatBtn.RoundPath(track, 3))
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(233, 233, 231))) g.FillPath(tb, tp);
            int fill = (int)Math.Round(bw * Math.Max(0, Math.Min(100, shown)) / 100.0);
            if (fill > 0)
            {
                fill = Math.Min(bw, Math.Max(fill, bh));
                using (GraphicsPath fp = FlatBtn.RoundPath(new Rectangle(28, by, fill, bh), 3))
                using (SolidBrush fb = new SolidBrush(Color.FromArgb(23, 23, 23))) g.FillPath(fb, fp);
            }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { anim.Stop(); anim.Dispose(); } catch (Exception) { }
                if (brandWord != null) brandWord.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    public class MainForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        private readonly string appDir;
        private readonly string launcherPath;
        private readonly string logsDir;
        private readonly string portFile;
        private readonly string hubConfigPath;
        private readonly string panelConfigPath;
        private readonly JavaScriptSerializer js = new JavaScriptSerializer();
        private Hub hub;
        private int hubPort = 0;
        private int port = 0;
        private bool exiting = false;
        private bool bootQueued = false;
        private NotifyIcon tray;
        private ChatForm chatForm;
        private StartupProgressForm progressForm = null;

        private static void Log(string msg)
        {
            try
            {
                string dir = Path.Combine(Application.StartupPath, "logs");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "ui.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + "\r\n", Encoding.UTF8);
            }
            catch (Exception) { }
        }

        public MainForm()
        {
            appDir = Application.StartupPath;
            launcherPath = Path.Combine(appDir, "launcher.ps1");
            logsDir = Path.Combine(appDir, "logs");
            portFile = Path.Combine(logsDir, "server.port");
            hubConfigPath = Path.Combine(appDir, "webui", "hub-config.js");
            panelConfigPath = Path.Combine(appDir, "panel.json");

            Text = "OffLineAI";
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            ClientSize = new Size(1, 1);
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-32000, -32000);
            BackColor = Color.White;
            try
            {
                Icon ico = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ico != null) this.Icon = ico;
            }
            catch (Exception) { }
            BuildTray();
        }

        protected override void SetVisibleCore(bool value)
        {
            if (!IsHandleCreated) CreateHandle();
            base.SetVisibleCore(false);
            if (!bootQueued)
            {
                bootQueued = true;
                try { BeginInvoke(new Action(Boot)); } catch (Exception) { }
            }
        }

        private void BuildTray()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem miOpen = new ToolStripMenuItem("打开对话窗口");
            miOpen.Click += delegate { ShowChatWindow(); };
            ToolStripMenuItem miBrowser = new ToolStripMenuItem("在浏览器打开");
            miBrowser.Click += delegate { OpenBrowserOnly(); };
            ToolStripMenuItem miExit = new ToolStripMenuItem("退出");
            miExit.Click += delegate { StopAndExit(); };
            menu.Items.Add(miOpen);
            menu.Items.Add(miBrowser);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miExit);
            tray = new NotifyIcon();
            tray.Icon = this.Icon;
            tray.Text = "OffLineAI";
            tray.ContextMenuStrip = menu;
            tray.Visible = true;
            tray.DoubleClick += delegate { ShowChatWindow(); };
        }

        private void ShowChatWindow()
        {
            if (chatForm != null && !chatForm.IsDisposed)
            {
                if (!chatForm.Visible) chatForm.Show();
                if (chatForm.WindowState == FormWindowState.Minimized) chatForm.WindowState = FormWindowState.Normal;
                chatForm.Activate();
                return;
            }
            if (port > 0) { OpenChatWindow(false); return; }
            try { if (tray != null) tray.ShowBalloonTip(2000, "OffLineAI", "正在启动，请稍候…", ToolTipIcon.Info); } catch (Exception) { }
        }

        private void Boot()
        {
            Log("启动：加载后台服务并打开对话窗口");
            progressForm = new StartupProgressForm(this.Icon);
            progressForm.SetProgress(4, "正在启动服务…");
            progressForm.Show();
            progressForm.Refresh();
            progressForm.Activate();
            Thread t = new Thread(new ThreadStart(BootThread));
            t.IsBackground = true;
            t.Start();
        }

        private void ProgressUpdate(int pct, string text)
        {
            StartupProgressForm pf = progressForm;
            if (pf != null)
            {
                try { pf.PostProgress(pct, text); } catch (Exception) { }
            }
        }

        private void BootThread()
        {
            try
            {
                ProgressUpdate(8, "正在启动本机服务…");
                hub = new Hub(appDir);
                hub.ExitRequested = delegate
                {
                    try
                    {
                        if (IsHandleCreated) BeginInvoke(new Action(StopAndExit));
                        else StopAndExit();
                    }
                    catch (Exception) { }
                };
                if (!hub.Start()) throw new Exception("没有可用的本机服务端口。");
                hubPort = hub.Port;
                Log("本机助手服务已启动，端口=" + hubPort);
                WriteHubConfig(null, "");

                if (!IsServiceRunning())
                {
                    string so, se;
                    int code = RunLauncher("-NoBrowser", out so, out se);
                    Log("启动脚本退出码=" + code);
                    if (code != 0)
                    {
                        string detail = ((so ?? "") + "\n" + (se ?? "")).Trim();
                        if (detail.Length > 500) detail = detail.Substring(detail.Length - 500);
                        throw new Exception(detail.Length > 0 ? detail : "无法启动本地模型服务。");
                    }
                }
                port = ReadPort();
                if (port <= 0) throw new Exception("无法读取本地服务端口。");
                WriteHubConfig(null, "");
                ProgressUpdate(56, "正在准备对话窗口…");

                List<ModelChoice> choices = LoadChoices();
                ModelChoice sel = ChooseStartModel(choices);
                string warn = null;
                if (sel != null)
                {
                    string launchId = DateTime.UtcNow.Ticks.ToString();
                    WriteHubConfig(sel, launchId);
                    if (sel.Kind == "local")
                    {
                        ProgressUpdate(64, "正在加载 " + sel.Name + "…");
                        try { LoadLocalModel(sel); }
                        catch (Exception ex)
                        {
                            warn = ex.Message;
                            Log("模型加载失败：" + ex.Message);
                        }
                    }
                }
                else
                {
                    WriteHubConfig(null, "");
                }
                ProgressUpdate(100, "已就绪");
                BeginInvoke(new Action(delegate { FinishBoot(warn); }));
            }
            catch (Exception ex)
            {
                Log("启动失败：" + ex.Message);
                try { BeginInvoke(new Action(delegate { FailBoot(ex.Message); })); } catch (Exception) { }
            }
        }

        private void FinishBoot(string warn)
        {
            if (exiting || IsDisposed) return;
            StartupProgressForm pf = progressForm;
            progressForm = null;
            if (pf != null)
            {
                try { pf.PostProgress(100, "已就绪，正在打开对话窗口…"); } catch (Exception) { }
            }
            System.Windows.Forms.Timer ct = new System.Windows.Forms.Timer();
            ct.Interval = 160;
            ct.Tick += delegate
            {
                ct.Stop();
                ct.Dispose();
                try { if (pf != null) pf.FinishAndClose(); } catch (Exception) { }
                if (exiting || IsDisposed) return;
                OpenChatWindow(false);
                if (!string.IsNullOrEmpty(warn))
                {
                    string show = warn.Replace("\r", " ").Replace("\n", " ").Trim();
                    if (show.Length > 300) show = show.Substring(0, 300) + "…";
                    try
                    {
                        if (chatForm != null && !chatForm.IsDisposed) MessageBox.Show(chatForm, "模型加载未完成：\n\n" + show, "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        else MessageBox.Show("模型加载未完成：\n\n" + show, "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    catch (Exception) { }
                }
            };
            ct.Start();
        }

        private void FailBoot(string msg)
        {
            StartupProgressForm pf = progressForm;
            progressForm = null;
            string show = (msg ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (show.Length > 500) show = show.Substring(show.Length - 500);
            Log("启动未完成：" + show);
            try
            {
                if (pf != null && !pf.IsDisposed) MessageBox.Show(pf, "无法启动 OffLineAI。\n\n" + show, "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Error);
                else MessageBox.Show("无法启动 OffLineAI。\n\n" + show, "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception) { }
            try { if (pf != null) pf.FinishAndClose(); } catch (Exception) { }
            StopAndExit();
        }

        private static string Str(object o)
        {
            return o == null ? "" : Convert.ToString(o) ?? "";
        }
        private static int IntVal(object o, int def)
        {
            int n;
            return int.TryParse(Str(o), out n) ? n : def;
        }
        private static double DoubleVal(object o, double def)
        {
            double n;
            return double.TryParse(Str(o), out n) ? n : def;
        }
        private static Dictionary<string, object> Obj(object o) { return o as Dictionary<string, object>; }
        private static object[] Arr(object o) { return o as object[]; }

        private List<ModelChoice> LoadChoices()
        {
            List<ModelChoice> list = new List<ModelChoice>();
            try
            {
                string catalogPath = Path.Combine(appDir, "models", "catalog.json");
                if (File.Exists(catalogPath))
                {
                    Dictionary<string, object> root = js.DeserializeObject(File.ReadAllText(catalogPath, Encoding.UTF8)) as Dictionary<string, object>;
                    object[] arr = root != null && root.ContainsKey("models") ? Arr(root["models"]) : null;
                    if (arr != null)
                    {
                        foreach (object o in arr)
                        {
                            Dictionary<string, object> m = Obj(o);
                            if (m == null) continue;
                            string file = Str(m.ContainsKey("file") ? m["file"] : null);
                            string full = Path.Combine(appDir, "models", file);
                            if (!File.Exists(full)) continue;
                            ModelChoice c = new ModelChoice();
                            c.Kind = "local";
                            c.File = file;
                            c.Id = Path.GetFileNameWithoutExtension(file);
                            c.Name = Str(m.ContainsKey("name") ? m["name"] : null);
                            if (c.Name.Length == 0) c.Name = c.Id;
                            c.Ctx = IntVal(m.ContainsKey("ctx") ? m["ctx"] : null, 4096);
                            c.MinRamGB = DoubleVal(m.ContainsKey("minRamGB") ? m["minRamGB"] : null, 0);
                            list.Add(c);
                        }
                    }
                }
                string modelsDir = Path.Combine(appDir, "models");
                if (Directory.Exists(modelsDir))
                {
                    foreach (string f in Directory.GetFiles(modelsDir, "*.gguf"))
                    {
                        string name = Path.GetFileName(f);
                        bool found = false;
                        foreach (ModelChoice c in list) if (string.Equals(c.File, name, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
                        if (!found)
                        {
                            ModelChoice c = new ModelChoice();
                            c.Kind = "local";
                            c.File = name;
                            c.Id = Path.GetFileNameWithoutExtension(name);
                            c.Name = c.Id;
                            c.Ctx = 4096;
                            list.Add(c);
                        }
                    }
                }
            }
            catch (Exception ex) { Log("读取本地模型列表失败：" + ex.Message); }
            try
            {
                string cloudPath = Path.Combine(appDir, "cloud.json");
                if (File.Exists(cloudPath))
                {
                    Dictionary<string, object> root = js.DeserializeObject(File.ReadAllText(cloudPath, Encoding.UTF8)) as Dictionary<string, object>;
                    object[] arr = root != null && root.ContainsKey("providers") ? Arr(root["providers"]) : null;
                    if (arr != null)
                    {
                        foreach (object o in arr)
                        {
                            Dictionary<string, object> p = Obj(o);
                            if (p == null) continue;
                            ModelChoice c = new ModelChoice();
                            c.Kind = "cloud";
                            c.Id = Str(p.ContainsKey("id") ? p["id"] : null);
                            c.Name = Str(p.ContainsKey("name") ? p["name"] : null);
                            c.Ctx = IntVal(p.ContainsKey("ctx") ? p["ctx"] : null, 0);
                            if (c.Id.Length > 0 && c.Name.Length > 0) list.Add(c);
                        }
                    }
                }
            }
            catch (Exception ex) { Log("读取在线模型列表失败：" + ex.Message); }
            return list;
        }

        private ModelChoice ChooseStartModel(List<ModelChoice> choices)
        {
            if (choices == null || choices.Count == 0) return null;
            string wantKind = "", wantId = "";
            try
            {
                if (File.Exists(panelConfigPath))
                {
                    Dictionary<string, object> j = js.DeserializeObject(File.ReadAllText(panelConfigPath, Encoding.UTF8)) as Dictionary<string, object>;
                    if (j != null)
                    {
                        wantKind = Str(j.ContainsKey("kind") ? j["kind"] : null);
                        wantId = Str(j.ContainsKey("id") ? j["id"] : null);
                    }
                }
            }
            catch (Exception) { }
            if (wantKind.Length > 0 && wantId.Length > 0)
            {
                foreach (ModelChoice c in choices) if (c.Kind == wantKind && c.Id == wantId) return c;
            }
            string cfgModel = "";
            try
            {
                string cp = Path.Combine(appDir, "config.json");
                if (File.Exists(cp))
                {
                    Dictionary<string, object> cj = js.DeserializeObject(File.ReadAllText(cp, Encoding.UTF8)) as Dictionary<string, object>;
                    if (cj != null && cj.ContainsKey("model")) cfgModel = Str(cj["model"]);
                }
            }
            catch (Exception) { }
            if (cfgModel.Length > 0)
            {
                string cn = Path.GetFileNameWithoutExtension(cfgModel);
                foreach (ModelChoice c in choices)
                {
                    if (c.Kind == "local" && (string.Equals(c.File, cfgModel, StringComparison.OrdinalIgnoreCase) || string.Equals(c.Id, cn, StringComparison.OrdinalIgnoreCase))) return c;
                }
            }
            foreach (ModelChoice c in choices) if (c.Kind == "local" && c.Id == "qwen2.5-1.5b-instruct-q4_k_m") return c;
            foreach (ModelChoice c in choices) if (c.Kind == "local") return c;
            foreach (ModelChoice c in choices) if (c.Kind == "cloud") return c;
            return null;
        }

        private void WriteHubConfig(ModelChoice c, string launchId)
        {
            try
            {
                if (hubPort <= 0) return;
                string dir = Path.GetDirectoryName(hubConfigPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                StringBuilder sb = new StringBuilder();
                sb.Append("window.__OFFLINE_AI_HUB__ = \"http://127.0.0.1:").Append(hubPort).Append("/\";\n");
                if (c != null)
                {
                    Dictionary<string, object> a = new Dictionary<string, object>();
                    a["kind"] = c.Kind;
                    a["id"] = c.Id;
                    a["name"] = c.Name;
                    a["file"] = c.File;
                    a["ctx"] = c.Ctx;
                    a["launchId"] = launchId;
                    sb.Append("window.__OFFLINE_AI_ACTIVE__ = ").Append(js.Serialize(a)).Append(";\n");
                }
                File.WriteAllText(hubConfigPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex) { Log("写入 hub-config.js 失败：" + ex.Message); }
        }

        private string HttpJson(string method, string path, string body, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + path);
            req.Method = method;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.ContentType = "application/json";
            if (body != null)
            {
                byte[] data = Encoding.UTF8.GetBytes(body);
                req.ContentLength = data.Length;
                using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            }
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
        }

        private string ModelStatus(Dictionary<string, object> m)
        {
            try
            {
                object so = m.ContainsKey("status") ? m["status"] : null;
                Dictionary<string, object> sd = Obj(so);
                return sd != null && sd.ContainsKey("value") ? Str(sd["value"]) : Str(so);
            }
            catch (Exception) { return ""; }
        }

        private void LoadLocalModel(ModelChoice c)
        {
            ProgressUpdate(64, "正在加载 " + c.Name + "…");
            string txt = HttpJson("GET", "/models?reload=1", null, 15000);
            Dictionary<string, object> root = js.DeserializeObject(txt) as Dictionary<string, object>;
            object[] arr = root != null && root.ContainsKey("data") ? Arr(root["data"]) : new object[0];
            bool needLoad = true;
            foreach (object o in arr)
            {
                Dictionary<string, object> m = Obj(o);
                if (m == null) continue;
                string id = Str(m.ContainsKey("id") ? m["id"] : null);
                string st = ModelStatus(m);
                if (id == c.Id && (st == "loaded" || st == "loading")) needLoad = false;
                if (id != c.Id && (st == "loaded" || st == "loading" || st == "sleeping"))
                {
                    string body = js.Serialize(new Dictionary<string, object> { { "model", id } });
                    HttpJson("POST", "/models/unload?wait=1", body, 120000);
                }
            }
            DateTime loadStarted = DateTime.UtcNow;
            double estSec = 28;
            try
            {
                string mf = Path.Combine(appDir, "models", c.File);
                if (File.Exists(mf)) estSec = 12 + new FileInfo(mf).Length / 1073741824.0 * 26.0;
            }
            catch (Exception) { }
            if (needLoad)
            {
                string body = js.Serialize(new Dictionary<string, object> { { "model", c.Id } });
                HttpJson("POST", "/models/load", body, 30000);
            }
            DateTime until = DateTime.UtcNow.AddSeconds(420);
            while (DateTime.UtcNow < until)
            {
                if (exiting) return;
                txt = HttpJson("GET", "/models", null, 10000);
                root = js.DeserializeObject(txt) as Dictionary<string, object>;
                arr = root != null && root.ContainsKey("data") ? Arr(root["data"]) : new object[0];
                foreach (object o in arr)
                {
                    Dictionary<string, object> m = Obj(o);
                    if (m == null || Str(m.ContainsKey("id") ? m["id"] : null) != c.Id) continue;
                    string st = ModelStatus(m);
                    if (st == "loaded") { ProgressUpdate(100, "已就绪"); return; }
                    if (st == "failed" || st == "error") throw new Exception("模型加载失败，请检查内存是否充足。");
                }
                double el = (DateTime.UtcNow - loadStarted).TotalSeconds;
                double frac = el / (estSec * 1.15);
                if (frac < 0) frac = 0;
                if (frac > 0.94) frac = 0.94;
                ProgressUpdate(64 + (int)(32 * frac), "正在加载 " + c.Name + "…");
                Thread.Sleep(500);
            }
            throw new Exception("模型加载超时，请查看 logs\\server.err.log。");
        }

        private bool IsServiceRunning()
        {
            try
            {
                int p = ReadPort();
                if (p <= 0) return false;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + p + "/health");
                req.Timeout = 1500;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse()) return (int)resp.StatusCode == 200;
            }
            catch (Exception) { return false; }
        }

        private int ReadPort()
        {
            try
            {
                if (File.Exists(portFile))
                {
                    int p;
                    if (int.TryParse(File.ReadAllText(portFile).Trim(), out p) && p > 0) return p;
                }
            }
            catch (Exception) { }
            return 0;
        }

        private int RunLauncher(string extraArgs, out string stdout, out string stderr)
        {
            stdout = "";
            stderr = "";
            try
            {
                if (!File.Exists(launcherPath)) { stderr = AppInfo.Edition == "pc" ? "找不到 launcher.ps1，请确认程序文件完整。" : "找不到 launcher.ps1，请确认 U 盘文件完整。"; return 2; }
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + launcherPath + "\" " + extraArgs;
                psi.WorkingDirectory = appDir;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                StringBuilder sbo = new StringBuilder();
                StringBuilder sbe = new StringBuilder();
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs ev) { if (ev.Data != null) sbo.AppendLine(ev.Data); };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs ev) { if (ev.Data != null) sbe.AppendLine(ev.Data); };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    while (!p.WaitForExit(250)) { }
                    Thread.Sleep(300);
                    stdout = sbo.ToString();
                    stderr = sbe.ToString();
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { stderr = "无法调用 PowerShell：" + ex.Message; return 2; }
        }

        private void OpenChatWindow(bool storeMode)
        {
            if (port <= 0) { ShowChatWindow(); return; }
            string url = "http://127.0.0.1:" + port + "/" + (storeMode ? "?store=1" : "");
            try
            {
                if (chatForm == null || chatForm.IsDisposed)
                {
                    chatForm = new ChatForm(appDir, url, this.Icon);
                    chatForm.FormClosed += delegate { chatForm = null; };
                    chatForm.Show();
                }
                else
                {
                    chatForm.Navigate(url);
                    if (!chatForm.Visible) chatForm.Show();
                    if (chatForm.WindowState == FormWindowState.Minimized) chatForm.WindowState = FormWindowState.Normal;
                    chatForm.Activate();
                }
            }
            catch (Exception ex)
            {
                Log("打开程序聊天窗口失败：" + ex.Message);
                OpenBrowserOnly();
            }
        }

        private void OpenBrowserOnly()
        {
            if (port <= 0) { return; }
            try { Process.Start("http://127.0.0.1:" + port + "/"); }
            catch (Exception ex) { Log("无法打开浏览器：" + ex.Message); }
        }

        private void CloseChatWindow()
        {
            try
            {
                if (chatForm != null && !chatForm.IsDisposed)
                {
                    chatForm.Dispose();
                    chatForm = null;
                }
            }
            catch (Exception) { }
        }

        private void StopAndExit()
        {
            if (exiting) return;
            exiting = true;
            Thread t = new Thread(delegate()
            {
                try { string so, se; RunLauncher("-Stop", out so, out se); } catch (Exception) { }
                try { if (hub != null) hub.Stop(); } catch (Exception) { }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        if (progressForm != null) { try { progressForm.FinishAndClose(); } catch (Exception) { } progressForm = null; }
                        CloseChatWindow();
                        try { if (tray != null) tray.Visible = false; } catch (Exception) { }
                        Close();
                    }));
                }
                catch (Exception)
                {
                    try { Application.Exit(); } catch (Exception) { }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try { if (hub != null) hub.Stop(); } catch (Exception) { }
            try { if (tray != null) { tray.Visible = false; tray.Dispose(); } } catch (Exception) { }
            base.OnFormClosed(e);
        }
    }
}
