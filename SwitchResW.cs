// SwitchResW - tiny tray app: switch resolution, refresh rate and DPI scale of your displays.
// Builds with the csc.exe that ships with Windows (C# 5, .NET Framework 4.x). No install, no dependencies.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("SwitchResW")]
[assembly: AssemblyProduct("SwitchResW")]
[assembly: AssemblyCompany("SwitchResW (open source, MIT)")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Duc Dao. MIT License.")]
[assembly: AssemblyDescription("Switch display resolution, refresh rate and DPI scale from the tray")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

static class Program
{
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

    [STAThread]
    static int Main(string[] args)
    {
        // DPI awareness comes from the embedded manifest (SwitchResW.manifest).
        bool show = args.Length > 0 && args[0].ToLowerInvariant() == "--show";   // start the tray app and open the flyout
        if (args.Length > 0 && !show) { AttachConsole(-1); return Cli.Run(args); }

        bool created;
        using (Mutex m = new Mutex(true, "SwitchResW.SingleInstance", out created))
        {
            if (!created) return 0;
            Application.EnableVisualStyles();
            Application.Run(new TrayApp(show));
        }
        return 0;
    }
}

// ---------------------------------------------------------------- config
class Preset
{
    public string Label = "";
    public int W, H;
    public int Scale;   // percent, 0 = leave unchanged, -1 = whatever Windows recommends
    public int Hz;      // 0 = keep current
    public string Hotkey = "";   // e.g. "Ctrl+Alt+1"
    public int Display;          // monitor number (\\.\DISPLAYn), 0 = the monitor selected in the menu
    public int Orientation = -1; // 0..3 (see Display.Orientation), -1 = leave unchanged
    public string OnApp = "";    // apply while this process runs (e.g. "game.exe"), restore afterwards
    public string OnPower = "";  // "ac" or "battery": apply when the power source changes to it

    public bool Matches(State s)
    {
        if (W != s.W || H != s.H) return false;
        if (Hz != 0 && Hz != s.Hz) return false;
        if (Orientation >= 0 && Orientation != s.Orient) return false;
        if (Scale == 0) return true;
        return s.HaveScale && (Scale < 0 ? s.Cur == s.Rec : Scale == s.Cur);
    }

    public string Text()
    {
        return (Label.Length > 0 ? Label : W + "x" + H) + "   \u00B7   " + Detail();
    }

    // "3200 x 2000 \u00B7 150% \u00B7 165 Hz \u00B7 hotkey ..." without the label.
    public string Detail()
    {
        StringBuilder sb = new StringBuilder();
        sb.Append(W).Append(" \u00D7 ").Append(H);
        if (Scale > 0) sb.Append("  \u00B7  ").Append(Scale).Append("%");
        else if (Scale < 0) sb.Append("  \u00B7  recommended scale");
        if (Hz > 0) sb.Append("  \u00B7  ").Append(Hz).Append(" Hz");
        if (Orientation > 0 && Orientation < 4) sb.Append("  \u00B7  ").Append(Orientation == 1 ? "portrait" : Orientation == 2 ? "flipped" : "portrait flipped");
        if (Display > 0) sb.Append("  \u00B7  display ").Append(Display);
        if (OnApp.Length > 0) sb.Append("  \u00B7  with ").Append(OnApp);
        if (OnPower.Length > 0) sb.Append("  \u00B7  on ").Append(OnPower == "ac" ? "AC power" : "battery");
        if (Hotkey.Length > 0) sb.Append("  \u00B7  ").Append(Hotkey);
        return sb.ToString();
    }
}

static class Config
{
    public static string Path
    {
        get { return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SwitchResW.ini"); }
    }

    const string Default =
"; SwitchResW presets. One block per preset. [name] is optional (it becomes the menu label).\r\n" +
"; scale = DPI scale in % (100,125,150,175,200,...) or 'recommended'. frequency = refresh rate. Both optional.\r\n" +
"; Use only modes your panel lists (Settings > Display > Advanced display).\r\n" +
"; Other optional keys: hotkey=Ctrl+Alt+1, display=2 (monitor number), orientation=portrait,\r\n" +
";   on_app=game.exe (apply while it runs, restore after), on_power=battery (or ac).\r\n\r\n" +
"[3.2K]\r\nwidth=3200\r\nheight=2000\r\nscale=150%\r\nfrequency=165hz\r\n\r\n" +
"[2K]\r\nwidth=2560\r\nheight=1600\r\nscale=125%\r\nfrequency=165hz\r\n\r\n" +
"[1200p]\r\nwidth=1920\r\nheight=1200\r\nscale=100%\r\nfrequency=165hz\r\n";

    static int Num(string v)
    {
        StringBuilder d = new StringBuilder();
        foreach (char c in v) if (char.IsDigit(c)) d.Append(c);
        int n; return int.TryParse(d.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : 0;
    }

    // landscape | portrait | landscape-flipped | portrait-flipped, or 0 / 90 / 180 / 270 degrees.
    static int ParseOrientation(string v)
    {
        v = v.ToLowerInvariant().Replace(" ", "").Replace("_", "-");
        if (v == "landscape" || v == "0") return 0;
        if (v == "portrait" || v == "90") return 1;
        if (v == "landscape-flipped" || v == "180") return 2;
        if (v == "portrait-flipped" || v == "270") return 3;
        return -1;
    }

    static readonly string[] OrientNames = { "landscape", "portrait", "landscape-flipped", "portrait-flipped" };

    // Appends a preset block to the ini (existing text and comments stay untouched).
    public static void AddPreset(string name, int w, int h, int scale, int hz, int display, int orient)
    {
        name = name.Replace("[", "").Replace("]", "").Replace("\r", " ").Replace("\n", " ").Trim();
        if (name.Length == 0) name = w + "x" + h;
        StringBuilder sb = new StringBuilder();
        string text = File.Exists(Path) ? File.ReadAllText(Path) : "";
        if (text.Length > 0 && !text.EndsWith("\n")) sb.Append("\r\n");
        if (text.Length > 0) sb.Append("\r\n");
        sb.Append("[").Append(name).Append("]\r\n");
        sb.Append("width=").Append(w).Append("\r\n").Append("height=").Append(h).Append("\r\n");
        if (scale > 0) sb.Append("scale=").Append(scale).Append("%\r\n");
        if (hz > 0) sb.Append("frequency=").Append(hz).Append("hz\r\n");
        if (display > 0) sb.Append("display=").Append(display).Append("\r\n");
        if (orient > 0 && orient < 4) sb.Append("orientation=").Append(OrientNames[orient]).Append("\r\n");
        File.AppendAllText(Path, sb.ToString(), new UTF8Encoding(false));
    }

    public static List<Preset> Load()
    {
        try { if (!File.Exists(Path)) File.WriteAllText(Path, Default, new UTF8Encoding(false)); } catch { }
        List<Preset> list = new List<Preset>();
        Preset cur = null;
        string[] lines;
        try { lines = File.ReadAllLines(Path); } catch { return list; }
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
            if (line[0] == '[' && line.EndsWith("]"))
            {
                cur = new Preset(); cur.Label = line.Substring(1, line.Length - 2).Trim(); list.Add(cur);
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq < 0) continue;
            string key = line.Substring(0, eq).Trim().ToLowerInvariant();
            string val = line.Substring(eq + 1).Trim();
            if (key == "width" && (cur == null || cur.W != 0)) { cur = new Preset(); list.Add(cur); }
            if (cur == null) continue;
            if (key == "label") cur.Label = val;
            else if (key == "width") cur.W = Num(val);
            else if (key == "height") cur.H = Num(val);
            else if (key == "scale") cur.Scale = val.ToLowerInvariant().StartsWith("rec") ? -1 : Num(val);
            else if (key == "frequency" || key == "hz") cur.Hz = Num(val);
            else if (key == "hotkey") cur.Hotkey = val;
            else if (key == "display" || key == "monitor") cur.Display = Num(val);
            else if (key == "orientation" || key == "rotation") cur.Orientation = ParseOrientation(val);
            else if (key == "on_app" || key == "app") cur.OnApp = val;
            else if (key == "on_power" || key == "power") { string pv = val.ToLowerInvariant(); cur.OnPower = pv.StartsWith("bat") ? "battery" : (pv == "ac" || pv.StartsWith("plug") || pv.StartsWith("mains")) ? "ac" : ""; }
        }
        list.RemoveAll(delegate(Preset p) { return p.W <= 0 || p.H <= 0; });
        return list;
    }
}

// ---------------------------------------------------------------- global hotkeys
// Message-only window that owns the RegisterHotKey registrations.
class HotkeyWindow : NativeWindow, IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    const int WM_HOTKEY = 0x312;
    const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;

    List<int> ids = new List<int>();
    public event Action<int> Pressed;

    public HotkeyWindow() { CreateHandle(new CreateParams()); }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && Pressed != null) Pressed(m.WParam.ToInt32());
        base.WndProc(ref m);
    }

    // "Ctrl+Alt+1", "Win+Shift+F5", ... Returns false if the text is not a usable combination.
    public static bool Parse(string spec, out uint mods, out uint vk)
    {
        mods = 0; vk = 0;
        bool haveKey = false;
        foreach (string part in spec.Split('+'))
        {
            string p = part.Trim().ToLowerInvariant();
            if (p.Length == 0) continue;
            if (p == "ctrl" || p == "control") mods |= MOD_CONTROL;
            else if (p == "alt") mods |= MOD_ALT;
            else if (p == "shift") mods |= MOD_SHIFT;
            else if (p == "win" || p == "windows") mods |= MOD_WIN;
            else
            {
                if (haveKey) return false;
                Keys k;
                string name = (p.Length == 1 && char.IsDigit(p[0])) ? "D" + p : p;
                if (!Enum.TryParse<Keys>(name, true, out k) || k == Keys.None) return false;
                vk = (uint)k; haveKey = true;
            }
        }
        return haveKey && mods != 0;   // a bare key would hijack normal typing
    }

    public bool Register(int id, string spec)
    {
        uint mods, vk;
        if (!Parse(spec, out mods, out vk)) return false;
        if (!RegisterHotKey(Handle, id, mods | MOD_NOREPEAT, vk)) return false;
        ids.Add(id);
        return true;
    }

    public void Clear()
    {
        foreach (int id in ids) UnregisterHotKey(Handle, id);
        ids.Clear();
    }

    public void Dispose() { Clear(); DestroyHandle(); }
}

