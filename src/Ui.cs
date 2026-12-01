// Piezas comunes de la ventana: colores, líneas de estado, tarjetas y utilidades.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

static class Theme
{
    public static readonly Color Header = Color.FromArgb(15, 23, 42);
    public static readonly Color HeaderText = Color.FromArgb(226, 232, 240);
    public static readonly Color HeaderMuted = Color.FromArgb(148, 163, 184);
    public static readonly Color Back = Color.FromArgb(241, 245, 249);
    public static readonly Color Card = Color.White;
    public static readonly Color Border = Color.FromArgb(203, 213, 225);
    public static readonly Color Text = Color.FromArgb(15, 23, 42);
    public static readonly Color Muted = Color.FromArgb(100, 116, 139);
    public static readonly Color Blue = Color.FromArgb(37, 99, 235);
    public static readonly Color Green = Color.FromArgb(22, 163, 74);
    public static readonly Color Amber = Color.FromArgb(217, 119, 6);
    public static readonly Color Red = Color.FromArgb(220, 38, 38);
    public static readonly Color Purple = Color.FromArgb(124, 58, 237);
    public static readonly Color Slate = Color.FromArgb(71, 85, 105);
    public static readonly Color Teal = Color.FromArgb(13, 148, 136);
    public static readonly Color LogBack = Color.FromArgb(15, 23, 42);
    public static readonly Color LogText = Color.FromArgb(203, 213, 225);

    public static readonly Font Normal = new Font("Segoe UI", 9F);
    public static readonly Font Bold = new Font("Segoe UI Semibold", 9F);
    public static readonly Font Small = new Font("Segoe UI", 8.25F);
    public static readonly Font Section = new Font("Segoe UI Semibold", 10F);
    public static readonly Font Big = new Font("Segoe UI Semibold", 12F);
    public static readonly Font Title = new Font("Segoe UI Semibold", 15F);
    public static readonly Font Mono = new Font("Consolas", 9F);
}

enum Kind { Info, Busy, Ok, Warn, Error }

// Una línea "● texto" con el punto del color del resultado.
class StatusLine : Control
{
    Kind kind = Kind.Info;

    public StatusLine()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 20;
        Font = Theme.Normal;
    }

    public Kind Kind { get { return kind; } }

    public void Set(Kind k, string text)
    {
        kind = k;
        Text = text;
        Visible = text != null;
        Invalidate();
    }

    public static Color ColorOf(Kind k)
    {
        switch (k)
        {
            case Kind.Ok: return Theme.Green;
            case Kind.Warn: return Theme.Amber;
            case Kind.Error: return Theme.Red;
            case Kind.Busy: return Theme.Blue;
            default: return Theme.Muted;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent != null ? Parent.BackColor : Theme.Card);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int d = (int)(Height * 0.42);
        int y = (Height - d) / 2;
        using (Brush b = new SolidBrush(ColorOf(kind)))
        {
            if (kind == Kind.Busy)
                using (Pen p = new Pen(ColorOf(kind), 2f)) e.Graphics.DrawEllipse(p, 2, y, d, d);
            else
                e.Graphics.FillEllipse(b, 2, y, d, d);
        }
        Rectangle r = new Rectangle(d + 10, 0, Width - d - 10, Height);
        Color c = kind == Kind.Error ? Theme.Red : Theme.Text;
        TextRenderer.DrawText(e.Graphics, Text, Font, r, c,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

// Tarjeta seleccionable de operación (Copiar, Backup, Clonar...).
class OpCard : Control
{
    public string Op;
    public string Caption;
    public string Description;
    public Color Accent;
    bool selected, hover;

    public OpCard(string op, string caption, string description, Color accent)
    {
        Op = op; Caption = caption; Description = description; Accent = accent;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        Margin = new Padding(0, 0, 10, 0);
        Dock = DockStyle.Fill;
    }

    public bool Selected
    {
        get { return selected; }
        set { selected = value; Invalidate(); }
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Theme.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        Color back = !Enabled ? Color.FromArgb(248, 250, 252) : selected ? Blend(Accent, Color.White, 0.09) : hover ? Color.FromArgb(248, 250, 252) : Theme.Card;
        using (GraphicsPath p = Rounded(r, 8))
        {
            using (Brush b = new SolidBrush(back)) g.FillPath(b, p);
            using (Pen pen = new Pen(selected ? Accent : Theme.Border, selected ? 2f : 1f)) g.DrawPath(pen, p);
        }
        // franja de color a la izquierda
        using (Brush b = new SolidBrush(Enabled ? Accent : Theme.Border))
            g.FillRectangle(b, 1, 8, 4, Height - 16);

        int pad = 14;
        Color tc = Enabled ? Theme.Text : Theme.Muted;
        int half = Height / 2;
        Rectangle title = new Rectangle(pad, 4, Width - pad - 8, half - 2);
        TextRenderer.DrawText(g, (selected ? "◉  " : "○  ") + Caption, Theme.Section, title, selected ? Accent : tc,
            TextFormatFlags.Left | TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis);
        Rectangle desc = new Rectangle(pad, half + 2, Width - pad - 8, half - 6);
        TextRenderer.DrawText(g, Description, Theme.Small, desc, Enabled ? Theme.Muted : Theme.Border,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis);
    }

    static Color Blend(Color a, Color b, double t)
    {
        return Color.FromArgb((int)(b.R + (a.R - b.R) * t), (int)(b.G + (a.G - b.G) * t), (int)(b.B + (a.B - b.B) * t));
    }

    internal static GraphicsPath Rounded(Rectangle r, int radius)
    {
        int d = radius * 2;
        GraphicsPath p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

// "ORIGEN   D:\...\carpeta": etiqueta de color y ruta cortada al medio si no entra.
class PathRow : Control
{
    readonly string tag;
    readonly Color color;

    public PathRow(string tag, Color color)
    {
        this.tag = tag;
        this.color = color;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Font = Theme.Big;
    }

    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Theme.Card);
        int w = TextRenderer.MeasureText(L.T("DESTINO"), Theme.Bold).Width + 18;
        TextRenderer.DrawText(e.Graphics, tag, Theme.Bold, new Rectangle(0, 0, w, Height), color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(w, 0, Width - w, Height), ForeColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.PathEllipsis | TextFormatFlags.NoPrefix);
    }
}

// Panel blanco con borde redondeado.
class CardPanel : Panel
{
    public CardPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Card;
        Padding = new Padding(14, 10, 14, 10);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent != null ? Parent.BackColor : Theme.Back);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        using (GraphicsPath p = OpCard.Rounded(r, 8))
        {
            using (Brush b = new SolidBrush(Theme.Card)) e.Graphics.FillPath(b, p);
            using (Pen pen = new Pen(Theme.Border)) e.Graphics.DrawPath(pen, p);
        }
    }
}

