// Popup.cs - the custom flyout that opens from the tray icon (replaces the stock context menu).
// Owner-drawn, no child controls: one Form paints a list of rows and chip rows and does its own hit testing.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

// ---------------------------------------------------------------- per-monitor DPI helpers
// The app is system-DPI aware (manifest). The flyout alone runs as per-monitor aware, so it stays crisp
// at the DPI of whichever monitor it opens on, even right after the scale was changed from this very menu.
static class Dpix
{
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint flags; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);

    public static readonly IntPtr PerMonitor = new IntPtr(-4);    // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
    public static readonly IntPtr SystemAware = new IntPtr(-2);   // DPI_AWARENESS_CONTEXT_SYSTEM_AWARE

    // Returns the previous context (Zero if the OS has no such API).
    public static IntPtr Set(IntPtr ctx)
    {
        try { return SetThreadDpiAwarenessContext(ctx); } catch { return IntPtr.Zero; }
    }
    public static void Restore(IntPtr old) { if (old != IntPtr.Zero) Set(old); }

    public static int For(IntPtr h)
    {
        try { uint d = GetDpiForWindow(h); return d == 0 ? 96 : (int)d; } catch { return 96; }
    }

    // Cursor position and the work area (screen minus taskbar) of the monitor under it, in the thread's DPI context.
    public static Point CursorPos()
    {
        POINT p; GetCursorPos(out p); return new Point(p.X, p.Y);
    }
    public static Rectangle WorkArea(Point pt)
    {
        POINT p; p.X = pt.X; p.Y = pt.Y;
        MONITORINFO mi = new MONITORINFO(); mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
        IntPtr m = MonitorFromPoint(p, 2);   // nearest
        if (m == IntPtr.Zero || !GetMonitorInfo(m, ref mi)) return Screen.PrimaryScreen.WorkingArea;
        return Rectangle.FromLTRB(mi.rcWork.L, mi.rcWork.T, mi.rcWork.R, mi.rcWork.B);
    }
}

class Theme
{
    public Color Bg, Border, Hover, Text, Sub, Chip, ChipHover, Accent, AccentHover, AccentText, Track;

    public static Theme Current()
    {
        bool light = false;
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object v = k == null ? null : k.GetValue("SystemUsesLightTheme");
                light = v is int && (int)v == 1;
            }
        }
        catch { }
        Theme t = new Theme();
        t.Accent = Color.FromArgb(0x1F, 0x6F, 0xEB); t.AccentHover = Color.FromArgb(0x3B, 0x82, 0xF0); t.AccentText = Color.White;
        if (light)
        {
            t.Bg = Color.FromArgb(0xF6, 0xF6, 0xF7); t.Border = Color.FromArgb(0xD4, 0xD4, 0xD8);
            t.Hover = Color.FromArgb(0xE6, 0xE7, 0xEA); t.Text = Color.FromArgb(0x1B, 0x1B, 0x1F); t.Sub = Color.FromArgb(0x62, 0x62, 0x6B);
            t.Chip = Color.FromArgb(0xE4, 0xE5, 0xE9); t.ChipHover = Color.FromArgb(0xD6, 0xD8, 0xDD); t.Track = Color.FromArgb(0xB8, 0xB9, 0xC0);
        }
        else
        {
            t.Bg = Color.FromArgb(0x24, 0x25, 0x29); t.Border = Color.FromArgb(0x45, 0x46, 0x4C);
            t.Hover = Color.FromArgb(0x34, 0x35, 0x3A); t.Text = Color.FromArgb(0xF2, 0xF2, 0xF4); t.Sub = Color.FromArgb(0x9C, 0x9D, 0xA6);
            t.Chip = Color.FromArgb(0x38, 0x39, 0x3F); t.ChipHover = Color.FromArgb(0x46, 0x47, 0x4E); t.Track = Color.FromArgb(0x6A, 0x6B, 0x73);
        }
        return t;
    }
}

