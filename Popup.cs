// Popup.cs - the custom flyout that opens from the tray icon (replaces the stock context menu).
// Owner-drawn: one Form paints a list of rows, chip rows and preset tiles and does its own hit testing.
// The only real child controls are two TextBoxes that appear on the preset editor page.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

// ---------------------------------------------------------------- per-monitor DPI helpers
// The app is system-DPI aware (manifest). The flyout and its dialogs run as per-monitor aware, so they stay
// crisp at the DPI of whichever monitor they open on, even right after the scale was changed from this menu.
static class Dpix
{
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint flags; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);

    public static readonly IntPtr PerMonitor = new IntPtr(-4);    // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2

    // Returns the previous context (Zero if the OS has no such API).
    public static IntPtr Set(IntPtr ctx)
    {
        try { return SetThreadDpiAwarenessContext(ctx); } catch { return IntPtr.Zero; }
    }
    public static void Restore(IntPtr old) { if (old != IntPtr.Zero) Set(old); }

    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int type, out uint dx, out uint dy);

    // DPI of the monitor under a point, so a window can be sized for the monitor it is about to land on.
    public static int ForPoint(Point pt)
    {
        try
        {
            POINT p; p.X = pt.X; p.Y = pt.Y;
            uint dx, dy;
            IntPtr m = MonitorFromPoint(p, 2);
            if (m != IntPtr.Zero && GetDpiForMonitor(m, 0, out dx, out dy) == 0 && dx > 0) return (int)dx;
        }
        catch { }
        return 96;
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
    public Color Bg, Border, Hover, Text, Sub, Chip, ChipHover, Accent, AccentHover, AccentText, Track, Warn;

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
            t.Warn = Color.FromArgb(0xB4, 0x23, 0x18);
        }
        else
        {
            t.Bg = Color.FromArgb(0x24, 0x25, 0x29); t.Border = Color.FromArgb(0x45, 0x46, 0x4C);
            t.Hover = Color.FromArgb(0x34, 0x35, 0x3A); t.Text = Color.FromArgb(0xF2, 0xF2, 0xF4); t.Sub = Color.FromArgb(0x9C, 0x9D, 0xA6);
            t.Chip = Color.FromArgb(0x38, 0x39, 0x3F); t.ChipHover = Color.FromArgb(0x46, 0x47, 0x4E); t.Track = Color.FromArgb(0x6A, 0x6B, 0x73);
            t.Warn = Color.FromArgb(0xFF, 0x8A, 0x7A);
        }
        return t;
    }
}

// Drawing helpers shared by the flyout and the confirmation dialog.
static class Ui
{
    public static GraphicsPath Round(Rectangle r, int rad)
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

    public static void Fill(Graphics g, Rectangle r, Color c, int rad)
    {
        using (GraphicsPath p = Round(r, rad)) using (Brush b = new SolidBrush(c)) g.FillPath(b, p);
    }

    public static void Txt(Graphics g, string t, Font f, Color c, Rectangle r, TextFormatFlags extra)
    {
        TextRenderer.DrawText(g, t, f, r, c,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | extra);
    }

    const TextFormatFlags WrapFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top;

    public static void Wrap(Graphics g, string t, Font f, Color c, Rectangle r)
    {
        TextRenderer.DrawText(g, t, f, r, c, WrapFlags);
    }

    public static int WrapHeight(Graphics g, string t, Font f, int width)
    {
        return TextRenderer.MeasureText(g, t, f, new Size(width, int.MaxValue), WrapFlags).Height;
    }
}

enum Kind { Header, Label, Tiles, Nav, Chips, Toggle, Buttons, Sep, Back, Option, Text, Link, Field }

// A chip, a button, or a preset tile.
class Chip
{
    public string Text = "";
    public bool On;
    public Action Click;
    public Rectangle R;   // content coordinates

    // preset tiles only
    public bool Tile, Empty;
    public string L1 = "", L2 = "", L3 = "";
    public Action Alt;        // the pencil icon (edit)
    public Rectangle AltR;
}

