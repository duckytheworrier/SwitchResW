// Confirm.cs - the "Keep this display mode?" countdown, drawn in the same style as the flyout.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class KeepChanges
{
    // True = the user clicked Keep. Revert, Esc, Enter, timeout or closing the window all return false:
    // only a deliberate click keeps a mode you may not be able to see.
    public static bool Ask(int seconds)
    {
        IntPtr old = Dpix.Set(Dpix.PerMonitor);
        try
        {
            using (ConfirmForm f = new ConfirmForm(seconds)) return f.ShowDialog() == DialogResult.Yes;
        }
        finally { Dpix.Restore(old); }
    }
}

class ConfirmForm : Form
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

    Theme th = Theme.Current();
    float sc = 1f;
    bool rounded;
    Font fTitle, fText, fBold;
    System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    int totalMs, startTick;
    int focus;          // 0 = Revert, 1 = Keep
    int hover = -1;
    Rectangle revertR, keepR;

    public ConfirmForm(int seconds)
    {
        totalMs = seconds * 1000;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false; ShowIcon = false; TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        timer.Interval = 50;
        timer.Tick += delegate
        {
            if (Remaining() <= 0) { DialogResult = DialogResult.No; Close(); return; }
            Invalidate();
        };
    }

    int S(float v) { return (int)Math.Round(v * sc); }
    int Remaining() { return totalMs - unchecked(Environment.TickCount - startTick); }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x80;        // WS_EX_TOOLWINDOW
            cp.ClassStyle |= 0x20000;  // CS_DROPSHADOW
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int pref = 2;
        rounded = DwmSetWindowAttribute(Handle, 33, ref pref, 4) == 0;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        sc = Dpix.ForPoint(Dpix.CursorPos()) / 96f;
        fTitle = new Font("Segoe UI", S(16), FontStyle.Bold, GraphicsUnit.Pixel);
        fText = new Font("Segoe UI", S(13), FontStyle.Regular, GraphicsUnit.Pixel);
        fBold = new Font("Segoe UI", S(13), FontStyle.Bold, GraphicsUnit.Pixel);
        int w = S(380), h = S(184);
        Rectangle wa = Dpix.WorkArea(Dpix.CursorPos());
        SetBounds(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2, w, h);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        startTick = Environment.TickCount;
        timer.Start();
        Activate();
        SetForegroundWindow(Handle);
    }

    void Choose(bool keep) { DialogResult = keep ? DialogResult.Yes : DialogResult.No; Close(); }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (key == Keys.Escape) { Choose(false); return true; }
        if (key == Keys.Enter || key == Keys.Space) { Choose(focus == 1); return true; }
        if (key == Keys.Left || key == Keys.Right || key == Keys.Tab) { focus = 1 - focus; Invalidate(); return true; }
        return base.ProcessCmdKey(ref msg, key);
    }

    int ButtonAt(Point p) { return revertR.Contains(p) ? 0 : keepR.Contains(p) ? 1 : -1; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = ButtonAt(e.Location);
        if (i != hover) { hover = i; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int i = ButtonAt(e.Location);
        if (i >= 0) Choose(i == 1);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(th.Bg);
        int pad = S(22), w = ClientSize.Width, h = ClientSize.Height;

        int secs = (int)Math.Ceiling(Math.Max(0, Remaining()) / 1000.0);
        Ui.Txt(g, "Keep this display mode?", fTitle, th.Text, new Rectangle(pad, S(18), w - 2 * pad, S(26)), TextFormatFlags.Left);
        Ui.Txt(g, "Reverting in " + secs + " second" + (secs == 1 ? "" : "s") + " if you do nothing.", fText, th.Sub,
            new Rectangle(pad, S(48), w - 2 * pad, S(20)), TextFormatFlags.Left);

        Rectangle track = new Rectangle(pad, S(84), w - 2 * pad, S(4));
        Ui.Fill(g, track, th.Chip, S(2));
        int fillW = (int)(track.Width * Math.Max(0, Math.Min(1.0, Remaining() / (double)totalMs)));
        if (fillW > S(4)) Ui.Fill(g, new Rectangle(track.X, track.Y, fillW, track.Height), th.Accent, S(2));

        int gap = S(10), bh = S(36), bw = (w - 2 * pad - gap) / 2, by = h - pad - bh;
        revertR = new Rectangle(pad, by, bw, bh);
        keepR = new Rectangle(pad + bw + gap, by, bw, bh);
        Ui.Fill(g, revertR, hover == 0 ? th.ChipHover : th.Chip, S(6));
        Ui.Txt(g, "Revert", fText, th.Text, revertR, TextFormatFlags.HorizontalCenter);
        Ui.Fill(g, keepR, hover == 1 ? th.AccentHover : th.Accent, S(6));
        Ui.Txt(g, "Keep changes", fBold, th.AccentText, keepR, TextFormatFlags.HorizontalCenter);

        Rectangle f = focus == 0 ? revertR : keepR;
        f.Inflate(S(2), S(2));
        using (GraphicsPath fp = Ui.Round(f, S(8))) using (Pen fpen = new Pen(focus == 0 ? th.Accent : th.Text, Math.Max(1.5f, S(1.5f)))) g.DrawPath(fpen, fp);

        using (GraphicsPath bp = Ui.Round(new Rectangle(0, 0, w - 1, h - 1), rounded ? S(8) : 0))
        using (Pen pen = new Pen(th.Border, 1)) g.DrawPath(pen, bp);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            if (fTitle != null) fTitle.Dispose();
            if (fText != null) fText.Dispose();
            if (fBold != null) fBold.Dispose();
        }
        base.Dispose(disposing);
    }
}