// ---------------------------------------------------------------- resolution + refresh rate
static class Display
{
    const uint DM_POSITION = 0x20, DM_BITSPERPEL = 0x40000, DM_PELSWIDTH = 0x80000,
               DM_PELSHEIGHT = 0x100000, DM_DISPLAYFREQUENCY = 0x400000, DM_DISPLAYORIENTATION = 0x80;
    const uint CDS_UPDATEREGISTRY = 1, CDS_TEST = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public uint dmFields;
        public int dmPositionX, dmPositionY;
        public uint dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency,
                    dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2,
                    dmPanningWidth, dmPanningHeight;
    }

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplaySettings(string dev, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode)]
    static extern int ChangeDisplaySettingsEx(string dev, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr lp);

    static DEVMODE NewDm()
    {
        DEVMODE d = new DEVMODE();
        d.dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODE));
        return d;
    }

    public static bool Current(string dev, out int w, out int h, out int hz)
    {
        DEVMODE d = NewDm();
        bool ok = EnumDisplaySettings(dev, -1, ref d);
        w = (int)d.dmPelsWidth; h = (int)d.dmPelsHeight; hz = (int)d.dmDisplayFrequency;
        return ok;
    }

    // Refresh rates the driver offers at the given resolution (ascending).
    public static List<int> Rates(string dev, int w, int h)
    {
        DEVMODE cur = NewDm(); EnumDisplaySettings(dev, -1, ref cur);
        List<int> l = new List<int>();
        DEVMODE m = NewDm();
        for (int i = 0; EnumDisplaySettings(dev, i, ref m); i++)
        {
            if (m.dmPelsWidth != (uint)w || m.dmPelsHeight != (uint)h || m.dmBitsPerPel != 32 ||
                m.dmDisplayOrientation != cur.dmDisplayOrientation) continue;
            if (!l.Contains((int)m.dmDisplayFrequency)) l.Add((int)m.dmDisplayFrequency);
        }
        l.Sort();
        return l;
    }

    // Every resolution the driver offers (32-bit, current orientation), largest first.
    public static List<int[]> Resolutions(string dev)
    {
        DEVMODE cur = NewDm(); EnumDisplaySettings(dev, -1, ref cur);
        List<int[]> l = new List<int[]>();
        DEVMODE m = NewDm();
        for (int i = 0; EnumDisplaySettings(dev, i, ref m); i++)
        {
            if (m.dmBitsPerPel != 32 || m.dmDisplayOrientation != cur.dmDisplayOrientation) continue;
            bool seen = false;
            foreach (int[] r in l) if (r[0] == (int)m.dmPelsWidth && r[1] == (int)m.dmPelsHeight) { seen = true; break; }
            if (!seen) l.Add(new int[] { (int)m.dmPelsWidth, (int)m.dmPelsHeight });
        }
        l.Sort(delegate(int[] a, int[] b) { return a[0] != b[0] ? b[0].CompareTo(a[0]) : b[1].CompareTo(a[1]); });
        return l;
    }

    public static List<string> ListModes(string dev)
    {
        DEVMODE cur = NewDm(); EnumDisplaySettings(dev, -1, ref cur);
        SortedDictionary<string, List<int>> map = new SortedDictionary<string, List<int>>();
        DEVMODE m = NewDm();
        for (int i = 0; EnumDisplaySettings(dev, i, ref m); i++)
        {
            if (m.dmBitsPerPel != 32 || m.dmDisplayOrientation != cur.dmDisplayOrientation) continue;
            string k = m.dmPelsWidth.ToString("D5") + "x" + m.dmPelsHeight.ToString("D5");
            if (!map.ContainsKey(k)) map[k] = new List<int>();
            if (!map[k].Contains((int)m.dmDisplayFrequency)) map[k].Add((int)m.dmDisplayFrequency);
        }
        List<string> res = new List<string>();
        foreach (KeyValuePair<string, List<int>> kv in map)
        {
            kv.Value.Sort();
            List<string> f = new List<string>();
            foreach (int x in kv.Value) f.Add(x.ToString());
            res.Add(int.Parse(kv.Key.Substring(0, 5)) + "x" + int.Parse(kv.Key.Substring(6)) + " : " + string.Join(",", f.ToArray()) + " Hz");
        }
        return res;
    }

    // Orientation of a display: 0 = landscape, 1 = portrait, 2 = landscape flipped, 3 = portrait flipped.
    public static int Orientation(string dev)
    {
        DEVMODE d = NewDm();
        return EnumDisplaySettings(dev, -1, ref d) ? (int)d.dmDisplayOrientation : 0;
    }

    public static string OrientationName(int o)
    {
        return o == 1 ? "Portrait" : o == 2 ? "Landscape (flipped)" : o == 3 ? "Portrait (flipped)" : "Landscape";
    }

    // w x h is the resulting screen size (what Windows shows). orient: -1 keep, else 0..3.
    // Returns null on success, otherwise an error message.
    public static string SetMode(string dev, int w, int h, int hz, int orient)
    {
        DEVMODE cur = NewDm();
        EnumDisplaySettings(dev, -1, ref cur);
        int want = hz > 0 ? hz : (int)cur.dmDisplayFrequency;
        if (orient < 0 || orient > 3) orient = (int)cur.dmDisplayOrientation;
        // Rotating by 90 degrees swaps width and height; the driver lists modes in the current orientation.
        bool swap = ((uint)orient & 1) != (cur.dmDisplayOrientation & 1);
        int lw = swap ? h : w, lh = swap ? w : h;

        DEVMODE best = NewDm(); bool found = false; bool exact = false;
        DEVMODE m = NewDm();
        for (int i = 0; EnumDisplaySettings(dev, i, ref m); i++)
        {
            if (m.dmPelsWidth != (uint)lw || m.dmPelsHeight != (uint)lh || m.dmBitsPerPel != 32 ||
                m.dmDisplayOrientation != cur.dmDisplayOrientation) continue;
            if (m.dmDisplayFrequency == (uint)want) { best = m; found = true; exact = true; break; }
            if (!found || m.dmDisplayFrequency > best.dmDisplayFrequency) { best = m; found = true; }
        }
        if (!found) return w + "x" + h + " is not offered by the display driver.";

        if (swap) { uint t = best.dmPelsWidth; best.dmPelsWidth = best.dmPelsHeight; best.dmPelsHeight = t; }
        if (!exact || swap || (uint)orient != cur.dmDisplayOrientation || best.dmPelsWidth != cur.dmPelsWidth ||
            best.dmPelsHeight != cur.dmPelsHeight || best.dmDisplayFrequency != cur.dmDisplayFrequency)
        {
            best.dmDisplayOrientation = (uint)orient;
            best.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY | DM_BITSPERPEL | DM_POSITION | DM_DISPLAYORIENTATION;
            best.dmPositionX = cur.dmPositionX; best.dmPositionY = cur.dmPositionY;
            int r = ChangeDisplaySettingsEx(dev, ref best, IntPtr.Zero, CDS_TEST, IntPtr.Zero);
            if (r == 0) r = ChangeDisplaySettingsEx(dev, ref best, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
            if (r != 0) return "Windows refused the mode (code " + r + ").";
        }
        return null;
    }

    // ---- monitors
    public class Monitor
    {
        public string Dev;       // \\.\DISPLAY1
        public int Number;       // 1 from \\.\DISPLAY1
        public bool Primary;
        public string Name;      // friendly name from the driver
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }
    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevices(string dev, uint i, ref DISPLAY_DEVICE dd, uint flags);

    // Active monitors, primary first.
    public static List<Monitor> Monitors()
    {
        List<Monitor> l = new List<Monitor>();
        DISPLAY_DEVICE a = new DISPLAY_DEVICE(); a.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
        for (uint i = 0; EnumDisplayDevices(null, i, ref a, 0); i++)
        {
            if ((a.StateFlags & 1) == 0) continue;   // not attached to the desktop
            Monitor m = new Monitor();
            m.Dev = a.DeviceName; m.Primary = (a.StateFlags & 4) != 0;
            string digits = "";
            foreach (char c in a.DeviceName) if (char.IsDigit(c)) digits += c;
            int.TryParse(digits, out m.Number);
            DISPLAY_DEVICE d = new DISPLAY_DEVICE(); d.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
            m.Name = EnumDisplayDevices(a.DeviceName, 0, ref d, 0) ? d.DeviceString : a.DeviceString;
            l.Add(m);
        }
        l.Sort(delegate(Monitor x, Monitor y) { return x.Primary != y.Primary ? (x.Primary ? -1 : 1) : x.Number.CompareTo(y.Number); });
        return l;
    }
}