class Item
{
    public Kind Kind;
    public string Text = "", Sub = "", Hint = "";
    public bool On;
    public bool Plain;         // Label drawn as ordinary text instead of a small caption
    public bool Warn;          // Label drawn in the warning colour
    public Action Click;       // for Nav / Toggle / Back / Option / Link
    public bool HideFirst;     // close the flyout before running the action (it opens a dialog or changes the mode)
    public TextBox Box;        // for Field
    public List<Chip> Chips = new List<Chip>();
    public Rectangle R;        // content coordinates (view coordinates for the sticky item)
    public Item(Kind k) { Kind = k; }
}

class Hit
{
    public Item I; public Chip C; public bool Alt;
    public Rectangle R { get { return C != null ? (Alt ? C.AltR : C.R) : I.R; } }
}

class PopupForm : Form
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
    const int WM_DPICHANGED = 0x02E0;
    const int LogicalWidth = 360;
    const int Slots = 3;
    const string RepoUrl = "https://github.com/duckytheworrier/SwitchResW";

    TrayApp app;
    Theme th = Theme.Current();
    float sc = 1f;
    bool rounded, cueSet;
    Font fBig, fText, fBold, fSmall, fCap;
    TextBox nameBox, appBox;

    List<Item> items = new List<Item>();
    Item sticky;
    string page = "main";
    int scroll, contentH, viewH, stickyH;
    List<Hit> hits = new List<Hit>();
    int hot = -1, pressed = -1;
    int lastHide;
    bool wasActive;   // only a flyout that was activated closes when it loses focus
    Point anchor;

    // preset editor state
    Preset draft;
    int draftIndex = -1;
    bool pickForDraft, capturing, deleteArmed;
    string error = "";

    public PopupForm(TrayApp app)
    {
        this.app = app;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false; ShowIcon = false; TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        nameBox = MakeBox(24);
        appBox = MakeBox(40);
        Controls.Add(nameBox);
        Controls.Add(appBox);
    }

    static TextBox MakeBox(int max)
    {
        TextBox t = new TextBox();
        t.BorderStyle = BorderStyle.None; t.MaxLength = max; t.Visible = false;
        return t;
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
        capturing = false;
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
            page = "main"; scroll = 0; hot = -1; wasActive = false; capturing = false; error = ""; pickForDraft = false;
            IntPtr h = Handle;   // create the window and the text boxes while per-monitor aware
            IntPtr b1 = nameBox.Handle, b2 = appBox.Handle;
            if (!cueSet) { SendMessage(b2, 0x1501, IntPtr.Zero, "e.g. game.exe"); cueSet = true; }   // EM_SETCUEBANNER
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
        nameBox.Font = fText; appBox.Font = fText;
        nameBox.BackColor = appBox.BackColor = th.Chip;
        nameBox.ForeColor = appBox.ForeColor = th.Text;
    }

    // Rebuilds the rows from the live display state, lays them out, sizes and positions the window.
    void Rebuild(bool entering)
    {
        if (page == "edit" && draft != null) { draft.Label = nameBox.Text.Trim(); draft.OnApp = appBox.Text.Trim(); }
        sc = Dpix.ForPoint(anchor) / 96f;
        th = Theme.Current();
        MakeFonts();
        if (page == "res") BuildResolutionPage();
        else if (page == "edit") BuildEditPage();
        else if (page == "about") BuildAboutPage();
        else BuildMainPage();
        DoLayout();
        if (entering && page == "res") CenterOnCurrent();
        PlaceAndSize();
        PlaceBoxes();
        Invalidate();
    }

    // ---------------------------------------------------------------- pages
    static string Mult(int w, int h) { return w + " × " + h; }

    static Item Cap(string t) { Item i = new Item(Kind.Label); i.Text = t; return i; }

    Chip Btn(string text, Action a) { Chip c = new Chip(); c.Text = text; c.Click = a; return c; }

    static Item ButtonRow(bool hideFirst, params Chip[] chips)
    {
        Item it = new Item(Kind.Buttons); it.HideFirst = hideFirst;
        it.Chips.AddRange(chips);
        return it;
    }

    void Go(string p) { page = p; scroll = 0; capturing = false; error = ""; Rebuild(p == "res"); }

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

        Item pl = Cap("PRESETS"); pl.Hint = "click to apply  ·  ✎ to edit"; items.Add(pl);
        items.Add(BuildTiles(s));

        items.Add(Cap("ADJUST"));

        Item res = new Item(Kind.Nav); res.Text = "Resolution"; res.Sub = Mult(s.W, s.H);
        res.Click = delegate { pickForDraft = false; Go("res"); };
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

        items.Add(ButtonRow(false, Btn("About", delegate { Go("about"); }), Btn("Exit", app.Quit)));
    }

    // Up to three preset slots side by side; the first free slot shows an "Add" tile.
    Item BuildTiles(State s)
    {
        Item row = new Item(Kind.Tiles);
        List<Preset> presets = app.Presets;
        for (int i = 0; i < Slots; i++)
        {
            Chip c = new Chip(); c.Tile = true;
            if (i < presets.Count)
            {
                Preset p = presets[i]; int idx = i;
                c.Text = p.Label.Length > 0 ? p.Label : p.W + "x" + p.H;
                c.L1 = p.W + "×" + p.H;
                string a = p.Scale > 0 ? p.Scale + "%" : p.Scale < 0 ? "auto" : "";
                string b = p.Hz > 0 ? p.Hz + " Hz" : "";
                c.L2 = a.Length > 0 && b.Length > 0 ? a + " · " + b : a + b;
                c.L3 = p.Hotkey;
                c.On = p.Matches(s);
                c.Click = delegate { app.ApplyPreset(p); };
                c.Alt = delegate { EnterEdit(p, idx); };
            }
            else if (i == presets.Count)
            {
                c.Empty = true; c.Text = "Add";
                c.Click = delegate { EnterEdit(NewDraft(), -1); };
            }
            else break;
            row.Chips.Add(c);
        }
        return row;
    }

    Preset NewDraft()
    {
        State s = app.Read();
        Preset d = new Preset();
        d.Label = "Preset " + (app.Presets.Count + 1);
        d.W = s.W; d.H = s.H; d.Hz = s.Hz; d.Scale = s.HaveScale ? s.Cur : 0;
        return d;
    }

    void EnterEdit(Preset p, int idx)
    {
        draft = p.Clone(); draftIndex = idx; deleteArmed = false;
        nameBox.Text = draft.Label; appBox.Text = draft.OnApp;
        Go("edit");
    }

    void BuildEditPage()
    {
        items.Clear();
        sticky = new Item(Kind.Back); sticky.Text = draftIndex < 0 ? "New preset" : "Edit preset";
        sticky.Click = delegate { Go("main"); };

        items.Add(Cap("NAME"));
        Item nf = new Item(Kind.Field); nf.Box = nameBox; items.Add(nf);

        Item res = new Item(Kind.Nav); res.Text = "Resolution"; res.Sub = Mult(draft.W, draft.H);
        res.Click = delegate { pickForDraft = true; Go("res"); };
        items.Add(res);

        Item hz = new Item(Kind.Chips); hz.Text = "Refresh rate";
        hz.Chips.Add(DraftChip("Keep", draft.Hz == 0, delegate { draft.Hz = 0; }));
        foreach (int r in Display.Rates(app.TargetDev, draft.W, draft.H))
        {
            int rr = r;
            hz.Chips.Add(DraftChip(r + " Hz", draft.Hz == r, delegate { draft.Hz = rr; }));
        }
        items.Add(hz);

        Item sc2 = new Item(Kind.Chips); sc2.Text = "Scale";
        sc2.Chips.Add(DraftChip("Keep", draft.Scale == 0, delegate { draft.Scale = 0; }));
        sc2.Chips.Add(DraftChip("Auto", draft.Scale < 0, delegate { draft.Scale = -1; }));
        foreach (int v in new int[] { 100, 125, 150, 175, 200, 250, 300 })
        {
            int vv = v;
            sc2.Chips.Add(DraftChip(v + "%", draft.Scale == v, delegate { draft.Scale = vv; }));
        }
        items.Add(sc2);

        Item hk = new Item(Kind.Nav); hk.Text = "Shortcut";
        hk.Sub = capturing ? "Press keys…" : (draft.Hotkey.Length > 0 ? draft.Hotkey : "None");
        hk.Click = delegate { capturing = true; error = ""; ActiveControl = null; Focus(); Rebuild(false); };
        items.Add(hk);
        if (capturing)
        {
            Item hint = Cap("Press Ctrl or Alt plus a key.  Backspace clears, Esc cancels."); hint.Plain = true; items.Add(hint);
        }

        items.Add(Cap("AUTO-APPLY (OPTIONAL)"));
        Item af = new Item(Kind.Field); af.Box = appBox; items.Add(af);
        Item pw = new Item(Kind.Chips); pw.Text = "Power";
        pw.Chips.Add(DraftChip("Off", draft.OnPower.Length == 0, delegate { draft.OnPower = ""; }));
        pw.Chips.Add(DraftChip("On AC", draft.OnPower == "ac", delegate { draft.OnPower = "ac"; }));
        pw.Chips.Add(DraftChip("On battery", draft.OnPower == "battery", delegate { draft.OnPower = "battery"; }));
        items.Add(pw);

        if (error.Length > 0) { Item er = Cap(error); er.Plain = true; er.Warn = true; items.Add(er); }

        items.Add(new Item(Kind.Sep));
        items.Add(ButtonRow(false, Btn("Use current display", delegate { UseCurrent(); })));

        Chip save = Btn("Save", SaveDraft); save.On = true;
        if (draftIndex >= 0)
            items.Add(ButtonRow(false,
                Btn(deleteArmed ? "Click again to delete" : "Delete", delegate
                {
                    if (!deleteArmed) { deleteArmed = true; return; }
                    app.DeletePresetAt(draftIndex);
                    page = "main"; scroll = 0;
                }), save));
        else items.Add(ButtonRow(false, Btn("Cancel", delegate { page = "main"; scroll = 0; }), save));
    }

    static Chip DraftChip(string text, bool on, Action a) { Chip c = new Chip(); c.Text = text; c.On = on; c.Click = a; return c; }

    void UseCurrent()
    {
        State s = app.Read();
        draft.W = s.W; draft.H = s.H; draft.Hz = s.Hz; draft.Scale = s.HaveScale ? s.Cur : 0;
    }

    void SaveDraft()
    {
        draft.Label = nameBox.Text.Trim(); draft.OnApp = appBox.Text.Trim();
        if (draft.Label.Length == 0) draft.Label = draft.W + "x" + draft.H;
        if (draft.Hotkey.Length > 0)
        {
            List<Preset> all = app.Presets;
            for (int i = 0; i < all.Count; i++)
                if (i != draftIndex && string.Equals(all[i].Hotkey, draft.Hotkey, StringComparison.OrdinalIgnoreCase))
                { error = "That shortcut is already used by “" + all[i].Label + "”."; return; }
        }
        app.SavePresetAt(draftIndex, draft);
        page = "main"; scroll = 0; error = "";
    }

    // Shortcut capture: the next Ctrl/Alt combination pressed becomes the preset's hotkey.
    bool CaptureKey(Keys keyData)
    {
        Keys k = keyData & Keys.KeyCode;
        if (k == Keys.Escape) { capturing = false; Rebuild(false); return true; }
        if (k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin) return true;   // wait for the real key
        bool ctrl = (keyData & Keys.Control) != 0, alt = (keyData & Keys.Alt) != 0, shift = (keyData & Keys.Shift) != 0;
        if ((k == Keys.Back || k == Keys.Delete) && !ctrl && !alt && !shift) { draft.Hotkey = ""; capturing = false; error = ""; Rebuild(false); return true; }
        if (!ctrl && !alt) { error = "Include Ctrl or Alt so it doesn't clash with typing."; capturing = false; Rebuild(false); return true; }
        string name = (k >= Keys.D0 && k <= Keys.D9) ? ((int)k - (int)Keys.D0).ToString() : k.ToString();
        string spec = (ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (shift ? "Shift+" : "") + name;
        uint m, v;
        if (!HotkeyWindow.Parse(spec, out m, out v)) { error = "That key can't be used as a shortcut."; capturing = false; Rebuild(false); return true; }
        draft.Hotkey = spec; capturing = false; error = "";
        Rebuild(false);
        return true;
    }

    void BuildAboutPage()
    {
        items.Clear();
        sticky = new Item(Kind.Back); sticky.Text = "About";
        sticky.Click = delegate { Go("main"); };

        Item hd = new Item(Kind.Header);
        hd.Text = "SwitchResW";
        hd.Sub = "Version " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        items.Add(hd);

        Item d = new Item(Kind.Text);
        d.Text = "Switch resolution, refresh rate and DPI scale from the tray, on any of your displays.";
        items.Add(d);
        Item by = new Item(Kind.Text); by.Sub = "-";
        by.Text = "By Duc Dao. Free and open source (MIT license).";
        items.Add(by);

        items.Add(new Item(Kind.Sep));
        Item gh = new Item(Kind.Link); gh.Text = "github.com/duckytheworrier/SwitchResW"; gh.HideFirst = true;
        gh.Click = delegate { try { Process.Start(RepoUrl); } catch { } };
        items.Add(gh);
        Item ini = new Item(Kind.Link); ini.Text = "Open the presets file (advanced options)"; ini.HideFirst = true;
        ini.Click = app.EditPresets;
        items.Add(ini);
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
        sticky = new Item(Kind.Back); sticky.Text = pickForDraft ? "Preset resolution" : "Resolution";
        sticky.Click = delegate
        {
            if (pickForDraft) { pickForDraft = false; Go("edit"); } else Go("main");
        };
        foreach (int[] r in Display.Resolutions(app.TargetDev))
        {
            int rw = r[0], rh = r[1];
            Item it = new Item(Kind.Option);
            it.Text = Mult(rw, rh); it.Hint = Aspect(rw, rh);
            if (pickForDraft)
            {
                it.On = draft != null && rw == draft.W && rh == draft.H;
                it.Click = delegate { draft.W = rw; draft.H = rh; pickForDraft = false; Go("edit"); };
            }
            else
            {
                it.On = rw == s.W && rh == s.H;
                it.HideFirst = true;
                it.Click = delegate { app.PickResolution(rw, rh); };
            }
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
        if (sticky != null) { sticky.R = new Rectangle(0, 0, w, stickyH); AddHit(sticky, null, false); }

        using (Graphics g = CreateGraphics())
        {
            foreach (Item it in items)
            {
                int h;
                switch (it.Kind)
                {
                    case Kind.Header: h = S(70); break;
                    case Kind.Label: h = S(26); break;
                    case Kind.Nav: h = S(40); break;
                    case Kind.Toggle: h = S(40); break;
                    case Kind.Link: h = S(38); break;
                    case Kind.Field: h = S(48); break;
                    case Kind.Option: h = S(34); break;
                    case Kind.Sep: h = S(11); break;
                    case Kind.Buttons: h = S(44); break;
                    case Kind.Text: h = Ui.WrapHeight(g, it.Text, fText, w - 2 * pad - 2 * S(10)) + S(12); break;
                    case Kind.Tiles: h = LayTiles(it, w - 2 * pad, pad, y); break;
                    default: h = LayChips(g, it, w - 2 * pad, pad, y); break;   // Chips
                }
                it.R = new Rectangle(pad, y, w - 2 * pad, h);
                if (it.Kind == Kind.Buttons) LayButtons(it);
                if (it.Kind == Kind.Nav || it.Kind == Kind.Toggle || it.Kind == Kind.Option || it.Kind == Kind.Link) AddHit(it, null, false);
                foreach (Chip c in it.Chips)
                {
                    AddHit(it, c, false);
                    if (c.Alt != null) AddHit(it, c, true);
                }
                y += h;
            }
        }
        contentH = y + pad;
        Rectangle wa = Dpix.WorkArea(anchor);
        int maxClient = wa.Height - S(16);
        viewH = Math.Min(contentH, maxClient - stickyH);
        ClampScroll();
    }

    void AddHit(Item i, Chip c, bool alt) { Hit h = new Hit(); h.I = i; h.C = c; h.Alt = alt; hits.Add(h); }

    // Three equal tiles in one row; taller when any preset shows a shortcut line.
    int LayTiles(Item it, int width, int x0, int y0)
    {
        int gap = S(6), tw = (width - 2 * gap) / Slots;
        bool anyKey = false;
        foreach (Chip c in it.Chips) if (c.L3.Length > 0) anyKey = true;
        int th2 = anyKey ? S(90) : S(72);
        for (int i = 0; i < it.Chips.Count; i++)
        {
            Chip c = it.Chips[i];
            c.R = new Rectangle(x0 + i * (tw + gap), y0 + S(2), tw, th2 - S(4));
            c.AltR = new Rectangle(c.R.Right - S(24), c.R.Y + S(5), S(18), S(18));
        }
        return th2 + S(4);
    }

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

    // Keeps the two real text boxes glued to their field rows, hidden when scrolled out of view.
    void PlaceBoxes()
    {
        bool edit = page == "edit";
        nameBox.Visible = false; appBox.Visible = false;
        if (!edit) return;
        foreach (Item it in items)
        {
            if (it.Kind != Kind.Field || it.Box == null) continue;
            Rectangle r = it.R; r.Offset(0, stickyH - scroll); r.Height -= S(8);
            if (r.Top < stickyH || r.Bottom > stickyH + viewH) continue;
            TextBox b = it.Box;
            b.SetBounds(r.X + S(10), r.Y + (r.Height - b.Height) / 2, r.Width - S(20), b.Height);
            b.Visible = true;
        }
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
        ActiveControl = null;   // clicking anywhere else leaves the text boxes
        pressed = HitAt(e.Location);
        // right-click on a preset tile opens its editor, like the pencil
        if (e.Button == MouseButtons.Right && pressed >= 0 && hits[pressed].C != null && hits[pressed].C.Alt != null)
        {
            Hit h = hits[pressed]; pressed = -1;
            Fire(h, true);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        int i = HitAt(e.Location);
        if (i >= 0 && i == pressed) Fire(hits[i], false);
        pressed = -1;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        scroll -= e.Delta / 120 * S(48);
        ClampScroll();
        PlaceBoxes();
        hot = HitAt(PointToClient(Cursor.Position));
        Invalidate();
    }

    void Fire(Hit h, bool forceAlt)
    {
        Action a = h.C != null ? (h.Alt || forceAlt ? h.C.Alt : h.C.Click) : h.I.Click;
        if (a == null) return;
        if (h.I.HideFirst) HidePopup();
        try { a(); }
        catch (Exception ex) { app.Notify(ex.Message); }
        if (Visible) { hot = -1; Rebuild(false); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (capturing) return CaptureKey(key);
        if (ActiveControl is TextBox)
        {
            if (key == Keys.Escape || key == Keys.Enter) { ActiveControl = null; return true; }
            return base.ProcessCmdKey(ref msg, key);
        }
        if (key == Keys.Escape)
        {
            if (sticky != null && sticky.Click != null) { sticky.Click(); if (Visible) Rebuild(false); }
            else HidePopup();
            return true;
        }
        if ((key == Keys.Enter || key == Keys.Space) && hot >= 0 && hot < hits.Count) { Fire(hits[hot], false); return true; }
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
        PlaceBoxes();
    }

    // ---------------------------------------------------------------- painting
    static GraphicsPath Round(Rectangle r, int rad) { return Ui.Round(r, rad); }
    void Fill(Graphics g, Rectangle r, Color c, int rad) { Ui.Fill(g, r, c, rad); }
    void Txt(Graphics g, string t, Font f, Color c, Rectangle r, TextFormatFlags extra) { Ui.Txt(g, t, f, c, r, extra); }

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

    bool IsHot(Item it, Chip c, bool alt)
    {
        if (hot < 0 || hot >= hits.Count) return false;
        return hits[hot].I == it && hits[hot].C == c && hits[hot].Alt == alt;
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
                if (it.Plain) Txt(g, it.Text, fSmall, it.Warn ? th.Warn : th.Sub, new Rectangle(r.X + pad, r.Y, r.Width - pad, r.Height), TextFormatFlags.Left);
                else
                {
                    Txt(g, it.Text, fCap, th.Sub, new Rectangle(r.X + pad, r.Y + S(6), r.Width - pad, r.Height - S(6)), TextFormatFlags.Left);
                    if (it.Hint.Length > 0)
                        Txt(g, it.Hint, fSmall, th.Sub, new Rectangle(r.X + r.Width / 3, r.Y + S(6), r.Width * 2 / 3 - pad, r.Height - S(6)), TextFormatFlags.Right);
                }
                break;

            case Kind.Text:
                Ui.Wrap(g, it.Text, fText, it.Sub == "-" ? th.Sub : th.Text, new Rectangle(r.X + pad, r.Y + S(4), r.Width - 2 * pad, r.Height - S(4)));
                break;

            case Kind.Link:
                if (IsHot(it, null, false)) Fill(g, r, th.Hover, S(6));
                Txt(g, it.Text, fText, th.Accent, new Rectangle(r.X + pad, r.Y, r.Width - 2 * pad, r.Height), TextFormatFlags.Left);
                break;

            case Kind.Tiles:
                foreach (Chip c in it.Chips) DrawTile(g, it, c, oy);
                break;

            case Kind.Nav:
                if (IsHot(it, null, false)) Fill(g, r, th.Hover, S(6));
                Txt(g, it.Text, fText, th.Text, new Rectangle(r.X + pad, r.Y, S(120), r.Height), TextFormatFlags.Left);
                Txt(g, it.Sub, fText, it.Sub == "None" ? th.Sub : th.Text, new Rectangle(r.X + S(120), r.Y, r.Width - S(120) - S(30), r.Height), TextFormatFlags.Right);
                DrawChevron(g, r.Right - S(18), r.Y + r.Height / 2, false, th.Sub);
                break;

            case Kind.Field:
            {
                bool focused = it.Box != null && it.Box.Focused;
                r.Height -= S(8);   // gap below the field
                Fill(g, r, th.Chip, S(6));
                using (GraphicsPath fp = Round(r, S(6))) using (Pen fpen = new Pen(focused ? th.Accent : th.Border, focused ? Math.Max(1.5f, S(1.5f)) : 1f)) g.DrawPath(fpen, fp);
                break;
            }

            case Kind.Toggle:
            {
                if (IsHot(it, null, false)) Fill(g, r, th.Hover, S(6));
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
                if (IsHot(it, null, false)) Fill(g, r, th.Hover, S(6));
                Txt(g, it.Text, it.On ? fBold : fText, it.On ? th.Accent : th.Text, new Rectangle(r.X + pad + S(4), r.Y, S(170), r.Height), TextFormatFlags.Left);
                Txt(g, it.Hint, fSmall, th.Sub, new Rectangle(r.X + S(190), r.Y, r.Width - S(190) - S(36), r.Height), TextFormatFlags.Right);
                if (it.On) DrawCheck(g, new Rectangle(r.Right - S(30), r.Y, S(22), r.Height), th.Accent);
                break;

            case Kind.Back:
                if (IsHot(it, null, false)) Fill(g, new Rectangle(r.X + S(8), r.Y + S(6), r.Width - S(16), r.Height - S(12)), th.Hover, S(6));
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
                foreach (Chip c in it.Chips) DrawChip(g, c, oy, IsHot(it, c, false));
                break;

            case Kind.Buttons:
                foreach (Chip c in it.Chips) DrawChip(g, c, oy, IsHot(it, c, false));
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

    void DrawTile(Graphics g, Item it, Chip c, int oy)
    {
        Rectangle r = c.R; r.Offset(0, oy);
        bool hv = IsHot(it, c, false), hvAlt = IsHot(it, c, true);
        int pad = S(9);
        if (c.Empty)
        {
            if (hv) Fill(g, r, th.Hover, S(8));
            using (GraphicsPath dp = Round(r, S(8))) using (Pen dpen = new Pen(hv ? th.Accent : th.Border, Math.Max(1f, S(1.2f))))
            { dpen.DashStyle = DashStyle.Dash; g.DrawPath(dpen, dp); }
            Color pc = hv ? th.Accent : th.Sub;
            int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2 - S(8), a = S(7);
            using (Pen pp = new Pen(pc, Math.Max(1.5f, S(1.8f)))) { g.DrawLine(pp, cx - a, cy, cx + a, cy); g.DrawLine(pp, cx, cy - a, cx, cy + a); }
            Txt(g, "Add preset", fSmall, pc, new Rectangle(r.X, cy + S(14), r.Width, S(18)), TextFormatFlags.HorizontalCenter);
            return;
        }
        Fill(g, r, hv || hvAlt ? th.ChipHover : th.Chip, S(8));
        if (c.On)
            using (GraphicsPath ap = Round(r, S(8))) using (Pen apen = new Pen(th.Accent, Math.Max(1.5f, S(1.8f)))) g.DrawPath(apen, ap);
        int tw = r.Width - 2 * pad - S(20);
        Txt(g, c.Text, fBold, c.On ? th.Accent : th.Text, new Rectangle(r.X + pad, r.Y + S(8), tw, S(18)), TextFormatFlags.Left);
        Txt(g, c.L1, fSmall, th.Text, new Rectangle(r.X + pad, r.Y + S(29), r.Width - 2 * pad, S(16)), TextFormatFlags.Left);
        Txt(g, c.L2, fSmall, th.Sub, new Rectangle(r.X + pad, r.Y + S(45), r.Width - 2 * pad, S(16)), TextFormatFlags.Left);
        if (c.L3.Length > 0)
            Txt(g, c.L3, fSmall, th.Sub, new Rectangle(r.X + pad, r.Y + S(62), r.Width - 2 * pad, S(16)), TextFormatFlags.Left);
        DrawPencil(g, new Rectangle(c.AltR.X, c.AltR.Y + oy, c.AltR.Width, c.AltR.Height), hvAlt ? th.Accent : th.Sub, hvAlt);
    }

    // A small outlined pencil, drawn on a 12-unit grid and scaled to the hit box.
    void DrawPencil(Graphics g, Rectangle r, Color c, bool hv)
    {
        if (hv) Fill(g, r, th.Hover, S(5));
        float k = S(0.75f);                                   // 12 units -> about 9 logical px
        float ox = r.X + r.Width / 2f - 6f * k, oy = r.Y + r.Height / 2f - 6f * k;
        Func<float, float, PointF> P = delegate(float x, float y) { return new PointF(ox + x * k, oy + y * k); };
        using (Pen p = new Pen(c, Math.Max(1.2f, S(1.2f))))
        {
            p.LineJoin = LineJoin.Round; p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
            // body, running from the top-right eraser end down to the tip at the bottom-left
            g.DrawPolygon(p, new PointF[] { P(8.2f, 0.6f), P(11.4f, 3.8f), P(4.6f, 10.6f), P(1.4f, 7.4f) });
            g.DrawLine(p, P(6.4f, 2.4f), P(9.6f, 5.6f));      // band between eraser and body
            g.DrawPolygon(p, new PointF[] { P(1.4f, 7.4f), P(4.6f, 10.6f), P(0.6f, 11.4f) });   // sharpened tip
        }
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