static class Util
{
    static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

    public static string ToJson(object o) { return json.Serialize(o); }

    // Escala de pantalla (1.25 = 125%). Los controles se crean pensando en 96 DPI y se agrandan con Fit().
    static float dpi = -1;
    public static float Dpi
    {
        get
        {
            if (dpi < 0) using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96f;
            return dpi;
        }
    }

    public static void Fit(Control c)
    {
        if (Dpi > 1.01f) c.Scale(new SizeF(Dpi, Dpi));
    }

    public static int Px(int v) { return (int)(v * Dpi); }

    public static Dictionary<string, object> ParseObject(string s)
    {
        try { return json.DeserializeObject(s) as Dictionary<string, object>; }
        catch { return null; }
    }

    public static object[] ParseArray(string s)
    {
        try { return json.DeserializeObject(s) as object[]; }
        catch { return null; }
    }

    public static double Num(Dictionary<string, object> d, string key)
    {
        object v;
        if (d == null || !d.TryGetValue(key, out v) || v == null) return -1;
        try { return Convert.ToDouble(v); } catch { return -1; }
    }

    public static string Str(Dictionary<string, object> d, string key)
    {
        object v;
        if (d == null || !d.TryGetValue(key, out v) || v == null) return "";
        return v.ToString();
    }

    public static string Bytes(double b)
    {
        if (b < 0) return "?";
        string[] u = { "B", "KB", "MB", "GB", "TB", "PB" };
        int i = 0;
        while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
        return (i == 0 ? b.ToString("0") : b.ToString(b < 10 ? "0.0" : "0")) + " " + u[i];
    }

    public static string Duration(double seconds)
    {
        if (seconds < 0) return "-";
        TimeSpan t = TimeSpan.FromSeconds(seconds);
        if (t.TotalHours >= 1) return (int)t.TotalHours + "h " + t.Minutes + "m";
        if (t.TotalMinutes >= 1) return t.Minutes + "m " + t.Seconds + "s";
        return t.Seconds + "s";
    }

    // rclone que se puede cortar: el proceso queda en 'holder' para matarlo si cambia la ruta.
    public static int Run(string cmdline, out string output, out string errors, Action<Process> started)
    {
        ProcessStartInfo psi = new ProcessStartInfo(ConsoleMenu.rclone, cmdline);
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardOutputEncoding = Encoding.UTF8;
        psi.StandardErrorEncoding = Encoding.UTF8;
        using (Process p = Process.Start(psi))
        {
            if (started != null) started(p);
            System.Threading.Tasks.Task<string> err = p.StandardError.ReadToEndAsync();
            output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            errors = err.Result;
            return p.ExitCode;
        }
    }

    public static string Timeouts
    {
        get { return " --contimeout 10s --timeout 20s --retries 1 --low-level-retries 1"; }
    }
}