// ---------------------------------------------------------------- DPI scale (undocumented DisplayConfig calls)
static class Dpi
{
    static readonly int[] Vals = { 100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500 };

    [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] struct HDR { public int type; public uint size; public LUID adapter; public uint id; }
    [StructLayout(LayoutKind.Sequential)] struct GETDPI { public HDR h; public int minRel, curRel, maxRel; }
    [StructLayout(LayoutKind.Sequential)] struct SETDPI { public HDR h; public int rel; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SRCNAME { public HDR h; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name; }

    [StructLayout(LayoutKind.Sequential)]
    struct PATH
    {
        public LUID srcAdapter; public uint srcId, srcModeIdx, srcStatus;
        public LUID tgtAdapter; public uint tgtId, tgtModeIdx;
        public int tech, rotation, scaling; public uint rateN, rateD;
        public int scanLine, tgtAvailable; public uint tgtStatus;
        public uint flags;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MODE
    {
        public uint infoType, id; public LUID adapter;
        public uint u0, u1, u2, u3, u4, u5, u6, u7, u8, u9, u10, u11;
    }

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint np, out uint nm);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint np, [Out] PATH[] p, ref uint nm, [Out] MODE[] m, IntPtr topo);
    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] static extern int GetInfo(ref GETDPI p);
    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] static extern int GetName(ref SRCNAME p);
    [DllImport("user32.dll", EntryPoint = "DisplayConfigSetDeviceInfo")] static extern int SetInfo(ref SETDPI p);

    // Why the last Get/Set failed (shown by --info).
    public static string Diag = "";

    static bool FindSource(string dev, out LUID adapter, out uint id)
    {
        adapter = new LUID(); id = 0;
        string primary = dev ?? Screen.PrimaryScreen.DeviceName;
        uint np, nm;
        int rc = GetDisplayConfigBufferSizes(2, out np, out nm);   // 2 = QDC_ONLY_ACTIVE_PATHS
        if (rc != 0) { Diag = "GetDisplayConfigBufferSizes rc=" + rc; return false; }
        PATH[] paths = new PATH[np]; MODE[] modes = new MODE[nm];
        rc = QueryDisplayConfig(2, ref np, paths, ref nm, modes, IntPtr.Zero);
        if (rc != 0) { Diag = "QueryDisplayConfig rc=" + rc; return false; }
        for (int i = 0; i < np; i++)
        {
            SRCNAME n = new SRCNAME();
            n.h.type = 1; n.h.size = (uint)Marshal.SizeOf(typeof(SRCNAME));
            n.h.adapter = paths[i].srcAdapter; n.h.id = paths[i].srcId;
            if (GetName(ref n) != 0) continue;
            if (string.Equals(n.name, primary, StringComparison.OrdinalIgnoreCase))
            { adapter = paths[i].srcAdapter; id = paths[i].srcId; return true; }
        }
        Diag = "display " + primary + " not found among " + np + " active paths";
        return false;
    }

    // Current %, recommended %, lowest and highest selectable %.
    public static bool Get(string dev, out int cur, out int rec, out int min, out int max)
    {
        cur = rec = min = max = 0;
        LUID a; uint id;
        if (!FindSource(dev, out a, out id)) return false;
        GETDPI g = new GETDPI();
        g.h.type = -3; g.h.size = (uint)Marshal.SizeOf(typeof(GETDPI)); g.h.adapter = a; g.h.id = id;
        int rc2 = GetInfo(ref g);
        if (rc2 != 0) { Diag = "DisplayConfigGetDeviceInfo rc=" + rc2; return false; }
        int recIdx = Math.Abs(g.minRel);
        // Windows keeps the stored relative value when the mode (and so the recommended scale) changes,
        // so it can lie outside the allowed range; Windows then clamps it.
        int curIdx = recIdx + Math.Min(Math.Max(g.curRel, g.minRel), g.maxRel), maxIdx = recIdx + g.maxRel;
        if (curIdx < 0 || curIdx >= Vals.Length || recIdx >= Vals.Length || maxIdx < 0 || maxIdx >= Vals.Length)
        { Diag = "unexpected scale values min=" + g.minRel + " cur=" + g.curRel + " max=" + g.maxRel; return false; }
        cur = Vals[curIdx]; rec = Vals[recIdx]; min = Vals[0]; max = Vals[maxIdx];
        return true;
    }

    // Selectable scale steps between min and max (inclusive), as returned by Get.
    public static List<int> Steps(int min, int max)
    {
        List<int> l = new List<int>();
        foreach (int v in Vals) if (v >= min && v <= max) l.Add(v);
        return l;
    }

    // Returns null on success, otherwise an error message.
    public static string Set(string dev, int pct)
    {
        int idx = Array.IndexOf(Vals, pct);
        if (idx < 0) return pct + "% is not a Windows scale step.";
        LUID a; uint id;
        if (!FindSource(dev, out a, out id)) return "Could not find the display.";
        GETDPI g = new GETDPI();
        g.h.type = -3; g.h.size = (uint)Marshal.SizeOf(typeof(GETDPI)); g.h.adapter = a; g.h.id = id;
        if (GetInfo(ref g) != 0) return "Could not read the current scale.";
        int recIdx = Math.Abs(g.minRel);
        int rel = idx - recIdx;
        if (rel < g.minRel || rel > g.maxRel) return pct + "% is not available at this resolution.";
        if (rel == Math.Min(Math.Max(g.curRel, g.minRel), g.maxRel)) return null;
        SETDPI s = new SETDPI();
        s.h.type = -4; s.h.size = (uint)Marshal.SizeOf(typeof(SETDPI)); s.h.adapter = a; s.h.id = id;
        s.rel = rel;
        int r = SetInfo(ref s);
        return r == 0 ? null : "Windows refused the scale change (code " + r + ").";
    }
}

