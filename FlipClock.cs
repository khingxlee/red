using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

static class Cfg
{
    public static int Idx = 0;
    public static bool H24 = true;
    public static readonly Color[] Colors = { Color.FromArgb(184, 184, 184), Color.FromArgb(255, 176, 0), Color.FromArgb(63, 214, 224) };
    public static readonly string[] Names = { "Silver", "Amber", "Aqua" };
    const string Key = @"Software\FlipClock";

    public static void Load()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key))
            {
                if (k != null)
                {
                    Idx = Convert.ToInt32(k.GetValue("Color", 0));
                    H24 = Convert.ToInt32(k.GetValue("H24", 1)) == 1;
                }
            }
        }
        catch { }
        if (Idx < 0 || Idx > 2) Idx = 0;
    }

    public static void Save()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key))
            {
                k.SetValue("Color", Idx);
                k.SetValue("H24", H24 ? 1 : 0);
            }
        }
        catch { }
    }
}

static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main(string[] args)
    {
        try { SetProcessDPIAware(); } catch { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Cfg.Load();
        // Windows passes /s (run), /c (settings) or /p (preview) to screensavers.
        string a = args.Length > 0 ? args[0].ToLowerInvariant().Trim() : "";
        char mode = (a.Length >= 2 && (a[0] == '/' || a[0] == '-')) ? a[1] : ' ';
        if (mode == 'p') return;
        if (mode == 'c') { Application.Run(new SettingsForm()); return; }
        Application.Run(new ClockForm(mode == 's'));
    }
}

class Unit { public string Cur = "", Prev = ""; public long Start = -1; }