enum Kind { Header, Label, Preset, Nav, Chips, Toggle, Buttons, Sep, Back, Option }

class Chip
{
    public string Text = "";
    public bool On;
    public Action Click;
    public Rectangle R;   // content coordinates
}

class Item
{
    public Kind Kind;
    public string Text = "", Sub = "", Hint = "";
    public bool On;
    public bool Plain;         // Label drawn as ordinary text instead of a small caption
    public Action Click;       // for Preset / Nav / Toggle / Back / Option
    public bool HideFirst;     // close the flyout before running the action (it opens a dialog or changes the mode)
    public List<Chip> Chips = new List<Chip>();
    public Rectangle R;        // content coordinates (view coordinates for the sticky item)
    public Item(Kind k) { Kind = k; }
}

class Hit
{
    public Item I; public Chip C;
    public Rectangle R { get { return C != null ? C.R : I.R; } }
}

class PopupForm : Form
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
    const int WM_DPICHANGED = 0x02E0;
    const int LogicalWidth = 344;

    TrayApp app;
    Theme th = Theme.Current();
    float sc = 1f;
    bool rounded;
    Font fBig, fText, fBold, fSmall, fCap;

    List<Item> items = new List<Item>();
    Item sticky;
    string page = "main";
    int scroll, contentH, viewH, stickyH;
    List<Hit> hits = new List<Hit>();
    int hot = -1, pressed = -1;
    int lastHide;
    bool wasActive;   // only a flyout that was activated closes when it loses focus
    Point anchor;

    public PopupForm(TrayApp app)
    {
        this.app = app;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false; ShowIcon = false; TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x80;        // WS_EX_TOOLWINDOW: no taskbar button, not in Alt+Tab
            cp.ClassStyle |= 0x20000;  // CS_DROPSHADOW
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int pref = 2;   // DWMWCP_ROUND (Windows 11); fails harmlessly on Windows 10
        rounded = DwmSetWindowAttribute(Handle, 33, ref pref, 4) == 0;
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        wasActive = true;
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!wasActive) return;   // Windows refused to hand us the foreground; stay open until clicked
        HidePopup();
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == WM_DPICHANGED && Visible) BeginInvoke((MethodInvoker)delegate { if (Visible) Rebuild(false); });
    }

    // ---------------------------------------------------------------- show / hide
    public void HidePopup()
    {
        if (!Visible) return;
        Hide();
        lastHide = Environment.TickCount;
    }

    // Click on the tray icon: open, or close if already open.
    public void Toggle()
    {
        if (Visible) { HidePopup(); return; }
        // Clicking the icon deactivates (and so hides) the flyout just before this call; don't reopen it.
        if (unchecked(Environment.TickCount - lastHide) < 300) return;
        IntPtr old = Dpix.Set(Dpix.PerMonitor);
        try
        {
            page = "main"; scroll = 0; hot = -1; wasActive = false;
            IntPtr h = Handle;   // create the window while per-monitor aware
            anchor = Dpix.CursorPos();
            Rebuild(true);
            Show();
            Activate();
            SetForegroundWindow(h);
        }
        finally { Dpix.Restore(old); }
    }

    int S(float v) { return (int)Math.Round(v * sc); }

    void MakeFonts()
    {
        foreach (Font f in new Font[] { fBig, fText, fBold, fSmall, fCap }) if (f != null) f.Dispose();
        fBig = new Font("Segoe UI", S(22), FontStyle.Bold, GraphicsUnit.Pixel);
        fText = new Font("Segoe UI", S(13), FontStyle.Regular, GraphicsUnit.Pixel);
        fBold = new Font("Segoe UI", S(13), FontStyle.Bold, GraphicsUnit.Pixel);
        fSmall = new Font("Segoe UI", S(11.5f), FontStyle.Regular, GraphicsUnit.Pixel);
        fCap = new Font("Segoe UI", S(10.5f), FontStyle.Bold, GraphicsUnit.Pixel);
    }

    // Rebuilds the rows from the live display state, lays them out, sizes and positions the window.
    void Rebuild(bool entering)
    {
        sc = Dpix.For(Handle) / 96f;
        th = Theme.Current();
        MakeFonts();
        if (page == "res") BuildResolutionPage(); else BuildMainPage();
        DoLayout();
        if (entering && page == "res") CenterOnCurrent();
        PlaceAndSize();
        Invalidate();
    }

    // ---------------------------------------------------------------- pages
    static string Mult(int w, int h) { return w + " × " + h; }

    void BuildMainPage()
    {
        State s = app.Read();
        items.Clear(); sticky = null;

        Item hd = new Item(Kind.Header);
        hd.Text = Mult(s.W, s.H);
        hd.Sub = s.Hz + " Hz   ·   " + (s.HaveScale ? s.Cur + "%" : "scale n/a") + "   ·   " + Display.OrientationName(s.Orient);
        items.Add(hd);

        List<Display.Monitor> mons = Display.Monitors();
        if (mons.Count > 1)
        {
            Item row = new Item(Kind.Chips); row.Text = "Display";
            foreach (Display.Monitor m in mons)
            {
                Display.Monitor mm = m;
                Chip c = new Chip();
                c.Text = m.Number + (m.Primary ? "  Main" : "");
                c.On = (app.TargetDev == null && m.Primary) || app.TargetDev == m.Dev;
                c.Click = delegate { app.SelectMonitor(mm); };
                row.Chips.Add(c);
            }
            items.Add(row);
        }

        List<Preset> presets = app.Presets;
        Item pl = new Item(Kind.Label); pl.Text = "PRESETS"; items.Add(pl);
        if (presets.Count == 0)
        {
            Item none = new Item(Kind.Label); none.Text = "None yet. Use “Save current as preset” below."; none.Plain = true; items.Add(none);
        }
        foreach (Preset p in presets)
        {
            Preset pp = p;
            Item it = new Item(Kind.Preset);
            it.Text = p.Label.Length > 0 ? p.Label : Mult(p.W, p.H);
            it.Sub = p.Detail();
            it.Hint = p.Hotkey;
            it.On = p.Matches(s);
            it.Click = delegate { app.ApplyPreset(pp); };
            items.Add(it);
        }

        Item al = new Item(Kind.Label); al.Text = "ADJUST"; items.Add(al);

        Item res = new Item(Kind.Nav); res.Text = "Resolution"; res.Sub = Mult(s.W, s.H);
        res.Click = delegate { page = "res"; scroll = 0; Rebuild(true); };
        items.Add(res);

        List<int> rates = Display.Rates(app.TargetDev, s.W, s.H);
        if (rates.Count > 0)
        {
            Item row = new Item(Kind.Chips); row.Text = "Refresh rate"; row.HideFirst = true;
            foreach (int r in rates)
            {
                int rr = r;
                Chip c = new Chip(); c.Text = r + " Hz"; c.On = r == s.Hz;
                c.Click = delegate { app.PickRate(rr); };
                row.Chips.Add(c);
            }
            items.Add(row);
        }

        if (s.HaveScale)
        {
            Item row = new Item(Kind.Chips); row.Text = "Scale"; row.Hint = "recommended " + s.Rec + "%";
            foreach (int v in Dpi.Steps(s.Min, s.Max))
            {
                int vv = v;
                Chip c = new Chip(); c.Text = v + "%"; c.On = v == s.Cur;
                c.Click = delegate { app.PickScale(vv); };
                row.Chips.Add(c);
            }
            items.Add(row);
        }

        Item rot = new Item(Kind.Chips); rot.Text = "Rotate"; rot.HideFirst = true;
        string[] deg = { "0°", "90°", "180°", "270°" };
        for (int o = 0; o < 4; o++)
        {
            int oo = o;
            Chip c = new Chip(); c.Text = deg[o]; c.On = o == s.Orient;
            c.Click = delegate { app.PickOrientation(oo); };
            rot.Chips.Add(c);
        }
        items.Add(rot);

        items.Add(new Item(Kind.Sep));

        Item au = new Item(Kind.Toggle); au.Text = "Start with Windows"; au.On = TrayApp.AutostartOn();
        au.Click = delegate { TrayApp.SetAutostart(!TrayApp.AutostartOn()); };
        items.Add(au);

        if (app.HasRules)
        {
            Item ar = new Item(Kind.Toggle); ar.Text = "Auto-apply rules"; ar.On = app.RulesEnabled;
            ar.Click = delegate { app.RulesEnabled = !app.RulesEnabled; };
            items.Add(ar);
        }

        items.Add(ButtonRow(Btn("Save current as preset…", app.SaveCurrentAsPreset), Btn("Edit presets…", app.EditPresets)));
        items.Add(ButtonRow(Btn("About", AboutBox.Show), Btn("Exit", app.Quit)));
    }

    static Chip Btn(string text, Action a) { Chip c = new Chip(); c.Text = text; c.Click = a; return c; }

    static Item ButtonRow(params Chip[] chips)
    {
        Item it = new Item(Kind.Buttons); it.HideFirst = true;
        it.Chips.AddRange(chips);
        return it;
    }

    static string Aspect(int w, int h)
    {
        double r = (double)w / h;
        int[][] known = { new[] { 16, 9 }, new[] { 16, 10 }, new[] { 4, 3 }, new[] { 3, 2 }, new[] { 5, 4 }, new[] { 21, 9 }, new[] { 32, 9 }, new[] { 5, 3 }, new[] { 9, 16 }, new[] { 10, 16 } };
        foreach (int[] k in known) if (Math.Abs(r - (double)k[0] / k[1]) < 0.02) return k[0] + ":" + k[1];
        return "";
    }

    void BuildResolutionPage()
    {
        State s = app.Read();
        items.Clear();
        sticky = new Item(Kind.Back); sticky.Text = "Resolution";
        sticky.Click = delegate { page = "main"; scroll = 0; Rebuild(false); };
        foreach (int[] r in Display.Resolutions(app.TargetDev))
        {
            int rw = r[0], rh = r[1];
            Item it = new Item(Kind.Option);
            it.Text = Mult(rw, rh); it.Hint = Aspect(rw, rh);
            it.On = rw == s.W && rh == s.H;
            it.HideFirst = true;
            it.Click = delegate { app.PickResolution(rw, rh); };
            items.Add(it);
        }
    }

    void CenterOnCurrent()
    {
        foreach (Item it in items)
            if (it.On) { scroll = Math.Max(0, it.R.Top - viewH / 2 + it.R.Height / 2); ClampScroll(); return; }
    }

    // ---------------------------------------------------------------- layout
    Size Measure(Graphics g, string t, Font f)
    {
        return TextRenderer.MeasureText(g, t, f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }

    void DoLayout()
    {
        int w = S(LogicalWidth), pad = S(8), y = pad;
        hits.Clear();
        stickyH = sticky != null ? S(48) : 0;
        if (sticky != null) { sticky.R = new Rectangle(0, 0, w, stickyH); AddHit(sticky, null); }

        using (Graphics g = CreateGraphics())
        {
            foreach (Item it in items)
            {
                int h;
                switch (it.Kind)
                {
                    case Kind.Header: h = S(70); break;
                    case Kind.Label: h = S(26); break;
                    case Kind.Preset: h = S(48); break;
                    case Kind.Nav: h = S(40); break;
                    case Kind.Toggle: h = S(40); break;
                    case Kind.Option: h = S(34); break;
                    case Kind.Sep: h = S(11); break;
                    case Kind.Buttons: h = S(44); break;
                    default: h = LayChips(g, it, w - 2 * pad, pad, y); break;   // Chips
                }
                it.R = new Rectangle(pad, y, w - 2 * pad, h);
                if (it.Kind == Kind.Buttons) LayButtons(it);
                if (it.Kind == Kind.Preset || it.Kind == Kind.Nav || it.Kind == Kind.Toggle || it.Kind == Kind.Option) AddHit(it, null);
                foreach (Chip c in it.Chips) AddHit(it, c);
                y += h;
            }
        }
        contentH = y + pad;
        Rectangle wa = Dpix.WorkArea(anchor);
        int maxClient = wa.Height - S(16);
        viewH = Math.Min(contentH, maxClient - stickyH);
        ClampScroll();
    }

    void AddHit(Item i, Chip c) { Hit h = new Hit(); h.I = i; h.C = c; hits.Add(h); }

    // Flows chips left to right, wrapping; returns the row height.
    int LayChips(Graphics g, Item it, int width, int x0, int y0)
    {
        int cap = S(24), chipH = S(30), gap = S(6), x = 0, y = cap;
        foreach (Chip c in it.Chips)
        {
            int cw = Math.Max(S(46), Measure(g, c.Text, fText).Width + S(24));
            if (x > 0 && x + cw > width) { x = 0; y += chipH + gap; }
            c.R = new Rectangle(x0 + x, y0 + y, cw, chipH);
            x += cw + gap;
        }
        return y + chipH + S(10);
    }

    void LayButtons(Item it)
    {
        int n = it.Chips.Count, gap = S(8), bh = S(32);
        int bw = (it.R.Width - gap * (n - 1)) / Math.Max(1, n);
        for (int i = 0; i < n; i++)
            it.Chips[i].R = new Rectangle(it.R.Left + i * (bw + gap), it.R.Top + S(6), bw, bh);
    }

    void PlaceAndSize()
    {
        int w = S(LogicalWidth), h = stickyH + viewH, m = S(8);
        Rectangle wa = Dpix.WorkArea(anchor);
        int x = anchor.X >= wa.Left + wa.Width / 2 ? wa.Right - w - m : wa.Left + m;
        int y = anchor.Y >= wa.Top + wa.Height / 2 ? wa.Bottom - h - m : wa.Top + m;
        SetBounds(x, y, w, h);
    }

    void ClampScroll() { scroll = Math.Max(0, Math.Min(scroll, Math.Max(0, contentH - viewH))); }

    // ---------------------------------------------------------------- interaction
    Rectangle ViewRect(Hit h)
    {
        Rectangle r = h.R;
        return h.I.Kind == Kind.Back ? r : new Rectangle(r.X, r.Y - scroll + stickyH, r.Width, r.Height);
    }

    int HitAt(Point p)
    {
        for (int i = hits.Count - 1; i >= 0; i--)
        {
            bool isSticky = hits[i].I.Kind == Kind.Back;
            if (!isSticky && (p.Y < stickyH || p.Y >= stickyH + viewH)) continue;
            if (ViewRect(hits[i]).Contains(p)) return i;
        }
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = HitAt(e.Location);
        if (i != hot) { hot = i; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (hot != -1) { hot = -1; Invalidate(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        pressed = HitAt(e.Location);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int i = HitAt(e.Location);
        if (i >= 0 && i == pressed) Fire(hits[i]);
        pressed = -1;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        scroll -= e.Delta / 120 * S(48);
        ClampScroll();
        hot = HitAt(PointToClient(Cursor.Position));
        Invalidate();
    }

    void Fire(Hit h)
    {
        Action a = h.C != null ? h.C.Click : h.I.Click;
        if (a == null) return;
        if (h.I.HideFirst) HidePopup();
        // Dialogs and display changes run as a normal (system-DPI) UI action, not per-monitor.
        IntPtr old = Dpix.Set(Dpix.SystemAware);
        try { a(); }
        catch (Exception ex) { app.Notify(ex.Message); }
        finally { Dpix.Restore(old); }
        if (Visible) { hot = -1; Rebuild(false); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (key == Keys.Escape) { HidePopup(); return true; }
        if ((key == Keys.Enter || key == Keys.Space) && hot >= 0 && hot < hits.Count) { Fire(hits[hot]); return true; }
        if (key == Keys.Down || key == Keys.Up || key == Keys.Left || key == Keys.Right || key == Keys.Tab) { MoveFocus(key); return true; }
        return base.ProcessCmdKey(ref msg, key);
    }

    void MoveFocus(Keys key)
    {
        if (hits.Count == 0) return;
        if (hot < 0 || hot >= hits.Count) hot = key == Keys.Up ? hits.Count - 1 : 0;
        else if (key == Keys.Tab) hot = (hot + 1) % hits.Count;
        else
        {
            Rectangle cur = hits[hot].R;
            int best = -1; long bestScore = long.MaxValue;
            for (int i = 0; i < hits.Count; i++)
            {
                if (i == hot) continue;
                Rectangle r = hits[i].R;
                int dy = r.Top - cur.Top, dx = r.Left - cur.Left;
                bool ok, horizontal = key == Keys.Left || key == Keys.Right;
                if (key == Keys.Down) ok = dy > 0;
                else if (key == Keys.Up) ok = dy < 0;
                else if (key == Keys.Right) ok = dy == 0 && dx > 0;
                else ok = dy == 0 && dx < 0;
                if (!ok) continue;
                long score = horizontal ? Math.Abs(dx) : (long)Math.Abs(dy) * 100000 + Math.Abs(dx);
                if (score < bestScore) { bestScore = score; best = i; }
            }
            if (best >= 0) hot = best;
        }
        EnsureVisible();
        Invalidate();
    }

    void EnsureVisible()
    {
        if (hot < 0 || hot >= hits.Count || hits[hot].I.Kind == Kind.Back) return;
        Rectangle r = hits[hot].R;
        if (r.Top < scroll) scroll = r.Top - S(8);
        else if (r.Bottom > scroll + viewH) scroll = r.Bottom - viewH + S(8);
        ClampScroll();
    }

    // ---------------------------------------------------------------- painting
    static GraphicsPath Round(Rectangle r, int rad)
    {
        GraphicsPath p = new GraphicsPath();
        if (rad <= 0) { p.AddRectangle(r); return p; }
        int d = rad * 2;
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    void Fill(Graphics g, Rectangle r, Color c, int rad)
    {
        using (GraphicsPath p = Round(r, rad)) using (Brush b = new SolidBrush(c)) g.FillPath(b, p);
    }

    void Txt(Graphics g, string t, Font f, Color c, Rectangle r, TextFormatFlags extra)
    {
        TextRenderer.DrawText(g, t, f, r, c,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | extra);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(th.Bg);

        int oy = stickyH - scroll;
        GraphicsState st = g.Save();
        g.SetClip(new Rectangle(0, stickyH, ClientSize.Width, viewH));
        foreach (Item it in items) DrawItem(g, it, oy);
        g.Restore(st);
        if (sticky != null) DrawItem(g, sticky, 0);

        if (contentH > viewH)   // slim scroll indicator
        {
            int barH = Math.Max(S(24), (int)((long)viewH * viewH / contentH));
            int ty = stickyH + (int)((long)(viewH - barH) * scroll / Math.Max(1, contentH - viewH));
            Fill(g, new Rectangle(ClientSize.Width - S(5), ty + S(2), S(3), barH - S(4)), th.Track, S(2));
        }

        using (GraphicsPath bp = Round(new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1), rounded ? S(8) : 0))
        using (Pen pen = new Pen(th.Border, 1)) g.DrawPath(pen, bp);
    }

    bool IsHot(Item it, Chip c)
    {
        if (hot < 0 || hot >= hits.Count) return false;
        return hits[hot].I == it && hits[hot].C == c;
    }

    void DrawItem(Graphics g, Item it, int oy)
    {
        Rectangle r = it.R; r.Offset(0, oy);
        int pad = S(10);
        switch (it.Kind)
        {
            case Kind.Header:
                Txt(g, it.Text, fBig, th.Text, new Rectangle(r.X + pad, r.Y + S(6), r.Width - pad, S(32)), TextFormatFlags.Left);
                Txt(g, it.Sub, fSmall, th.Sub, new Rectangle(r.X + pad, r.Y + S(38), r.Width - pad, S(20)), TextFormatFlags.Left);
                break;

            case Kind.Label:
                if (it.Plain) Txt(g, it.Text, fSmall, th.Sub, new Rectangle(r.X + pad, r.Y, r.Width - pad, r.Height), TextFormatFlags.Left);
                else Txt(g, it.Text, fCap, th.Sub, new Rectangle(r.X + pad, r.Y + S(6), r.Width - pad, r.Height - S(6)), TextFormatFlags.Left);
                break;

            case Kind.Preset:
            {
                if (IsHot(it, null)) Fill(g, r, th.Hover, S(6));
                if (it.On) Fill(g, new Rectangle(r.X + S(1), r.Y + S(11), S(3), r.Height - S(22)), th.Accent, S(2));
                Color tc = it.On ? th.Accent : th.Text;
                int right = r.Right - S(34), hintW = 0;
                if (it.Hint.Length > 0)
                {
                    hintW = Measure(g, it.Hint, fSmall).Width + S(16);
                    Rectangle kb = new Rectangle(right - hintW, r.Y + (r.Height - S(22)) / 2, hintW, S(22));
                    using (GraphicsPath kp = Round(kb, S(5))) using (Pen kpen = new Pen(th.Border)) g.DrawPath(kpen, kp);
                    Txt(g, it.Hint, fSmall, th.Sub, kb, TextFormatFlags.HorizontalCenter);
                    hintW += S(8);
                }
                int tx = r.X + pad + S(4);
                Txt(g, it.Text, fBold, tc, new Rectangle(tx, r.Y + S(6), right - hintW - tx, S(20)), TextFormatFlags.Left);
                Txt(g, it.Sub, fSmall, th.Sub, new Rectangle(tx, r.Y + S(26), right - hintW - tx, S(16)), TextFormatFlags.Left);
                if (it.On) DrawCheck(g, new Rectangle(r.Right - S(30), r.Y, S(22), r.Height), th.Accent);
                break;
            }

            case Kind.Nav:
                if (IsHot(it, null)) Fill(g, r, th.Hover, S(6));
                Txt(g, it.Text, fText, th.Text, new Rectangle(r.X + pad, r.Y, S(120), r.Height), TextFormatFlags.Left);
                Txt(g, it.Sub, fText, th.Sub, new Rectangle(r.X + S(120), r.Y, r.Width - S(120) - S(30), r.Height), TextFormatFlags.Right);
                DrawChevron(g, r.Right - S(18), r.Y + r.Height / 2, false, th.Sub);
                break;

            case Kind.Toggle:
            {
                if (IsHot(it, null)) Fill(g, r, th.Hover, S(6));
                Txt(g, it.Text, fText, th.Text, new Rectangle(r.X + pad, r.Y, r.Width - S(70), r.Height), TextFormatFlags.Left);
                Rectangle sw = new Rectangle(r.Right - S(48), r.Y + (r.Height - S(20)) / 2, S(38), S(20));
                if (it.On) Fill(g, sw, th.Accent, S(10));
                else { using (GraphicsPath sp = Round(sw, S(10))) using (Pen spen = new Pen(th.Sub, Math.Max(1, S(1.5f)))) g.DrawPath(spen, sp); }
                int kd = S(12);
                Rectangle knob = new Rectangle(it.On ? sw.Right - kd - S(4) : sw.Left + S(4), sw.Y + (sw.Height - kd) / 2, kd, kd);
                using (Brush kb2 = new SolidBrush(it.On ? Color.White : th.Sub)) g.FillEllipse(kb2, knob);
                break;
            }

            case Kind.Option:
                if (IsHot(it, null)) Fill(g, r, th.Hover, S(6));
                Txt(g, it.Text, it.On ? fBold : fText, it.On ? th.Accent : th.Text, new Rectangle(r.X + pad + S(4), r.Y, S(170), r.Height), TextFormatFlags.Left);
                Txt(g, it.Hint, fSmall, th.Sub, new Rectangle(r.X + S(190), r.Y, r.Width - S(190) - S(36), r.Height), TextFormatFlags.Right);
                if (it.On) DrawCheck(g, new Rectangle(r.Right - S(30), r.Y, S(22), r.Height), th.Accent);
                break;

            case Kind.Back:
                if (IsHot(it, null)) Fill(g, new Rectangle(r.X + S(8), r.Y + S(6), r.Width - S(16), r.Height - S(12)), th.Hover, S(6));
                DrawChevron(g, r.X + S(22), r.Y + r.Height / 2, true, th.Text);
                Txt(g, it.Text, fBold, th.Text, new Rectangle(r.X + S(42), r.Y, r.Width - S(50), r.Height), TextFormatFlags.Left);
                using (Pen p = new Pen(th.Border)) g.DrawLine(p, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);
                break;

            case Kind.Sep:
                using (Pen p = new Pen(th.Border)) g.DrawLine(p, r.X + pad, r.Y + r.Height / 2, r.Right - pad, r.Y + r.Height / 2);
                break;

            case Kind.Chips:
                Txt(g, it.Text, fText, th.Text, new Rectangle(r.X + pad, r.Y + S(2), r.Width / 2, S(20)), TextFormatFlags.Left);
                if (it.Hint.Length > 0)
                    Txt(g, it.Hint, fSmall, th.Sub, new Rectangle(r.X + r.Width / 2, r.Y + S(2), r.Width / 2 - pad, S(20)), TextFormatFlags.Right);
                foreach (Chip c in it.Chips) DrawChip(g, c, oy, IsHot(it, c));
                break;

            case Kind.Buttons:
                foreach (Chip c in it.Chips) DrawChip(g, c, oy, IsHot(it, c));
                break;
        }
    }

    void DrawChip(Graphics g, Chip c, int oy, bool hv)
    {
        Rectangle r = c.R; r.Offset(0, oy);
        Color bg = c.On ? (hv ? th.AccentHover : th.Accent) : (hv ? th.ChipHover : th.Chip);
        Fill(g, r, bg, S(6));
        Txt(g, c.Text, c.On ? fBold : fText, c.On ? th.AccentText : th.Text, r, TextFormatFlags.HorizontalCenter);
    }

    void DrawCheck(Graphics g, Rectangle r, Color c)
    {
        int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        using (Pen p = new Pen(c, Math.Max(2f, S(2f))))
        {
            p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
            g.DrawLines(p, new Point[] { new Point(cx - S(5), cy), new Point(cx - S(1.5f), cy + S(4)), new Point(cx + S(5), cy - S(4)) });
        }
    }

    void DrawChevron(Graphics g, int cx, int cy, bool left, Color c)
    {
        int d = S(4), dir = left ? -1 : 1;
        using (Pen p = new Pen(c, Math.Max(1.5f, S(1.6f))))
        {
            p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
            g.DrawLines(p, new Point[] { new Point(cx - dir * d / 2, cy - d), new Point(cx + dir * d / 2, cy), new Point(cx - dir * d / 2, cy + d) });
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (Font f in new Font[] { fBig, fText, fBold, fSmall, fCap }) if (f != null) f.Dispose();
        base.Dispose(disposing);
    }
}