// ---------------------------------------------------------------- shared apply logic
static class Switcher
{
    // Applies resolution/Hz first (recommended scale depends on the mode), then scale.
    public static string Apply(string dev, Preset p)
    {
        string err = Display.SetMode(dev, p.W, p.H, p.Hz, p.Orientation);
        if (err != null) return err;
        if (p.Scale == 0) return null;
        return SetScale(dev, p.Scale);
    }

    // The display config may still be settling after a mode change, so the recommended scale Windows
    // reports can be stale for a moment. Set, then read back, and retry until it sticks.
    // pct < 0 means "whatever Windows recommends right now".
    public static string SetScale(string dev, int pct)
    {
        string err = null;
        for (int i = 0; i < 8; i++)
        {
            int cur, rec, mn, mx;
            int want = pct;
            if (pct < 0)
            {
                if (!Dpi.Get(dev, out cur, out rec, out mn, out mx)) { err = "Could not read the recommended scale."; Thread.Sleep(400); continue; }
                want = rec;
            }
            err = Dpi.Set(dev, want);
            if (err == null)
            {
                if (Dpi.Get(dev, out cur, out rec, out mn, out mx) && cur == want && (pct > 0 || rec == want)) return null;
                err = "Scale did not settle at " + want + "%.";
            }
            Thread.Sleep(400);
        }
        return err;
    }
}

