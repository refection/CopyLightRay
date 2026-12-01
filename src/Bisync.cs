// Sincronización bidireccional (rclone bisync): saber si es la primera vez y explicar la primera pasada.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

static class Bisync
{
    // Carpeta donde rclone guarda los listados de cada par de carpetas.
    public static string WorkDir { get { return App.DataDir("bisync"); } }

    static string Marker { get { return Path.Combine(WorkDir, "pares.txt"); } }

    // rclone nombra los listados con las dos rutas completas, cambiando ':' '\' '/' y espacios por '_'.
    public static string SessionName(string p1, string p2)
    {
        return Clean(p1) + ".." + Clean(p2);
    }

    static string Clean(string p)
    {
        return p.TrimEnd('\\', '/').Replace(':', '_').Replace('\\', '_').Replace('/', '_').Replace(' ', '_');
    }

    // Windows no admite nombres de archivo de más de 255 caracteres: con rutas muy largas bisync no puede guardar sus listados.
    public static bool TooLong(string p1, string p2)
    {
        return (SessionName(p1, p2) + ".path1.lst-new").Length > 250;
    }

    // ¿Ya hubo una primera pasada para este par? (los listados de rclone, o nuestro registro)
    public static bool Known(string p1, string p2)
    {
        string name = SessionName(p1, p2);
        if (File.Exists(Path.Combine(WorkDir, name + ".path1.lst")) && File.Exists(Path.Combine(WorkDir, name + ".path2.lst"))) return true;
        try { return File.Exists(Marker) && Array.IndexOf(File.ReadAllLines(Marker), Key(p1, p2)) >= 0; }
        catch { return false; }
    }

    public static void Remember(string p1, string p2)
    {
        try { if (!Known(p1, p2)) File.AppendAllText(Marker, Key(p1, p2) + Environment.NewLine); } catch { }
    }

    // rclone pidió repetir la primera pasada: se olvida el par para volver a ofrecerla.
    public static void Forget(string p1, string p2)
    {
        try
        {
            if (!File.Exists(Marker)) return;
            List<string> keep = new List<string>(File.ReadAllLines(Marker));
            keep.Remove(Key(p1, p2));
            File.WriteAllLines(Marker, keep.ToArray());
        }
        catch { }
    }

    static string Key(string p1, string p2) { return p1 + "\t" + p2; }

    // Si una sincronización se cortó (apagón, Cancelar), rclone deja un archivo .lck que no vence nunca y la
    // próxima se niega a arrancar. Si el proceso que lo dejó ya no existe, se quita. Devuelve true si lo quitó.
    public static bool RemoveStaleLock(string p1, string p2)
    {
        string lck = Path.Combine(WorkDir, SessionName(p1, p2) + ".lck");
        if (!File.Exists(lck)) return false;
        try
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(lck), "\"PID\"\\s*:\\s*\"?(\\d+)");
            if (m.Success)
            {
                try
                {
                    System.Diagnostics.Process p = System.Diagnostics.Process.GetProcessById(int.Parse(m.Groups[1].Value));
                    if (!p.HasExited && p.ProcessName.ToLowerInvariant().Contains("rclone")) return false; // sigue corriendo de verdad
                }
                catch (ArgumentException) { } // ese proceso ya no existe
            }
            File.Delete(lck);
            return true;
        }
        catch { return false; }
    }
}

// Primera vez con un par de carpetas: hay que juntar los dos lados (resync). Se explica y se elige qué lado manda.
class ResyncDialog : Form
{
    RadioButton rNewer, rSrc, rDst;
    public string Mode = "newer";

    public ResyncDialog(string from, string to, bool dry, bool again)
    {
        Text = again ? L.T("Hay que repetir la primera pasada") : L.T("Primera sincronización de estas carpetas");
        Font = Theme.Normal;
        BackColor = Theme.Card;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false; ShowIcon = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(22, 18, 22, 14);

        FlowLayoutPanel f = new FlowLayoutPanel();
        f.FlowDirection = FlowDirection.TopDown;
        f.AutoSize = true;
        f.WrapContents = false;
        f.Controls.Add(Brand.Text(again ? L.T("rclone necesita volver a comparar todo desde cero") : L.T("Es la primera vez que se sincronizan estas dos carpetas"),
            Theme.Big, Theme.Text, 520));
        f.Controls.Add(Brand.Text(L.T("ORIGEN:   ") + from + "\nDESTINO:  " + to, Theme.Mono, Theme.Text, 520));
        f.Controls.Add(Brand.Text(L.T("En esta primera pasada se juntan las dos carpetas: lo que está de un solo lado se copia al otro ") +
            L.T("y no se borra nada. Desde la próxima vez, los cambios y los borrados de cada lado pasan al otro."), Theme.Normal, Theme.Text, 520));
        f.Controls.Add(Brand.Text(L.T("Si un archivo está en los dos lados y es distinto, ¿cuál se queda?"), Theme.Bold, Theme.Text, 520));
        rNewer = Radio(L.T("El más nuevo (recomendado)"), true);
        rSrc = Radio(L.T("El del ORIGEN  (") + Short(from) + ")", false);
        rDst = Radio(L.T("El del DESTINO  (") + Short(to) + ")", false);
        f.Controls.Add(rNewer); f.Controls.Add(rSrc); f.Controls.Add(rDst);
        if (dry) f.Controls.Add(Brand.Text(L.T("Simulación activada: se va a mostrar qué haría, sin cambiar nada."), Theme.Small, Theme.Blue, 520));

        FlowLayoutPanel b = new FlowLayoutPanel();
        b.AutoSize = true;
        b.FlowDirection = FlowDirection.RightToLeft;
        b.MinimumSize = new Size(520, 0);
        b.Margin = new Padding(0, 12, 0, 0);
        Button ok = new Button(); ok.Text = dry ? L.T("Simular primera pasada") : L.T("Hacer la primera pasada"); ok.AutoSize = true;
        ok.BackColor = Theme.Green; ok.ForeColor = Color.White; ok.FlatStyle = FlatStyle.Flat; ok.FlatAppearance.BorderSize = 0;
        ok.Click += delegate { Mode = rSrc.Checked ? "path1" : rDst.Checked ? "path2" : "newer"; DialogResult = DialogResult.OK; };
        Button cancel = new Button(); cancel.Text = L.T("Cancelar"); cancel.AutoSize = true; cancel.DialogResult = DialogResult.Cancel;
        b.Controls.Add(ok); b.Controls.Add(cancel);
        f.Controls.Add(b);
        AcceptButton = ok; CancelButton = cancel;
        Controls.Add(f);
        Util.Fit(this);
    }

    static RadioButton Radio(string text, bool on)
    {
        RadioButton r = new RadioButton();
        r.Text = text;
        r.Checked = on;
        r.AutoSize = true;
        r.Margin = new Padding(12, 2, 0, 2);
        return r;
    }

    static string Short(string p)
    {
        return p.Length > 40 ? "..." + p.Substring(p.Length - 37) : p;
    }
}
