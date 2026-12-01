// Conexión por internet con Tailscale: una red privada y cifrada entre los equipos de la misma cuenta de
// Tailscale (WireGuard). CopyLightRay no la instala ni la configura: si está, la usa para encontrar las PCs
// que comparten (consulta directa a cada equipo de esa red) y se conecta igual que en la red local, con el
// código o la vinculación. Tailscale es gratis para uso personal y no ve los archivos (van cifrados de punta a punta).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Windows.Forms;

class TsPeer
{
    public string Name, Ip, Os;
    public bool Online;
}

static class Tailscale
{
    public const string DownloadPage = "https://tailscale.com/download/windows";

    public static string Exe
    {
        get
        {
            foreach (string d in new[] { Environment.GetEnvironmentVariable("ProgramW6432"), Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)") })
            {
                if (string.IsNullOrEmpty(d)) continue;
                string f = Path.Combine(d, "Tailscale", "tailscale.exe");
                if (File.Exists(f)) return f;
            }
            return null;
        }
    }

    public static bool Installed { get { return Exe != null; } }

    // 100.64.0.0/10: las direcciones que reparte Tailscale
    public static bool IsTailscaleIp(string ip)
    {
        IPAddress a;
        if (!IPAddress.TryParse(ip ?? "", out a) || a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        byte[] b = a.GetAddressBytes();
        return b[0] == 100 && (b[1] & 0xC0) == 64;
    }

    public class State
    {
        public bool Running;          // conectado a su red
        public string BackendState;   // Running, NeedsLogin, Stopped...
        public string SelfIp, SelfName;
        public List<TsPeer> Peers = new List<TsPeer>();
    }

    static State cache;
    static DateTime cacheAt;

    // "tailscale status --json" (cacheado unos segundos). Sin Tailscale: Running = false.
    public static State Status()
    {
        if (cache != null && (DateTime.Now - cacheAt).TotalSeconds < 5) return cache;
        State s = new State();
#if NOADMIN_TEST
        // pruebas: COPYLIGHTRAY_TAILSCALE=ip1,ip2 simula una red de Tailscale con esos equipos (sin instalarlo)
        string fake = Environment.GetEnvironmentVariable("COPYLIGHTRAY_TAILSCALE");
        if (!string.IsNullOrEmpty(fake))
        {
            s.Running = true; s.BackendState = "Running"; s.SelfIp = "100.64.0.1"; s.SelfName = "esta-pc";
            int n = 1;
            foreach (string ip in fake.Split(',')) { TsPeer p = new TsPeer(); p.Ip = ip.Trim(); p.Name = "equipo-" + n++; p.Online = true; p.Os = "windows"; s.Peers.Add(p); }
            cache = s; cacheAt = DateTime.Now;
            return s;
        }
#endif
        string exe = Exe;
        if (exe == null) { cache = s; cacheAt = DateTime.Now; return s; }
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, "status --json");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = System.Text.Encoding.UTF8;
            using (Process p = Process.Start(psi))
            {
                System.Threading.Tasks.Task<string> err = p.StandardError.ReadToEndAsync();
                string o = p.StandardOutput.ReadToEnd();
                p.WaitForExit(8000);
                Dictionary<string, object> d = Util.ParseObject(o);
                if (d != null)
                {
                    s.BackendState = Util.Str(d, "BackendState");
                    s.Running = s.BackendState == "Running";
                    Dictionary<string, object> self = d.ContainsKey("Self") ? d["Self"] as Dictionary<string, object> : null;
                    if (self != null) { s.SelfName = Util.Str(self, "HostName"); s.SelfIp = FirstV4(self); }
                    Dictionary<string, object> peers = d.ContainsKey("Peer") ? d["Peer"] as Dictionary<string, object> : null;
                    if (peers != null)
                        foreach (object v in peers.Values)
                        {
                            Dictionary<string, object> x = v as Dictionary<string, object>;
                            if (x == null) continue;
                            TsPeer t = new TsPeer();
                            t.Name = Util.Str(x, "HostName");
                            t.Ip = FirstV4(x);
                            t.Online = Util.Str(x, "Online") == "True";
                            t.Os = Util.Str(x, "OS");
                            if (t.Ip != null) s.Peers.Add(t);
                        }
                }
            }
        }
        catch { }
        cache = s; cacheAt = DateTime.Now;
        return s;
    }

    static string FirstV4(Dictionary<string, object> x)
    {
        object v;
        if (!x.TryGetValue("TailscaleIPs", out v)) return null;
        System.Collections.IEnumerable arr = v as System.Collections.IEnumerable;
        if (arr == null || v is string) return null;
        foreach (object o in arr) { string s = o as string; if (s != null && IsTailscaleIp(s)) return s; }
        return null;
    }