// ---------------------------------------------------------------- tray UI
class State
{
    public int W, H, Hz, Orient;
    public bool HaveScale;
    public int Cur, Rec, Min, Max;
}

class TrayApp : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "SwitchResW";

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    NotifyIcon ni = new NotifyIcon();
    Control ui = new Control();
    PopupForm popup;
    MethodInvoker refresh;
    EventHandler onDisplayChanged;
    HotkeyWindow hotkeys = new HotkeyWindow();
    System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer();
    List<Preset> presets = new List<Preset>();
    DateTime iniStamp = DateTime.MinValue;
    string target;   // device name of the display being controlled; null = primary

    public TrayApp(bool showFlyout)
    {
        hotkeys.Pressed += delegate(int id)
        {
            if (id >= 1 && id <= presets.Count) ApplyPreset(presets[id - 1]);
        };
        watch.Interval = 2000;
        watch.Tick += delegate { ReloadIfChanged(); CheckRules(); CheckPower(); };
        watch.Start();
        IntPtr unused = ui.Handle;   // create a handle so we can marshal events onto the UI thread
        refresh = RefreshIcon;
        ni.Visible = true;
        ni.MouseUp += delegate(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right) return;
            ToggleFlyout();
        };
        onDisplayChanged = delegate { if (ui.IsHandleCreated) ui.BeginInvoke(refresh); };
        SystemEvents.DisplaySettingsChanged += onDisplayChanged;
        RefreshIcon();
        ReloadIfChanged();
        if (showFlyout) ui.BeginInvoke((MethodInvoker)delegate { ToggleFlyout(); });
    }

    void ToggleFlyout()
    {
        ReloadIfChanged();
        if (popup == null) popup = new PopupForm(this);
        popup.Toggle();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.DisplaySettingsChanged -= onDisplayChanged;   // static event: don't leak the app
            ni.Visible = false;
            watch.Dispose(); hotkeys.Dispose();
            if (ni.Icon != null) ni.Icon.Dispose();
            if (popup != null) popup.Dispose();
            ni.Dispose(); ui.Dispose();
        }
        base.Dispose(disposing);
    }

    void Warn(string msg) { ni.ShowBalloonTip(4000, "SwitchResW", msg, ToolTipIcon.Warning); }
    public void Notify(string msg) { Warn(msg); }
    public void Quit() { ExitThread(); }

    public List<Preset> Presets { get { return presets; } }
    public string TargetDev { get { return target; } }

    public void SelectMonitor(Display.Monitor m)
    {
        target = m.Primary ? null : m.Dev;
        RefreshIcon();
    }

    public void EditPresets()
    {
        try { Config.Load(); Process.Start("notepad.exe", "\"" + Config.Path + "\""); }   // Load() creates the file if missing
        catch (Exception ex) { Warn(ex.Message); }
    }

    // Re-reads the ini when it changes on disk and re-registers the preset hotkeys.
    void ReloadIfChanged()
    {
        DateTime stamp = DateTime.MinValue;
        try { if (File.Exists(Config.Path)) stamp = File.GetLastWriteTimeUtc(Config.Path); } catch { }
        if (stamp == iniStamp && presets.Count > 0) return;
        iniStamp = stamp;
        presets = Config.Load();
        hotkeys.Clear();
        List<string> bad = new List<string>();
        for (int i = 0; i < presets.Count; i++)
        {
            string hk = presets[i].Hotkey;
            if (hk.Length > 0 && !hotkeys.Register(i + 1, hk)) bad.Add(hk);
        }
        if (bad.Count > 0) Warn("Hotkey not available (invalid or already in use): " + string.Join(", ", bad.ToArray()));
    }

    // ---- operations shared by every UI
    public State Read() { return Read(target); }

    State Read(string dev)
    {
        State s = new State();
        Display.Current(dev, out s.W, out s.H, out s.Hz);
        s.Orient = Display.Orientation(dev);
        s.HaveScale = Dpi.Get(dev, out s.Cur, out s.Rec, out s.Min, out s.Max);
        return s;
    }

    // ---- auto-apply rules (on_app / on_power in the ini)
    const string AppKey = @"Software\SwitchResW";
    Preset appRule;          // the on_app preset currently in force
    string appRuleDev;       // display it was applied to
    Preset appRuleBefore;    // what to go back to when the app exits
    PowerLineStatus lastLine = SystemInformation.PowerStatus.PowerLineStatus;

    public bool HasRules
    {
        get { foreach (Preset p in presets) if (p.OnApp.Length > 0 || p.OnPower.Length > 0) return true; return false; }
    }

    public bool RulesEnabled
    {
        get
        {
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(AppKey)) return k == null || !(k.GetValue("AutoRules") is int) || (int)k.GetValue("AutoRules") != 0; }
            catch { return true; }
        }
        set
        {
            try { using (RegistryKey k = Registry.CurrentUser.CreateSubKey(AppKey)) k.SetValue("AutoRules", value ? 1 : 0, RegistryValueKind.DWord); }
            catch { }
        }
    }

    static bool IsRunning(string exe)
    {
        string name = exe.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
        if (name.Length == 0) return false;
        Process[] ps = null;
        try { ps = Process.GetProcessesByName(name); return ps.Length > 0; }
        catch { return false; }
        finally { if (ps != null) foreach (Process p in ps) p.Dispose(); }
    }

    // Polled every couple of seconds: apply a preset while its app runs, put things back when it exits.
    void CheckRules()
    {
        if (!RulesEnabled) return;
        if (appRule != null)
        {
            if (IsRunning(appRule.OnApp)) return;
            Preset back = appRuleBefore; string dev = appRuleDev; string name = appRule.OnApp;
            appRule = null; appRuleBefore = null;
            string err = Switcher.Apply(dev, back);
            RefreshIcon();
            if (err != null) Warn("Could not restore the display after " + name + " closed: " + err);
            return;
        }
        foreach (Preset p in presets)
        {
            if (p.OnApp.Length == 0 || !IsRunning(p.OnApp)) continue;
            bool missing;
            string dev = DevFor(p, out missing);
            if (missing) continue;
            State before = Read(dev);
            Preset back = new Preset();
            back.W = before.W; back.H = before.H; back.Hz = before.Hz; back.Orientation = before.Orient;
            back.Scale = before.HaveScale ? before.Cur : 0;
            if (p.Matches(before)) { appRule = p; appRuleDev = dev; appRuleBefore = back; return; }   // already there
            appRule = p; appRuleDev = dev; appRuleBefore = back;
            ApplyPreset(p);
            return;
        }
    }

    // Power source changed: apply the preset tagged for the new source (an on_app rule in force wins).
    void CheckPower()
    {
        PowerLineStatus now = SystemInformation.PowerStatus.PowerLineStatus;
        if (now == lastLine || now == PowerLineStatus.Unknown) return;
        lastLine = now;
        if (!RulesEnabled || appRule != null) return;
        string want = now == PowerLineStatus.Online ? "ac" : "battery";
        foreach (Preset p in presets)
            if (p.OnPower == want) { ApplyPreset(p); return; }
    }

    // Falls back to the primary display if the selected one was unplugged.
    void ValidateTarget()
    {
        if (target == null) return;
        foreach (Display.Monitor m in Display.Monitors()) if (m.Dev == target) return;
        target = null;
    }

    // A preset may name its own display; otherwise it applies to the selected one.
    string DevFor(Preset p, out bool missing)
    {
        missing = false;
        if (p.Display <= 0) return target;
        foreach (Display.Monitor m in Display.Monitors()) if (m.Number == p.Display) return m.Dev;
        missing = true;
        return null;
    }

    public void ApplyPreset(Preset p)
    {
        bool missing;
        string dev = DevFor(p, out missing);
        if (missing) { Warn("Display " + p.Display + " is not connected."); return; }
        string err = Switcher.Apply(dev, p);
        if (err != null) Warn(err);
        RefreshIcon();
    }

    public void PickResolution(int w, int h) { ApplyWithConfirm(delegate { return Display.SetMode(target, w, h, 0, -1); }); }   // 0 = keep the current Hz when offered
    public void PickRate(int hz) { State s = Read(); ApplyWithConfirm(delegate { return Display.SetMode(target, s.W, s.H, hz, -1); }); }

    public void PickOrientation(int o)
    {
        State s = Read();
        bool swap = (o & 1) != (s.Orient & 1);
        ApplyWithConfirm(delegate { return Display.SetMode(target, swap ? s.H : s.W, swap ? s.W : s.H, 0, o); });
    }

    public void PickScale(int pct)
    {
        string err = Dpi.Set(target, pct);
        if (err != null) Warn(err);
        RefreshIcon();
    }

    void RefreshIcon()
    {
        ValidateTarget();
        State s = Read();
        string scale = s.HaveScale ? s.Cur + "%" : "?";
        string tip = s.W + "x" + s.H + " @ " + s.Hz + " Hz  ·  " + scale;
        ni.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
        Icon old = ni.Icon;
        ni.Icon = MakeIcon(s.HaveScale ? s.Cur.ToString() : "?");
        if (old != null) old.Dispose();
    }

    static Icon MakeIcon(string text)
    {
        int s = SystemInformation.SmallIconSize.Width;
        using (Bitmap b = new Bitmap(s, s))
        using (Graphics g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            using (GraphicsPath gp = new GraphicsPath())
            {
                int r = Math.Max(3, s / 5);
                gp.AddArc(0, 0, r * 2, r * 2, 180, 90);
                gp.AddArc(s - 1 - r * 2, 0, r * 2, r * 2, 270, 90);
                gp.AddArc(s - 1 - r * 2, s - 1 - r * 2, r * 2, r * 2, 0, 90);
                gp.AddArc(0, s - 1 - r * 2, r * 2, r * 2, 90, 90);
                gp.CloseFigure();
                using (Brush br = new SolidBrush(Color.FromArgb(0x1F, 0x6F, 0xEB))) g.FillPath(br, gp);
            }
            float fs = text.Length >= 3 ? s * 0.42f : s * 0.55f;
            using (Font f = new Font("Segoe UI", fs, FontStyle.Bold, GraphicsUnit.Pixel))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                g.DrawString(text, f, Brushes.White, new RectangleF(0, 0, s, s + 1), sf);
            }
            IntPtr hi = b.GetHicon();
            Icon ic = (Icon)Icon.FromHandle(hi).Clone();
            DestroyIcon(hi);
            return ic;
        }
    }


    // Runs a manual display change, then asks "Keep changes?" and reverts after a timeout if unanswered,
    // so a mode the screen cannot show never strands the user.
    void ApplyWithConfirm(Func<string> change)
    {
        State a = Read();
        string err = change();
        RefreshIcon();
        if (err != null) { Warn(err); return; }
        State b = Read();
        if (a.W == b.W && a.H == b.H && a.Hz == b.Hz && a.Orient == b.Orient) return;   // nothing changed

        if (KeepChanges.Ask(15)) return;
        err = Display.SetMode(target, a.W, a.H, a.Hz, a.Orient);
        if (err == null && a.HaveScale) err = Switcher.SetScale(target, a.Cur);
        if (err != null) Warn("Could not revert: " + err);
        RefreshIcon();
    }

    public void SaveCurrentAsPreset()
    {
        State s = Read();
        string name = Prompt.Ask("Save current as preset", "Preset name:", s.W + "x" + s.H);
        if (name == null) return;
        int display = 0;
        foreach (Display.Monitor m in Display.Monitors()) if (m.Dev == target && !m.Primary) display = m.Number;
        try { Config.AddPreset(name, s.W, s.H, s.HaveScale ? s.Cur : 0, s.Hz, display, s.Orient); Warn("Saved preset \"" + name.Trim() + "\"."); }
        catch (Exception ex) { Warn(ex.Message); }
    }

    public static bool AutostartOn()
    {
        try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null; }
        catch { return false; }
    }

    public static void SetAutostart(bool on)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue(RunName, false);
            }
        }
        catch { }
    }
}

