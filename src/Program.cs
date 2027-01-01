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
                string[] cmdArgs = Environment.GetCommandLineArgs();
                bool legacyPanel = false;
                for (int i = 1; i < cmdArgs.Length; i++)
                {
                    string a = cmdArgs[i] ?? "";
                    if (a == "--panel" || a == "/panel" || a == "--legacy") legacyPanel = true;
                }
                Application.Run(new MainForm(!legacyPanel));
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);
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

    public class SelectField : Control
    {
        public class Item
        {
            public string Text = "";
            public string Hint = "";
            public object Tag;
            public bool Extra = false;
            public Item(string text, string hint, object tag, bool extra)
            {
                Text = text ?? "";
                Hint = hint ?? "";
                Tag = tag;
                Extra = extra;
            }
        }

        private List<Item> items = new List<Item>();
        private int selectedIndex = -1;
        private bool hover = false;
        private DropForm drop;
        public event EventHandler SelectedIndexChanged;

        public SelectField()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            Cursor = Cursors.Hand;
            TabStop = true;
        }
        public List<Item> Items { get { return items; } }
        public int SelectedIndex
        {
            get { return selectedIndex; }
            set { SetSelected(value, true); }
        }
        public Item SelectedItem
        {
            get { return (selectedIndex >= 0 && selectedIndex < items.Count) ? items[selectedIndex] : null; }
        }
        public void SetItems(List<Item> list)
        {
            CloseDrop();
            items = list ?? new List<Item>();
            selectedIndex = -1;
            Invalidate();
        }
        internal void SetSelected(int value, bool raise)
        {
            if (value < -1) value = -1;
            if (value >= items.Count) value = items.Count - 1;
            if (value == selectedIndex) return;
            selectedIndex = value;
            Invalidate();
            if (raise && SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
        }
        private void CloseDrop()
        {
            if (drop != null)
            {
                DropForm d = drop;
                drop = null;
                try { d.Close(); } catch (Exception) { }
            }
        }
        private void OnDropClosed(DropForm d) { if (drop == d) drop = null; Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e)
        {
            if (!Enabled) CloseDrop();
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
            base.OnEnabledChanged(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled) { Focus(); OpenDrop(); }
            base.OnMouseDown(e);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || (e.KeyCode == Keys.Down && drop == null)))
            {
                OpenDrop();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Escape) { CloseDrop(); }
            base.OnKeyDown(e);
        }
        private void OpenDrop()
        {
            if (!Enabled || items.Count == 0) return;
            if (drop != null) { CloseDrop(); return; }
            drop = new DropForm(this);
            drop.Show(this);
            drop.BringToFront();
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Parent != null ? Parent.BackColor : Color.White);
            bool focused = Focused || drop != null;
            Color border = !Enabled ? Color.FromArgb(236, 236, 233)
                : (focused ? Color.FromArgb(23, 23, 23) : (hover ? Color.FromArgb(190, 190, 186) : Color.FromArgb(224, 224, 221)));
            Color bg = Enabled ? Color.White : Color.FromArgb(248, 248, 247);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = FlatBtn.RoundPath(r, 10))
            {
                using (SolidBrush br = new SolidBrush(bg)) g.FillPath(br, path);
                using (Pen pen = new Pen(border, 1F)) g.DrawPath(pen, path);
            }
            Item it = SelectedItem;
            string text = it != null ? it.Text : "选择模型";
            Color tc = !Enabled ? Color.FromArgb(168, 168, 164) : (it != null ? Color.FromArgb(23, 23, 23) : Color.FromArgb(115, 115, 115));
            Rectangle tr = new Rectangle(16, 0, Width - 46, Height);
            TextRenderer.DrawText(g, text, Font, tr, tc, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            if (it != null && !string.IsNullOrEmpty(it.Hint))
            {
                Size ts = TextRenderer.MeasureText(g, text, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                if (16 + ts.Width + 10 < Width - 40)
                {
                    using (Font hf = new Font(Font.FontFamily, Math.Max(8F, Font.SizeInPoints - 1.5F)))
                    {
                        TextRenderer.DrawText(g, it.Hint, hf, new Rectangle(16 + ts.Width + 8, 0, 80, Height), Color.FromArgb(150, 150, 147), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    }
                }
            }
            int cx = Width - 24, cy = Height / 2 - 1;
            Color cc = !Enabled ? Color.FromArgb(190, 190, 186) : Color.FromArgb(115, 115, 115);
            using (Pen pen = new Pen(cc, 1.6F))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLines(pen, new Point[] { new Point(cx - 4, cy - 1), new Point(cx, cy + 3), new Point(cx + 4, cy - 1) });
            }
        }

        private class DropForm : Form
        {
            private readonly SelectField owner;
            private readonly int rowH = 38;
            private readonly int pad = 8;
            private readonly int sepH = 9;
            private int hoverIdx = -1;
            private List<int> sepBefore = new List<int>();
            private List<int> rowY = new List<int>();

            public DropForm(SelectField owner)
            {
                this.owner = owner;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                BackColor = Color.White;
                DoubleBuffered = true;
                Font = owner.Font;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                int y = pad;
                bool seenNormal = false;
                for (int i = 0; i < owner.items.Count; i++)
                {
                    if (owner.items[i].Extra && seenNormal) { sepBefore.Add(i); y += sepH; }
                    rowY.Add(y);
                    y += rowH;
                    if (!owner.items[i].Extra) seenNormal = true;
                }
                int w = owner.Width;
                int h = y + pad;
                Size = new Size(w, h);
                Rectangle wa = Screen.FromControl(owner).WorkingArea;
                Point below = owner.PointToScreen(new Point(0, owner.Height + 4));
                if (below.Y + h > wa.Bottom) below.Y = owner.PointToScreen(new Point(0, 0)).Y - h - 4;
                if (below.X + w > wa.Right) below.X = wa.Right - w;
                if (below.X < wa.Left) below.X = wa.Left;
                Location = below;
                Deactivate += delegate { Close(); };
                KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };
            }
            protected override void OnFormClosed(FormClosedEventArgs e)
            {
                owner.OnDropClosed(this);
                base.OnFormClosed(e);
            }
            protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(Color.White); }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.White);
                using (Pen bp = new Pen(Color.FromArgb(222, 222, 219), 1F)) g.DrawRectangle(bp, 0, 0, Width - 1, Height - 1);
                for (int i = 0; i < owner.items.Count; i++)
                {
                    Item it = owner.items[i];
                    int y = rowY[i];
                    Rectangle rr = new Rectangle(6, y, Width - 12, rowH - 4);
                    if (i == hoverIdx && owner.Enabled)
                    {
                        using (GraphicsPath p = FlatBtn.RoundPath(rr, 8))
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(245, 245, 243))) g.FillPath(b, p);
                    }
                    Color tc = (owner.selectedIndex == i) ? Color.FromArgb(23, 23, 23) : Color.FromArgb(60, 60, 58);
                    if (it.Extra) tc = Color.FromArgb(80, 80, 77);
                    Rectangle tr = new Rectangle(16, y, Width - 48, rowH - 4);
                    TextRenderer.DrawText(g, it.Text, Font, tr, tc, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                    if (!string.IsNullOrEmpty(it.Hint))
                    {
                        Size ts = TextRenderer.MeasureText(g, it.Text, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                        int hx = 16 + ts.Width + 8;
                        if (hx + 90 < Width - 30)
                        {
                            using (Font hf = new Font(Font.FontFamily, Math.Max(8F, Font.SizeInPoints - 1.5F)))
                                TextRenderer.DrawText(g, it.Hint, hf, new Rectangle(hx, y, 80, rowH - 4), Color.FromArgb(150, 150, 147), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                        }
                    }
                    if (owner.selectedIndex == i)
                    {
                        int dx = Width - 22, dy = y + (rowH - 4) / 2;
                        using (SolidBrush db = new SolidBrush(Color.FromArgb(23, 23, 23))) g.FillEllipse(db, dx - 3, dy - 3, 6, 6);
                    }
                }
                using (Pen sp = new Pen(Color.FromArgb(232, 232, 230), 1F))
                {
                    for (int k = 0; k < sepBefore.Count; k++)
                    {
                        int i = sepBefore[k];
                        int sy = rowY[i] - sepH / 2;
                        g.DrawLine(sp, 10, sy, Width - 10, sy);
                    }
                }
            }
            private int HitIndex(int y)
            {
                for (int i = 0; i < rowY.Count; i++) if (y >= rowY[i] && y < rowY[i] + rowH) return i;
                return -1;
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                int idx = HitIndex(e.Y);
                if (idx != hoverIdx) { hoverIdx = idx; Invalidate(); }
                base.OnMouseMove(e);
            }
            protected override void OnMouseLeave(EventArgs e) { hoverIdx = -1; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    int idx = HitIndex(e.Y);
                    if (idx >= 0 && idx < owner.items.Count)
                    {
                        owner.SetSelected(idx, true);
                        Close();
                        owner.Focus();
                    }
                }
                base.OnMouseDown(e);
            }
        }
    }

    public class Segmented : Control
    {
        public string[] Options = new string[0];
        private int selectedIndex = 0;
        private int hoverIndex = -1;
        public event EventHandler SelectedIndexChanged;

        public Segmented()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            Cursor = Cursors.Hand;
        }
        public int SelectedIndex
        {
            get { return selectedIndex; }
            set
            {
                if (value < 0) value = 0;
                if (Options.Length > 0 && value >= Options.Length) value = Options.Length - 1;
                if (value != selectedIndex)
                {
                    selectedIndex = value;
                    Invalidate();
                    if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
                }
                else Invalidate();
            }
        }
        protected override void OnEnabledChanged(EventArgs e)
        {
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            hoverIndex = -1;
            Invalidate();
            base.OnEnabledChanged(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = IndexAt(e.X);
            if (idx != hoverIndex) { hoverIndex = idx; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { hoverIndex = -1; Invalidate(); base.OnMouseLeave(e); }
        private int IndexAt(int x) { if (Options.Length < 2) return 0; return x < Width / 2 ? 0 : 1; }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled)
            {
                int idx = IndexAt(e.X);
                if (idx != selectedIndex)
                {
                    selectedIndex = idx;
                    Invalidate();
                    if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
                }
            }
            base.OnMouseDown(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Color.White);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath bgp = FlatBtn.RoundPath(r, 10))
            {
                using (SolidBrush sb = new SolidBrush(Enabled ? Color.FromArgb(245, 245, 244) : Color.FromArgb(249, 249, 248))) g.FillPath(sb, bgp);
            }
            if (Options.Length == 0) return;
            int n = Options.Length;
            float segW = (float)(Width - 4) / n;
            for (int i = 0; i < n; i++)
            {
                RectangleF fr = new RectangleF(2 + i * segW, 2, segW, Height - 4);
                Rectangle ir = new Rectangle((int)Math.Round(fr.X), (int)Math.Round(fr.Y), (int)Math.Round(fr.Width), (int)Math.Round(fr.Height));
                bool sel = i == selectedIndex;
                if (sel)
                {
                    using (GraphicsPath pp = FlatBtn.RoundPath(new Rectangle(ir.X, ir.Y, ir.Width - 1, ir.Height - 1), 8))
                    {
                        using (SolidBrush wb = new SolidBrush(Color.White)) g.FillPath(wb, pp);
                        using (Pen bp = new Pen(Color.FromArgb(226, 226, 223), 1F)) g.DrawPath(bp, pp);
                    }
                }
                Color tc;
                if (!Enabled) tc = Color.FromArgb(170, 170, 166);
                else if (sel) tc = Color.FromArgb(23, 23, 23);
                else if (i == hoverIndex) tc = Color.FromArgb(60, 60, 58);
                else tc = Color.FromArgb(120, 120, 116);
                TextRenderer.DrawText(g, Options[i], Font, ir, tc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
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
        private readonly Bitmap brandIcon;
        private readonly Bitmap brandWord;
        private readonly System.Windows.Forms.Timer anim;
        private double shown = 0;
        private double target = 0;
        private string statusText = "正在启动…";
        private bool allowClose = false;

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
            ShowInTaskbar = true;
            if (icon != null) this.Icon = icon;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            brandIcon = LoadResBitmap("brand_icon_128.png");
            brandWord = LoadResBitmap("brand_wordmark_web.png");
            anim = new System.Windows.Forms.Timer();
            anim.Interval = 16;
            anim.Tick += delegate
            {
                if (shown < target)
                {
                    double step = Math.Max(0.35, (target - shown) * 0.10);
                    shown = Math.Min(target, shown + step);
                    Invalidate();
                }
                else anim.Stop();
            };
            anim.Start();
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
        {            if (pct < 0) pct = 0;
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
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.White);
            int left = 28, top = 24, size = 26;
            if (brandIcon != null) g.DrawImage(brandIcon, new Rectangle(left, top, size, size));
            if (brandWord != null)
            {
                int wh = 18;
                int ww = (int)Math.Round((double)wh * brandWord.Width / brandWord.Height);
                g.DrawImage(brandWord, new Rectangle(left + size + 10, top + (size - wh) / 2 + 1, ww, wh));
            }
            else
            {
                using (Font bf = new Font("Segoe UI", 15F, FontStyle.Bold))
                using (SolidBrush br = new SolidBrush(Color.FromArgb(23, 23, 23))) g.DrawString("OffLineAI", bf, br, left + size + 10, top + 1);
            }
            using (Font tf = new Font("Microsoft YaHei UI", 7.5F))
            {
                TextRenderer.DrawText(g, "开源免费离线ai启动器", tf, new Point(left, top + size + 4), Color.FromArgb(152, 152, 148), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
            int by = 112, bh = 5, bw = ClientSize.Width - 56;
            using (Font sf = new Font("Microsoft YaHei UI", 10F))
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
                if (brandIcon != null) brandIcon.Dispose();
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
        private bool serviceReady = false;
        private bool busy = false;
        private bool exiting = false;
        private bool balloonShown = false;
        private int operation = 0;
        private List<ModelChoice> choices = new List<ModelChoice>();

        private Panel headerPanel;
        private SelectField modelField;
        private Segmented modeSeg;
        private Bitmap brandIconBmp;
        private Bitmap brandWordBmp;
        private string statusText = "未启动";
        private Color statusDotColor = Color.FromArgb(170, 170, 167);
        private Color statusTextColor = Color.FromArgb(115, 115, 115);
        private FlatBtn btnStart;
        private FlatBtn btnOpen;
        private FlatBtn btnStop;
        private FlatBtn btnExit;
        private LinkLabel lnkLogs;
        private NotifyIcon tray;
        private ContextMenuStrip trayMenu;
        private ChatForm chatForm;
        private int lastModelIndex = -1;
        private readonly bool quickStart;
        private bool allowShowPanel = false;
        private bool quickBootQueued = false;
        private StartupProgressForm progressForm = null;

        private static readonly Color Ink = Color.FromArgb(23, 23, 23);
        private static readonly Color Muted = Color.FromArgb(115, 115, 115);
        private static readonly Color Border = Color.FromArgb(224, 224, 221);
        private static readonly Color Soft = Color.FromArgb(245, 245, 243);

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

        public MainForm() : this(false) { }

        public MainForm(bool quickStart)
        {
            this.quickStart = quickStart;
            appDir = Application.StartupPath;
            launcherPath = Path.Combine(appDir, "launcher.ps1");
            logsDir = Path.Combine(appDir, "logs");
            portFile = Path.Combine(logsDir, "server.port");
            hubConfigPath = Path.Combine(appDir, "webui", "hub-config.js");
            panelConfigPath = Path.Combine(appDir, "panel.json");

            Text = "OffLineAI";
            ClientSize = new Size(480, 394);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 9.5F);
            DoubleBuffered = true;
            try
            {
                Icon ico = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ico != null) this.Icon = ico;
            }
            catch (Exception) { }
            BuildUi();
            BuildTray();
        }

        protected override void SetVisibleCore(bool value)
        {
            if (quickStart && !allowShowPanel)
            {
                if (!IsHandleCreated) CreateHandle();
                value = false;
                if (!quickBootQueued)
                {
                    quickBootQueued = true;
                    try { BeginInvoke(new Action(QuickBoot)); } catch (Exception) { }
                }
            }
            base.SetVisibleCore(value);
        }

        private void QuickBoot()
        {
            LoadChoices();
            LoadPanelSettings();
            Log("快速启动：直接加载模型并打开对话窗口");
            StartHubOnly();
            DetectExistingService();
            if (serviceReady && port > 0)
            {
                OpenChatWindow();
                return;
            }
            ModelChoice sel = SelectedChoice();
            if (sel == null || sel.Kind == "import" || sel.Kind == "store")
            {
                int pick = -1;
                for (int i = 0; i < choices.Count; i++) if (choices[i].Kind == "local") { pick = i; break; }
                if (pick >= 0) { modelField.SelectedIndex = pick; sel = SelectedChoice(); }
            }
            if (sel == null || sel.Kind == "import" || sel.Kind == "store")
            {
                allowShowPanel = true;
                ShowPanel();
                return;
            }
            progressForm = new StartupProgressForm(this.Icon);
            progressForm.SetProgress(2, "正在启动服务…");
            progressForm.Show();
            progressForm.Refresh();
            progressForm.Activate();
            StartSelectedInternal(true);
        }

        private void ProgressUpdate(int pct, string text)
        {
            StartupProgressForm pf = progressForm;
            if (pf != null)
            {
                try { pf.PostProgress(pct, text); } catch (Exception) { }
            }
        }

        private FlatBtn SecondaryButton(string text, int x, int y, int w, int h)
        {
            FlatBtn b = new FlatBtn();
            b.Location = new Point(x, y);
            b.Size = new Size(w, h);
            b.Text = text;
            b.Font = new Font("Microsoft YaHei UI", 9.5F);
            b.Radius = 10;
            b.FillColor = Color.White;
            b.FillHover = Soft;
            b.FillDown = Color.FromArgb(232, 232, 229);
            b.DisabledFill = Color.FromArgb(250, 250, 249);
            b.TextColor = Ink;
            b.DisabledText = Color.FromArgb(175, 175, 172);
            b.BorderColor = Border;
            return b;
        }

        private Bitmap LoadBrandBitmap(string resourceName)
        {
            try
            {
                using (Stream st = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
                {
                    if (st == null) return null;
                    using (Image img = Image.FromStream(st)) return new Bitmap(img);
                }
            }
            catch (Exception) { return null; }
        }

        private void BuildUi()
        {
            brandIconBmp = LoadBrandBitmap("brand_icon_128.png");
            brandWordBmp = LoadBrandBitmap("brand_wordmark_web.png");

            headerPanel = new Panel();
            headerPanel.Location = new Point(0, 0);
            headerPanel.Size = new Size(480, 76);
            headerPanel.BackColor = Color.White;
            headerPanel.Paint += new PaintEventHandler(BrandPaint);
            Controls.Add(headerPanel);

            Label lblModel = new Label();
            lblModel.AutoSize = true;
            lblModel.Location = new Point(28, 86);
            lblModel.Font = new Font("Microsoft YaHei UI", 9F);
            lblModel.ForeColor = Muted;
            lblModel.Text = "模型";
            Controls.Add(lblModel);

            modelField = new SelectField();
            modelField.Location = new Point(26, 108);
            modelField.Size = new Size(428, 42);
            modelField.Font = new Font("Microsoft YaHei UI", 10F);
            modelField.SelectedIndexChanged += delegate
            {
                SelectField.Item item = modelField.SelectedItem;
                ModelChoice sel = item != null ? item.Tag as ModelChoice : null;
                if (sel != null && sel.Kind == "import")
                {
                    RevertModelSelection();
                    ImportModel();
                    return;
                }
                if (sel != null && sel.Kind == "store")
                {
                    RevertModelSelection();
                    OpenStoreShortcut();
                    return;
                }
                if (sel != null) lastModelIndex = modelField.SelectedIndex;
                UpdateButtons();
            };
            Controls.Add(modelField);

            Label lblMode = new Label();
            lblMode.AutoSize = true;
            lblMode.Location = new Point(28, 166);
            lblMode.Font = new Font("Microsoft YaHei UI", 9F);
            lblMode.ForeColor = Muted;
            lblMode.Text = "启动后";
            Controls.Add(lblMode);

            modeSeg = new Segmented();
            modeSeg.Location = new Point(26, 188);
            modeSeg.Size = new Size(428, 38);
            modeSeg.Options = new string[] { "打开聊天窗口", "留在程序面板" };
            modeSeg.SelectedIndex = 0;
            modeSeg.Font = new Font("Microsoft YaHei UI", 9.5F);
            Controls.Add(modeSeg);

            btnStart = new FlatBtn();
            btnStart.Location = new Point(26, 244);
            btnStart.Size = new Size(428, 44);
            btnStart.Text = "启动";
            btnStart.Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold);
            btnStart.Radius = 11;
            btnStart.FillColor = Ink;
            btnStart.FillHover = Color.FromArgb(48, 48, 46);
            btnStart.FillDown = Color.FromArgb(72, 72, 69);
            btnStart.DisabledFill = Color.FromArgb(236, 236, 234);
            btnStart.DisabledText = Color.FromArgb(165, 165, 162);
            btnStart.TextColor = Color.White;
            btnStart.Click += delegate { StartSelected(); };
            Controls.Add(btnStart);

            btnOpen = SecondaryButton("打开界面", 26, 302, 207, 40);
            btnOpen.Enabled = false;
            btnOpen.Click += delegate { OpenChatWindow(); };
            Controls.Add(btnOpen);

            btnStop = SecondaryButton("停止", 247, 302, 207, 40);
            btnStop.Enabled = false;
            btnStop.Click += delegate { StopService(); };
            Controls.Add(btnStop);

            lnkLogs = new LinkLabel();
            lnkLogs.AutoSize = true;
            lnkLogs.Location = new Point(28, 355);
            lnkLogs.Font = new Font("Microsoft YaHei UI", 9F);
            lnkLogs.LinkColor = Muted;
            lnkLogs.ActiveLinkColor = Ink;
            lnkLogs.LinkBehavior = LinkBehavior.HoverUnderline;
            lnkLogs.Text = "查看日志";
            lnkLogs.Visible = false;
            lnkLogs.LinkClicked += delegate { OpenLogs(); };
            Controls.Add(lnkLogs);

            btnExit = new FlatBtn();
            btnExit.Location = new Point(376, 346);
            btnExit.Size = new Size(78, 34);
            btnExit.Text = "退出";
            btnExit.Font = new Font("Microsoft YaHei UI", 9.5F);
            btnExit.Radius = 9;
            btnExit.FillColor = Color.White;
            btnExit.FillHover = Soft;
            btnExit.FillDown = Color.FromArgb(232, 232, 229);
            btnExit.DisabledFill = Color.FromArgb(248, 248, 246);
            btnExit.TextColor = Muted;
            btnExit.DisabledText = Color.FromArgb(180, 180, 176);
            btnExit.BorderColor = Color.Transparent;
            btnExit.Click += delegate { StopAndExit(); };
            Controls.Add(btnExit);
        }

        private void RevertModelSelection()
        {
            int revert = (lastModelIndex >= 0 && lastModelIndex < choices.Count) ? lastModelIndex : (choices.Count > 0 ? 0 : -1);
            if (modelField.SelectedIndex != revert) modelField.SelectedIndex = revert;
        }

        private void BrandPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            int left = 26, top = 21, size = 28;
            if (brandIconBmp != null) g.DrawImage(brandIconBmp, new Rectangle(left, top, size, size));
            if (brandWordBmp != null)
            {
                int wh = 19;
                int ww = (int)Math.Round((double)wh * brandWordBmp.Width / brandWordBmp.Height);
                g.DrawImage(brandWordBmp, new Rectangle(left + size + 10, top + (size - wh) / 2 + 1, ww, wh));
            }
            else
            {
                using (Font f = new Font("Segoe UI", 15F, FontStyle.Bold))
                using (SolidBrush sb = new SolidBrush(Ink))
                    g.DrawString("OffLineAI", f, sb, left + size + 10, top + 2);
            }
            using (Font tf = new Font("Microsoft YaHei UI", 7.5F))
            {
                TextRenderer.DrawText(g, "开源免费离线ai启动器", tf, new Point(left, top + size + 4), Color.FromArgb(152, 152, 148), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
            using (Font sf = new Font("Microsoft YaHei UI", 9F))
            {
                Size sz = TextRenderer.MeasureText(g, statusText, sf, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                int right = 454;
                int tx = right - sz.Width;
                int cy = top + size / 2;
                using (SolidBrush db = new SolidBrush(statusDotColor)) g.FillEllipse(db, tx - 13, cy - 3, 6, 6);
                TextRenderer.DrawText(g, statusText, sf, new Rectangle(tx, cy - sz.Height / 2, sz.Width + 2, sz.Height + 2), statusTextColor, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
            using (Pen line = new Pen(Border, 1F)) g.DrawLine(line, 26, 75, 454, 75);
        }

        private void BuildTray()
        {
            trayMenu = new ContextMenuStrip();
            ToolStripMenuItem miPanel = new ToolStripMenuItem("程序面板");
            miPanel.Click += delegate { ShowPanel(); };
            ToolStripMenuItem miOpen = new ToolStripMenuItem("打开聊天窗口");
            miOpen.Click += delegate { OpenChatWindow(); };
            ToolStripMenuItem miBrowser = new ToolStripMenuItem("在浏览器打开");
            miBrowser.Click += delegate { OpenBrowserOnly(); };
            ToolStripMenuItem miExit = new ToolStripMenuItem("退出");
            miExit.Click += delegate { StopAndExit(); };
            trayMenu.Items.Add(miPanel);
            trayMenu.Items.Add(miOpen);
            trayMenu.Items.Add(miBrowser);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(miExit);
            tray = new NotifyIcon();
            tray.Icon = this.Icon;
            tray.Text = "OffLineAI";
            tray.ContextMenuStrip = trayMenu;
            tray.Visible = true;
            tray.DoubleClick += delegate { ShowPanel(); };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (quickStart) return;
            LoadChoices();
            LoadPanelSettings();
            Log("程序面板已显示；不自动启动网页或模型");
            Thread t = new Thread(new ThreadStart(StartHubOnly));
            t.IsBackground = true;
            t.Start();
            DetectExistingService();
        }

        private void StartHubOnly()
        {
            try
            {
                hub = new Hub(appDir);
                if (hub.Start())
                {
                    hubPort = hub.Port;
                    Log("本机助手服务已启动，端口=" + hubPort);
                    WriteHubConfig(null, "");
                }
                else Log("本机助手服务启动失败：没有可用端口");
            }
            catch (Exception ex) { Log("本机助手服务异常：" + ex.Message); }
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

        private void LoadChoices()
        {
            ModelChoice selectedNow = SelectedChoice();
            string selectedKey = selectedNow != null ? ChoiceKey(selectedNow) : "";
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
            choices = list;
            List<SelectField.Item> view = new List<SelectField.Item>();
            foreach (ModelChoice c in choices)
            {
                string hint = c.Kind == "cloud" ? "在线" : "";
                view.Add(new SelectField.Item(c.Name, hint, c, false));
            }
            view.Add(new SelectField.Item("导入模型…", "", new ModelChoice { Kind = "import", Id = "__import__", Name = "导入模型…" }, true));
            view.Add(new SelectField.Item("模型商店…", "", new ModelChoice { Kind = "store", Id = "__store__", Name = "模型商店…" }, true));
            modelField.SetItems(view);
            int pick = -1;
            for (int i = 0; i < choices.Count; i++) if (ChoiceKey(choices[i]) == selectedKey) { pick = i; break; }
            if (pick < 0)
            {
                for (int i = 0; i < choices.Count; i++) if (choices[i].Id == "qwen2.5-1.5b-instruct-q4_k_m") { pick = i; break; }
            }
            if (pick < 0 && choices.Count > 0) pick = 0;
            if (pick >= 0) modelField.SelectedIndex = pick;
            lastModelIndex = pick;
            UpdateButtons();
        }

        private ModelChoice SelectedChoice()
        {
            SelectField.Item it = modelField != null ? modelField.SelectedItem : null;
            return it != null ? it.Tag as ModelChoice : null;
        }

        private string ChoiceKey(ModelChoice c) { return c.Kind + ":" + c.Id; }

        private void LoadPanelSettings()
        {
            try
            {
                if (!File.Exists(panelConfigPath)) return;
                Dictionary<string, object> j = js.DeserializeObject(File.ReadAllText(panelConfigPath, Encoding.UTF8)) as Dictionary<string, object>;
                if (j == null) return;
                string kind = Str(j.ContainsKey("kind") ? j["kind"] : null);
                string id = Str(j.ContainsKey("id") ? j["id"] : null);
                for (int i = 0; i < choices.Count; i++) if (choices[i].Kind == kind && choices[i].Id == id) { modelField.SelectedIndex = i; break; }
                bool openWeb = !j.ContainsKey("openWeb") || Str(j["openWeb"]).ToLower() != "false";
                modeSeg.SelectedIndex = openWeb ? 0 : 1;
            }
            catch (Exception) { }
        }

        private void SavePanelSettings(ModelChoice c)
        {
            try
            {
                Dictionary<string, object> j = new Dictionary<string, object>();
                j["kind"] = c.Kind;
                j["id"] = c.Id;
                j["openWeb"] = modeSeg.SelectedIndex == 0;
                File.WriteAllText(panelConfigPath, js.Serialize(j), new UTF8Encoding(false));
            }
            catch (Exception ex) { Log("保存面板设置失败：" + ex.Message); }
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

        private double TotalRamGB()
        {
            try
            {
                MEMORYSTATUSEX mem = new MEMORYSTATUSEX();
                mem.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(ref mem)) return Math.Round(mem.ullTotalPhys / 1073741824.0, 1);
            }
            catch (Exception) { }
            return 0;
        }

        private void StartSelected() { StartSelectedInternal(false); }

        private void StartSelectedInternal(bool auto)
        {
            if (busy) return;
            ModelChoice c = SelectedChoice();
            if (c == null || c.Kind == "import" || c.Kind == "store") { MessageBox.Show(this, "请先下载或导入一个模型。", "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (!auto && c.Kind == "local" && c.MinRamGB > 0)
            {
                double ram = TotalRamGB();
                if (ram > 0 && c.MinRamGB > ram)
                {
                    DialogResult dr = MessageBox.Show(this, c.Name + " 至少需要 " + c.MinRamGB + " GB 内存，这台电脑只有 " + ram + " GB。\n\n强行加载可能失败或非常卡顿，仍然尝试吗？", "配置不足", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (dr != DialogResult.Yes) return;
                }
            }
            SavePanelSettings(c);
            busy = true;
            operation++;
            int myOp = operation;
            string launchId = DateTime.UtcNow.Ticks.ToString();
            SetStatus("正在启动…", false);
            UpdateButtons();
            Thread t = new Thread(delegate() { DoStart(c, launchId, myOp); });
            t.IsBackground = true;
            t.Start();
        }

        private void DoStart(ModelChoice c, string launchId, int myOp)
        {
            try
            {
                ProgressUpdate(5, "正在启动本机服务…");
                if (hub == null) StartHubOnly();
                if (!IsServiceRunning())
                {
                    string so, se;
                    int code = RunLauncher("-NoBrowser", out so, out se);
                    Log("启动脚本退出码=" + code);
                    if (code != 0) throw new Exception((so + "\n" + se).Trim());
                }
                port = ReadPort();
                WriteHubConfig(c, launchId);
                ProgressUpdate(16, c.Kind == "local" ? ("正在加载 " + c.Name + "…") : "正在准备对话服务…");
                if (c.Kind == "local") LoadLocalModel(c, myOp);
                if (myOp != operation) return;
                ProgressUpdate(100, "已就绪");
                BeginInvoke(new Action(delegate { OnReady(c, myOp); }));
            }
            catch (Exception ex)
            {
                Log("启动失败：" + ex.Message);
                try { BeginInvoke(new Action(delegate { if (myOp == operation) OnFailed(ex.Message); })); }
                catch (Exception) { }
            }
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

        private void LoadLocalModel(ModelChoice c, int myOp)
        {
            ProgressUpdate(20, "正在加载 " + c.Name + "…");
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
                if (myOp != operation) return;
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
                ProgressUpdate(20 + (int)(74 * frac), "正在加载 " + c.Name + "…");
                Thread.Sleep(500);
            }
            throw new Exception("模型加载超时，请查看 logs\\server.err.log。");
        }

        private void OnReady(ModelChoice c, int myOp)
        {
            if (exiting || IsDisposed || myOp != operation) return;
            busy = false;
            serviceReady = true;
            SetStatus("运行中", true);
            UpdateButtons();
            Log("已启动：" + c.Name + "；打开聊天窗口=" + (quickStart || modeSeg.SelectedIndex == 0));
            if (quickStart)
            {
                StartupProgressForm pf = progressForm;
                progressForm = null;
                if (pf != null)
                {
                    try { pf.PostProgress(100, "已就绪，正在打开对话窗口…"); } catch (Exception) { }
                    System.Windows.Forms.Timer ct = new System.Windows.Forms.Timer();
                    ct.Interval = 280;
                    ct.Tick += delegate
                    {
                        ct.Stop();
                        ct.Dispose();
                        try { pf.FinishAndClose(); } catch (Exception) { }
                        if (!exiting && !IsDisposed) OpenChatWindow();
                    };
                    ct.Start();
                }
                else OpenChatWindow();
                return;
            }
            if (modeSeg.SelectedIndex == 0) OpenChatWindow();
        }

        private void OnFailed(string msg)
        {
            if (progressForm != null)
            {
                try { progressForm.FinishAndClose(); } catch (Exception) { }
                progressForm = null;
            }
            busy = false;
            serviceReady = IsServiceRunning();
            SetStatus(serviceReady ? "服务已启动，模型加载失败" : "启动失败", false);
            if (!serviceReady) { statusDotColor = Color.FromArgb(220, 38, 38); statusTextColor = Color.FromArgb(180, 35, 24); if (headerPanel != null) headerPanel.Invalidate(); }
            lnkLogs.Visible = true;
            UpdateButtons();
            string show = msg == null ? "" : msg.Replace("\r", " ").Replace("\n", " ").Trim();
            if (show.Length > 450) show = show.Substring(show.Length - 450);
            MessageBox.Show(this, "启动未完成。\n\n" + show, "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Error);
            if (quickStart && !exiting && !IsDisposed)
            {
                allowShowPanel = true;
                ShowPanel();
            }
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

        private void DetectExistingService()
        {
            if (!IsServiceRunning()) { serviceReady = false; UpdateButtons(); return; }
            serviceReady = true;
            port = ReadPort();
            SetStatus("运行中", true);
            UpdateButtons();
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
                if (!File.Exists(launcherPath)) { stderr = "找不到 launcher.ps1，请确认 U 盘文件完整。"; return 2; }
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

        private void SetStatus(string text, bool running)
        {
            statusText = text;
            statusDotColor = running ? Color.FromArgb(22, 163, 74) : Color.FromArgb(174, 174, 171);
            statusTextColor = running ? Ink : Muted;
            if (headerPanel != null) headerPanel.Invalidate();
        }

        private void UpdateButtons()
        {
            ModelChoice sel = SelectedChoice();
            bool validSel = sel != null && sel.Kind != "import" && sel.Kind != "store";
            btnStart.Enabled = !busy && !serviceReady && validSel;
            btnOpen.Enabled = !busy && serviceReady;
            btnStop.Enabled = !busy && serviceReady;
            if (modelField != null) modelField.Enabled = !busy;
            if (modeSeg != null) modeSeg.Enabled = !busy;
        }

        private void OpenChatWindow() { OpenChatWindow(false); }

        private void OpenChatWindow(bool storeMode)
        {
            if (!serviceReady || port <= 0) { MessageBox.Show(this, "请先选择模型并点击启动。", "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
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
                    chatForm.Show();
                    chatForm.WindowState = FormWindowState.Normal;
                    chatForm.Activate();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法打开程序聊天窗口：" + ex.Message + "\n改用浏览器打开。", "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                OpenBrowserOnly();
            }
        }

        private void OpenStoreShortcut()
        {
            if (serviceReady && port > 0) { OpenChatWindow(true); return; }
            if (hubPort > 0)
            {
                string url = "http://127.0.0.1:" + hubPort + "/webui/index.html?store=1&standalone=1";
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
                        chatForm.Show();
                        chatForm.WindowState = FormWindowState.Normal;
                        chatForm.Activate();
                    }
                    return;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "无法打开模型商店窗口：" + ex.Message, "模型商店", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            MessageBox.Show(this, "本机助手服务尚未就绪，请稍候再试。", "模型商店", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OpenBrowserOnly()
        {
            if (!serviceReady || port <= 0) { MessageBox.Show(this, "请先选择模型并点击启动。", "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            try { Process.Start("http://127.0.0.1:" + port + "/"); }
            catch (Exception ex) { MessageBox.Show(this, "无法打开浏览器：" + ex.Message, "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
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

        private void StopService()
        {
            if (busy || !serviceReady) return;
            busy = true;
            operation++;
            SetStatus("正在停止…", false);
            UpdateButtons();
            Thread t = new Thread(delegate()
            {
                string so, se;
                int code = RunLauncher("-Stop", out so, out se);
                Log("停止脚本退出码=" + code);
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        if (exiting || IsDisposed) return;
                        busy = false;
                        serviceReady = false;
                        port = 0;
                        CloseChatWindow();
                        SetStatus(code == 0 ? "未启动" : "停止失败", false);
                        UpdateButtons();
                    }));
                }
                catch (Exception) { }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void ImportModel()
        {
            if (busy) return;
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "选择要导入的 GGUF 模型";
                ofd.Filter = "GGUF 模型 (*.gguf)|*.gguf";
                ofd.CheckFileExists = true;
                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                string src = ofd.FileName;
                try
                {
                    byte[] head = new byte[4];
                    using (FileStream fs = File.OpenRead(src)) if (fs.Read(head, 0, 4) < 4) throw new Exception("文件太小");
                    if (head[0] != 0x47 || head[1] != 0x47 || head[2] != 0x55 || head[3] != 0x46) throw new Exception("不是有效的 GGUF 模型文件");
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                string modelsDir = Path.Combine(appDir, "models");
                if (!Directory.Exists(modelsDir)) Directory.CreateDirectory(modelsDir);
                string name = Path.GetFileName(src);
                foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
                string target = Path.Combine(modelsDir, name);
                if (string.Equals(Path.GetFullPath(src), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) { LoadChoices(); return; }
                if (File.Exists(target))
                {
                    string baseName = Path.GetFileNameWithoutExtension(name);
                    for (int i = 2; i < 1000; i++)
                    {
                        string cand = Path.Combine(modelsDir, baseName + "_" + i + ".gguf");
                        if (!File.Exists(cand)) { target = cand; break; }
                    }
                }
                busy = true;
                SetStatus("正在导入模型…", false);
                UpdateButtons();
                string targetName = Path.GetFileName(target);
                Thread t = new Thread(delegate()
                {
                    string err = null;
                    try { File.Copy(src, target, false); }
                    catch (Exception ex) { err = ex.Message; }
                    try
                    {
                        BeginInvoke(new Action(delegate
                        {
                            if (exiting || IsDisposed) return;
                            busy = false;
                            serviceReady = IsServiceRunning();
                            if (serviceReady) port = ReadPort();
                            SetStatus(err == null ? (serviceReady ? "运行中" : "未启动") : "导入失败", serviceReady && err == null);
                            LoadChoices();
                            UpdateButtons();
                            if (err == null) MessageBox.Show(this, "已导入：" + targetName, "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            else MessageBox.Show(this, "导入失败：" + err, "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }));
                    }
                    catch (Exception) { }
                });
                t.IsBackground = true;
                t.Start();
            }
        }

        private void StopAndExit()
        {
            if (exiting) return;
            exiting = true;
            operation++;
            busy = true;
            SetStatus("正在退出…", false);
            UpdateButtons();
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
                        Close();
                    }));
                }
                catch (Exception) { }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void HideToTray()
        {
            Hide();
            if (!balloonShown)
            {
                balloonShown = true;
                try { tray.ShowBalloonTip(3000, "OffLineAI", serviceReady ? "服务继续在后台运行。" : "程序面板已收进系统托盘。", ToolTipIcon.Info); }
                catch (Exception) { }
            }
        }

        private void ShowPanel()
        {
            allowShowPanel = true;
            if (!Visible) Show(); else Activate();
            WindowState = FormWindowState.Normal;
            Activate();
            try { SetForegroundWindow(Handle); } catch (Exception) { }
        }

        private void OpenLogs()
        {
            try
            {
                if (!Directory.Exists(logsDir)) Directory.CreateDirectory(logsDir);
                Process.Start("explorer.exe", "\"" + logsDir + "\"");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason != CloseReason.WindowsShutDown)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try { if (hub != null) hub.Stop(); } catch (Exception) { }
            try { if (tray != null) { tray.Visible = false; tray.Dispose(); } } catch (Exception) { }
            base.OnFormClosed(e);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = FormWindowState.Normal;
                HideToTray();
            }
        }
    }
}