class ClockForm : Form
{
    const int FlipMs = 600;
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);

    static readonly Color CardCol = Color.FromArgb(34, 34, 34);
    readonly bool saver;
    readonly Stopwatch sw = Stopwatch.StartNew();
    readonly Unit[] U = { new Unit(), new Unit(), new Unit() };
    readonly RectangleF[] cards = new RectangleF[3];
    readonly Timer timer = new Timer();
    readonly StringFormat fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
    FontFamily fam;
    Font font;
    string ampm = "";
    RectangleF menuRect;
    bool menuOpen, barVisible = true, gotStart;
    long lastMove;
    Point startPt;

    public ClockForm(bool saver)
    {
        this.saver = saver;
        try { fam = new FontFamily("Bahnschrift"); } catch { fam = new FontFamily("Segoe UI"); }
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = Screen.PrimaryScreen.Bounds;
        BackColor = Color.Black;
        ShowInTaskbar = !saver;
        TopMost = saver;
        Text = "Flip Clock";
        if (saver) Cursor = Cursors.None;
        else SetThreadExecutionState(0x80000002); // keep the screen on while the app is open
        DoLayout();
        timer.Interval = 30;
        timer.Tick += (s, e) => Tick();
        timer.Start();
        Tick();
    }

    void DoLayout()
    {
        float W = ClientSize.Width, H = ClientSize.Height;
        float w = Math.Min(W * 0.29f, H * 0.44f), h = w * 1.3f, gap = W * 0.024f;
        float x0 = (W - (3 * w + 2 * gap)) / 2, y0 = (H - h) / 2;
        for (int i = 0; i < 3; i++) cards[i] = new RectangleF(x0 + i * (w + gap), y0, w, h);
        float size;
        using (Bitmap bm = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bm))
        using (Font f = new Font(fam, 100f, FontStyle.Bold, GraphicsUnit.Pixel))
        {
            SizeF m = g.MeasureString("88", f, PointF.Empty, StringFormat.GenericTypographic);
            size = Math.Min(h * 0.8f, w * 0.84f * 100f / m.Width);
        }
        if (font != null) font.Dispose();
        font = new Font(fam, size, FontStyle.Bold, GraphicsUnit.Pixel);
    }

    void Tick()
    {
        DateTime d = DateTime.Now;
        int h = d.Hour;
        if (Cfg.H24) ampm = "";
        else { ampm = h >= 12 ? "PM" : "AM"; h %= 12; if (h == 0) h = 12; }
        string[] v = { h.ToString("00"), d.Minute.ToString("00"), d.Second.ToString("00") };
        long now = sw.ElapsedMilliseconds;
        bool dirty = false;
        for (int i = 0; i < 3; i++)
        {
            Unit u = U[i];
            if (u.Cur != v[i])
            {
                if (u.Cur == "") { u.Cur = v[i]; u.Prev = v[i]; }
                else { u.Prev = u.Cur; u.Cur = v[i]; u.Start = now; }
                dirty = true;
            }
            if (u.Start >= 0)
            {
                dirty = true;
                if (now - u.Start >= FlipMs) u.Start = -1;
            }
        }
        if (!saver && barVisible && !menuOpen && now - lastMove > 4000)
        {
            barVisible = false; Cursor = Cursors.None; dirty = true;
        }
        if (dirty) Invalidate();
    }

    static GraphicsPath Round(RectangleF r, float rad)
    {
        GraphicsPath p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // Draws the top or bottom half of a card, squashed vertically toward the centre line by s.
    void Half(Graphics g, RectangleF r, bool top, string text, float s)
    {
        if (s <= 0.001f) return;
        float mid = r.Top + r.Height / 2;
        GraphicsState st = g.Save();
        g.TranslateTransform(0, mid);
        g.ScaleTransform(1, s);
        g.TranslateTransform(0, -mid);
        g.SetClip(top ? new RectangleF(r.Left, r.Top, r.Width, r.Height / 2)
                      : new RectangleF(r.Left, mid, r.Width, r.Height / 2));
        using (GraphicsPath path = Round(r, r.Width * 0.09f))
        using (SolidBrush b = new SolidBrush(CardCol))
            g.FillPath(b, path);
        using (SolidBrush br = new SolidBrush(Cfg.Colors[Cfg.Idx]))
            g.DrawString(text, font, br, new RectangleF(r.Left, r.Top + font.Size * 0.04f, r.Width, r.Height), fmt);
        g.Restore(st);
    }

    void DrawCard(Graphics g, RectangleF r, Unit u, string tag)
    {
        float mid = r.Top + r.Height / 2;
        double p = u.Start < 0 ? 1.0 : Math.Min(1.0, (double)(sw.ElapsedMilliseconds - u.Start) / FlipMs);
        bool flipping = p < 1.0;
        Half(g, r, true, u.Cur, 1f);
        Half(g, r, false, flipping ? u.Prev : u.Cur, 1f);
        if (flipping)
        {
            if (p < 0.5) Half(g, r, true, u.Prev, (float)(1 - 2 * p));
            else Half(g, r, false, u.Cur, (float)(2 * p - 1));
        }
        g.FillRectangle(Brushes.Black, r.Left, mid - 1.5f, r.Width, 3f);
        if (tag.Length > 0)
        {
            using (Font f = new Font("Segoe UI", r.Height * 0.07f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush br = new SolidBrush(Cfg.Colors[Cfg.Idx]))
                g.DrawString(tag, f, br, r.Left + r.Width * 0.06f, r.Bottom - r.Height * 0.13f);
        }
    }

    static string BatteryText()
    {
        PowerStatus ps = SystemInformation.PowerStatus;
        if ((ps.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) != 0) return null;
        float lv = ps.BatteryLifePercent;
        if (lv < 0f || lv > 1f) return null;
        return ((int)Math.Round(lv * 100)).ToString() + "%" + (ps.PowerLineStatus == PowerLineStatus.Online ? " charging" : "");
    }

    void DrawBar(Graphics g)
    {
        if (!saver && !barVisible) return;
        float W = ClientSize.Width, H = ClientSize.Height;
        float pad = W * 0.03f, y = H * 0.025f;
        using (Font f = new Font("Segoe UI", H * 0.026f, FontStyle.Regular, GraphicsUnit.Pixel))
        using (SolidBrush br = new SolidBrush(Color.FromArgb(170, 170, 170)))
        {
            g.DrawString(DateTime.Now.ToString("dddd, d MMM yyyy"), f, br, pad, y);
            string bat = BatteryText();
            if (bat != null)
            {
                SizeF sz = g.MeasureString(bat, f);
                g.DrawString(bat, f, br, (W - sz.Width) / 2, y);
            }
            if (!saver)
            {
                SizeF sz = g.MeasureString("Menu", f);
                menuRect = new RectangleF(W - pad - sz.Width - 24, y - 6, sz.Width + 24, sz.Height + 12);
                using (Pen pen = new Pen(Color.FromArgb(70, 70, 70)))
                    g.DrawRectangle(pen, menuRect.X, menuRect.Y, menuRect.Width, menuRect.Height);
                g.DrawString("Menu", f, br, menuRect.X + 12, y);
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.Clear(Color.Black);
        for (int i = 0; i < 3; i++) DrawCard(g, cards[i], U[i], i == 0 ? ampm : "");
        DrawBar(g);
    }

    void ShowMenu()
    {
        ContextMenuStrip m = new ContextMenuStrip();
        m.BackColor = Color.FromArgb(24, 24, 24);
        m.ForeColor = Color.Gainsboro;
        m.Font = new Font("Segoe UI", 11f);
        for (int i = 0; i < 3; i++)
        {
            int k = i;
            ToolStripMenuItem it = new ToolStripMenuItem(Cfg.Names[i]);
            it.Checked = Cfg.Idx == i;
            it.Click += (s, e) => { Cfg.Idx = k; Cfg.Save(); Invalidate(); };
            m.Items.Add(it);
        }
        m.Items.Add(new ToolStripSeparator());
        ToolStripMenuItem t12 = new ToolStripMenuItem("12-hour");
        t12.Checked = !Cfg.H24;
        t12.Click += (s, e) => { Cfg.H24 = false; Cfg.Save(); Tick(); };
        ToolStripMenuItem t24 = new ToolStripMenuItem("24-hour");
        t24.Checked = Cfg.H24;
        t24.Click += (s, e) => { Cfg.H24 = true; Cfg.Save(); Tick(); };
        m.Items.Add(t12);
        m.Items.Add(t24);
        menuOpen = true;
        m.Closed += (s, e) => { menuOpen = false; lastMove = sw.ElapsedMilliseconds; };
        m.Show(this, new Point((int)menuRect.Right, (int)menuRect.Bottom + 4), ToolStripDropDownDirection.BelowLeft);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (saver)
        {
            if (!gotStart) { gotStart = true; startPt = e.Location; return; }
            if (Math.Abs(e.X - startPt.X) + Math.Abs(e.Y - startPt.Y) > 12) Close();
            return;
        }
        lastMove = sw.ElapsedMilliseconds;
        if (!barVisible) { barVisible = true; Cursor = Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (saver) { Close(); return; }
        if (barVisible && menuRect.Contains(e.Location)) ShowMenu();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (saver || e.KeyCode == Keys.Escape) Close();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Stop();
        base.OnFormClosed(e);
    }
}

class SettingsForm : Form
{
    int idx = Cfg.Idx;

    public SettingsForm()
    {
        Text = "Flip Clock Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(300, 190);
        Controls.Add(new Label { Text = "Clock color", Left = 16, Top = 14, AutoSize = true });
        Button[] bs = new Button[3];
        Action mark = () =>
        {
            for (int j = 0; j < 3; j++)
            {
                bs[j].FlatAppearance.BorderSize = j == idx ? 3 : 1;
                bs[j].FlatAppearance.BorderColor = j == idx ? Color.Black : Color.Gray;
            }
        };
        for (int i = 0; i < 3; i++)
        {
            int k = i;
            Button b = new Button { Left = 16 + i * 70, Top = 40, Width = 60, Height = 40, BackColor = Cfg.Colors[i], FlatStyle = FlatStyle.Flat };
            b.Click += (s, e) => { idx = k; mark(); };
            bs[i] = b;
            Controls.Add(b);
        }
        mark();
        Controls.Add(new Label { Text = "Time format", Left = 16, Top = 96, AutoSize = true });
        RadioButton r12 = new RadioButton { Text = "12-hour", Left = 16, Top = 118, AutoSize = true, Checked = !Cfg.H24 };
        RadioButton r24 = new RadioButton { Text = "24-hour", Left = 110, Top = 118, AutoSize = true, Checked = Cfg.H24 };
        Controls.Add(r12); Controls.Add(r24);
        Button ok = new Button { Text = "OK", Left = 124, Top = 152, Width = 80, DialogResult = DialogResult.OK };
        ok.Click += (s, e) => { Cfg.Idx = idx; Cfg.H24 = r24.Checked; Cfg.Save(); };
        Button cancel = new Button { Text = "Cancel", Left = 210, Top = 152, Width = 80, DialogResult = DialogResult.Cancel };
        Controls.Add(ok); Controls.Add(cancel);
        AcceptButton = ok; CancelButton = cancel;
    }
}