// ---------------------------------------------------------------- "keep these display settings?" countdown
static class KeepChanges
{
    // True = user chose Keep. Revert (or timeout, or closing the window) returns false.
    public static bool Ask(int seconds)
    {
        using (Form f = new Form())
        using (System.Windows.Forms.Timer t = new System.Windows.Forms.Timer())
        {
            int left = seconds;
            f.Text = "SwitchResW";
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.ControlBox = false; f.ShowInTaskbar = false; f.TopMost = true;
            f.StartPosition = FormStartPosition.CenterScreen;
            f.AutoScaleMode = AutoScaleMode.Dpi;
            f.ClientSize = new Size(320, 110);
            Label l = new Label(); l.AutoSize = false; l.Location = new Point(14, 14); l.Size = new Size(292, 44);
            Button keep = new Button(); keep.Text = "Keep changes"; keep.DialogResult = DialogResult.Yes; keep.Location = new Point(86, 72); keep.Width = 108;
            Button rev = new Button(); rev.Text = "Revert"; rev.DialogResult = DialogResult.No; rev.Location = new Point(202, 72); rev.Width = 104;
            f.AcceptButton = rev; f.CancelButton = rev;   // Enter / Esc revert: only a deliberate click keeps a mode you may not be able to see
            f.Controls.Add(l); f.Controls.Add(keep); f.Controls.Add(rev);
            MethodInvoker setText = delegate
            {
                l.Text = "Keep this display mode?\r\nReverting in " + left + " second" + (left == 1 ? "" : "s") + ".";
            };
            setText();
            t.Interval = 1000;
            t.Tick += delegate
            {
                left--;
                if (left <= 0) { f.DialogResult = DialogResult.No; f.Close(); return; }
                setText();
            };
            f.Shown += delegate { f.Activate(); rev.Focus(); t.Start(); };
            return f.ShowDialog() == DialogResult.Yes;
        }
    }
}