    public static List<TsPeer> Peers()
    {
        State s = Status();
        return s.Running ? s.Peers : new List<TsPeer>();
    }

    public static void OpenDownload()
    {
        try { Process.Start(new ProcessStartInfo(DownloadPage) { UseShellExecute = true }); } catch { }
    }

    // Abre la app de Tailscale (para iniciar sesión o prenderla).
    public static void OpenApp()
    {
        string exe = Exe;
        if (exe == null) return;
        string ipn = Path.Combine(Path.GetDirectoryName(exe), "tailscale-ipn.exe");
        try { Process.Start(new ProcessStartInfo(File.Exists(ipn) ? ipn : exe, File.Exists(ipn) ? "" : "up") { UseShellExecute = true }); } catch { }
    }
}

// Explica qué es Tailscale antes de mandar a instalarlo: para qué sirve, que es seguro y gratis, y qué hacer.
class TailscaleSetupForm : Form
{
    public TailscaleSetupForm()
    {
        Text = L.T("Conectar por internet");
        Font = Theme.Normal;
        BackColor = Theme.Back;
        StartPosition = FormStartPosition.CenterParent;
        ShowIcon = false;
        MinimizeBox = false;
        MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new Size(600, 470);

        FlowLayoutPanel b = new FlowLayoutPanel();
        b.Dock = DockStyle.Fill;
        b.FlowDirection = FlowDirection.TopDown;
        b.WrapContents = false;
        b.Padding = new Padding(20, 16, 20, 8);

        Label title = new Label();
        title.Text = L.T("🌐  Conectar con una PC que está lejos");
        title.Font = Theme.Big;
        title.AutoSize = true;
        b.Controls.Add(title);
        b.Controls.Add(Para(L.T("Para llegar a una PC fuera de tu red (otra casa, la oficina), CopyLightRay usa Tailscale: un servicio gratuito que crea una red privada y cifrada solo entre TUS equipos. Es como si las dos PCs estuvieran en la misma red, aunque estén en distintas ciudades."), false));

        b.Controls.Add(Head(L.T("¿Es seguro?")));
        b.Controls.Add(Para(L.T("Sí. Lo usan empresas y millones de personas. Solo entran los equipos que vos agregues con tu cuenta; nadie más ve tus PCs. Los archivos viajan cifrados de punta a punta (Tailscale no puede verlos) y además CopyLightRay sigue pidiendo el código o la vinculación."), true));

        b.Controls.Add(Head(L.T("Qué hay que hacer (una sola vez, en las dos PCs)")));
        b.Controls.Add(Para(L.T("1. Tocá «Descargar Tailscale»: se abre la página oficial (tailscale.com). Instalalo como cualquier programa.\n2. Iniciá sesión con la MISMA cuenta en las dos PCs (Google, Microsoft o GitHub).\n3. Volvé a Discovery: las PCs de tu red de Tailscale que estén compartiendo aparecen en la lista con «Internet».\n\nCopyLightRay no instala nada por su cuenta: la descarga y la instalación las hacés vos desde la página oficial."), false));

        Panel bottom = new Panel();
        bottom.Dock = DockStyle.Bottom;
        bottom.Height = 56;
        bottom.Padding = new Padding(20, 10, 20, 12);
        Button go = new Button();
        go.Text = L.T("Descargar Tailscale");
        go.Dock = DockStyle.Right;
        go.Width = 190;
        go.FlatStyle = FlatStyle.Flat;
        go.FlatAppearance.BorderSize = 0;
        go.BackColor = Theme.Teal;
        go.ForeColor = Color.White;
        go.Font = Theme.Bold;
        go.Click += delegate { Tailscale.OpenDownload(); DialogResult = DialogResult.OK; Close(); };
        Panel gap = new Panel(); gap.Dock = DockStyle.Right; gap.Width = 8;
        Button later = new Button();
        later.Text = L.T("Ahora no");
        later.Dock = DockStyle.Right;
        later.Width = 110;
        later.Click += delegate { Close(); };
        bottom.Controls.Add(later);
        bottom.Controls.Add(gap);
        bottom.Controls.Add(go);

        Controls.Add(b);
        Controls.Add(bottom);
        AcceptButton = go;
        CancelButton = later;
        Util.Fit(this);
    }

    static Label Head(string t)
    {
        Label l = new Label();
        l.Text = t;
        l.Font = Theme.Bold;
        l.AutoSize = true;
        l.Margin = new Padding(0, 10, 0, 2);
        return l;
    }

    static Label Para(string t, bool green)
    {
        Label l = new Label();
        l.Text = t;
        l.ForeColor = green ? Theme.Green : Theme.Text;
        l.AutoSize = true;
        l.MaximumSize = new Size(560, 0);
        l.Margin = new Padding(0, 4, 0, 4);
        return l;
    }
}