// ---------------------------------------------------------------- small text prompt
static class Prompt
{
    // Returns the entered text, or null if cancelled.
    public static string Ask(string title, string label, string def)
    {
        using (Form f = new Form())
        {
            f.Text = title;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MaximizeBox = false; f.MinimizeBox = false; f.ShowInTaskbar = false; f.TopMost = true;
            f.StartPosition = FormStartPosition.CenterScreen;
            f.AutoScaleMode = AutoScaleMode.Dpi;
            f.ClientSize = new Size(300, 100);
            Label l = new Label(); l.Text = label; l.AutoSize = true; l.Location = new Point(12, 12);
            TextBox t = new TextBox(); t.Text = def; t.Location = new Point(12, 34); t.Width = 276;
            Button ok = new Button(); ok.Text = "Save"; ok.DialogResult = DialogResult.OK; ok.Location = new Point(132, 66);
            Button no = new Button(); no.Text = "Cancel"; no.DialogResult = DialogResult.Cancel; no.Location = new Point(213, 66);
            f.AcceptButton = ok; f.CancelButton = no;
            f.Controls.Add(l); f.Controls.Add(t); f.Controls.Add(ok); f.Controls.Add(no);
            f.Shown += delegate { f.Activate(); t.SelectAll(); t.Focus(); };
            return f.ShowDialog() == DialogResult.OK ? t.Text : null;
        }
    }
}

// ---------------------------------------------------------------- about dialog
static class AboutBox
{
    const string Url = "https://github.com/duckytheworrier/SwitchResW";
    static Form open;

    public static void Show()
    {
        if (open != null && !open.IsDisposed) { open.Activate(); return; }
        Form f = new Form();
        f.Text = "About SwitchResW";
        f.FormBorderStyle = FormBorderStyle.FixedDialog;
        f.MaximizeBox = false; f.MinimizeBox = false; f.ShowInTaskbar = false;
        f.StartPosition = FormStartPosition.CenterScreen;
        f.AutoScaleMode = AutoScaleMode.Dpi;
        f.ClientSize = new Size(340, 150);
        try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        Label t = new Label();
        t.Text = "SwitchResW " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        t.Font = new Font(f.Font.FontFamily, 12f, FontStyle.Bold);
        t.AutoSize = true; t.Location = new Point(16, 14);

        Label d = new Label();
        d.Text = "Switch resolution, refresh rate and DPI scale\r\nfrom the tray.\r\n\r\nBy Duc Dao. Free and open source (MIT).";
        d.AutoSize = true; d.Location = new Point(16, 42);

        LinkLabel l = new LinkLabel();
        l.Text = Url; l.AutoSize = true; l.Location = new Point(16, 116);
        l.LinkClicked += delegate
        {
            try { Process.Start(Url); } catch { }
        };

        f.Controls.Add(t); f.Controls.Add(d); f.Controls.Add(l);
        open = f;
        f.Show();
        f.Activate();
    }
}

// ---------------------------------------------------------------- command line (for testing / scripting)
static class Cli
{
    // SwitchResW [--display N] --info | --modes | --list-presets | --displays | --apply N | --scale PCT|rec
    //                          | --res W H [HZ] | --rotate DEG | --version
    public static int Run(string[] a)
    {
        // Optional leading "--display N" picks the monitor (\\.\DISPLAYn); default is the primary one.
        string dev = null;
        if (a.Length >= 3 && a[0].ToLowerInvariant() == "--display")
        {
            int dn;
            if (!int.TryParse(a[1], out dn)) { Console.WriteLine("bad display number"); return 2; }
            dev = DevByNumber(dn);
            if (dev == null) { Console.WriteLine("display " + dn + " is not connected"); return 1; }
            string[] rest = new string[a.Length - 2];
            Array.Copy(a, 2, rest, 0, rest.Length);
            a = rest;
        }
        string c = a[0].ToLowerInvariant();
        int n1 = 0, n2 = 0, n3 = 0;
        if (c == "--version") { Console.WriteLine("SwitchResW " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3)); return 0; }
        if (c == "--displays")
        {
            foreach (Display.Monitor m in Display.Monitors())
            {
                int w, h, hz;
                Display.Current(m.Dev, out w, out h, out hz);
                Console.WriteLine("{0}: {1}{2}  {3}x{4} @ {5}Hz", m.Number, m.Name, m.Primary ? " (primary)" : "", w, h, hz);
            }
            return 0;
        }
        if (c == "--info")
        {
            int w, h, hz, cur, rec, mn, mx;
            Display.Current(dev, out w, out h, out hz);
            Console.WriteLine("mode {0}x{1} @ {2}Hz, {3}", w, h, hz, Display.OrientationName(Display.Orientation(dev)).ToLowerInvariant());
            if (Dpi.Get(dev, out cur, out rec, out mn, out mx))
            {
                List<string> s = new List<string>();
                foreach (int v in Dpi.Steps(mn, mx)) s.Add(v.ToString());
                Console.WriteLine("scale {0}% (recommended {1}%) selectable: {2}", cur, rec, string.Join(",", s.ToArray()));
            }
            else Console.WriteLine("scale: unavailable (" + Dpi.Diag + ")");
            return 0;
        }
        if (c == "--modes") { foreach (string m in Display.ListModes(dev)) Console.WriteLine(m); return 0; }
        if (c == "--scale" && a.Length > 1 && a[1].ToLowerInvariant().StartsWith("rec")) return Report(Switcher.SetScale(dev, -1));
        if (c == "--scale" && a.Length > 1 && int.TryParse(a[1], out n1)) return Report(Dpi.Set(dev, n1));
        if (c == "--list-presets")
        {
            List<Preset> all = Config.Load();
            for (int i = 0; i < all.Count; i++) Console.WriteLine((i + 1) + ": " + all[i].Text().Replace("·", "|"));
            return 0;
        }
        if (c == "--res" && a.Length > 2 && int.TryParse(a[1], out n1) && int.TryParse(a[2], out n2) &&
            (a.Length < 4 || int.TryParse(a[3], out n3)))
            return Report(Display.SetMode(dev, n1, n2, n3, -1));
        if (c == "--rotate" && a.Length > 1 && int.TryParse(a[1], out n1) && n1 % 90 == 0)
        {
            int o = (n1 / 90) % 4, w, h, hz;
            Display.Current(dev, out w, out h, out hz);
            bool swap = (o & 1) != (Display.Orientation(dev) & 1);
            return Report(Display.SetMode(dev, swap ? h : w, swap ? w : h, 0, o));
        }
        if (c == "--apply" && a.Length > 1 && int.TryParse(a[1], out n1))
        {
            List<Preset> ps = Config.Load();
            if (n1 < 1 || n1 > ps.Count) { Console.WriteLine("no such preset"); return 1; }
            Preset p = ps[n1 - 1];
            if (p.Display > 0) { dev = DevByNumber(p.Display); if (dev == null) { Console.WriteLine("display " + p.Display + " is not connected"); return 1; } }
            return Report(Switcher.Apply(dev, p));
        }
        Console.WriteLine("usage: SwitchResW [--display N] [--info | --modes | --displays | --list-presets | --apply N |");
        Console.WriteLine("                   --scale PCT|rec | --res W H [HZ] | --rotate 0|90|180|270 | --version]");
        return 2;
    }

    static string DevByNumber(int n)
    {
        foreach (Display.Monitor m in Display.Monitors()) if (m.Number == n) return m.Dev;
        return null;
    }

    static int Report(string err) { Console.WriteLine(err ?? "ok"); return err == null ? 0 : 1; }
}
