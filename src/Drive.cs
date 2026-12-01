// Google Drive con un botón: en lugar de la consola de rclone (preguntas en inglés), "rclone authorize" abre el
// navegador, el usuario elige su cuenta y toca Permitir, y el permiso se guarda en la conexión.
//
// Dos niveles de acceso:
//  - drive.file: solo lo que suba CopyLightRay. Para respaldos es lo más seguro: si alguien se lleva el archivo
//    de configuración, no ve el resto del Drive.
//  - drive: todo el Drive (para bajar o sincronizar lo que ya está ahí).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

static class DriveSetup
{
    public const string ScopeApp = "drive.file", ScopeAll = "drive";

    // El permiso propio de CopyLightRay en Google (ver build.ps1). Sin él, rclone usa su permiso compartido,
    // que Google limita para todos sus usuarios a la vez.
    public static bool HasOwnClient { get { return GoogleClient.Id != "" && GoogleClient.Secret != ""; } }

    // Abre el navegador y espera el permiso. Devuelve el token (JSON) o null con el motivo en error.
    // started recibe el proceso de rclone para poder cancelarlo.
    public static string Authorize(string scope, Action<Process> started, out string error)
    {
        return Authorize(scope, null, null, started, out error);
    }

    // clientId/clientSecret: los de la persona (Conexiones › avanzadas); null = el permiso de CopyLightRay.
    public static string Authorize(string scope, string clientId, string clientSecret, Action<Process> started, out string error)
    {
        error = null;
        Dictionary<string, string> conf = new Dictionary<string, string>();
        conf["scope"] = scope;
        if (!string.IsNullOrEmpty(clientId)) { conf["client_id"] = clientId; conf["client_secret"] = clientSecret ?? ""; }
        else if (HasOwnClient) { conf["client_id"] = GoogleClient.Id; conf["client_secret"] = GoogleClient.Secret; }
        string blob = B64Url(Encoding.UTF8.GetBytes(Util.ToJson(conf)));
        string o, e;
        int code = Util.Run("authorize drive " + blob, out o, out e, started);
        string token = ExtractToken(o + "\n" + e);
        if (token != null) return token;
        error = code == 0 ? L.T("Google no devolvió el permiso.") : (Explain(e) ?? ConsoleMenu.LastErrorLine(e));
        if (error == "") error = L.T("Se canceló o se cerró el navegador antes de terminar.");
        return null;
    }

    // rclone imprime el resultado entre "--->" y "<---End paste": el token en JSON o (con el formato nuevo) un
    // texto base64 con {"token": "..."} adentro.
    public static string ExtractToken(string output)
    {
        int a = output.IndexOf("--->"), b = output.IndexOf("<---");
        if (a < 0 || b < a) return null;
        string t = output.Substring(a + 4, b - a - 4).Trim();
        if (t.StartsWith("{")) return t.Contains("access_token") ? t : null;
        try
        {
            string j = Encoding.UTF8.GetString(FromB64Url(t));
            Dictionary<string, object> d = Util.ParseObject(j);
            if (d == null) return null;
            if (d.ContainsKey("token")) return Util.Str(d, "token");
            if (d.ContainsKey("access_token")) return j;
        }
        catch { }
        return null;
    }

    // Crea la conexión ya autorizada (sin preguntas).
    public static string Create(string name, string scope, string token)
    {
        List<string> a = new List<string> { "config", "create", name, "drive", "scope", scope };
        if (HasOwnClient) { a.Add("client_id"); a.Add(GoogleClient.Id); a.Add("client_secret"); a.Add(GoogleClient.Secret); }
        a.Add("token"); a.Add(token);
        a.Add("--non-interactive");
        string o, e;
        int rc = Util.Run(ConsoleMenu.JoinArgs(a), out o, out e, null);
        return rc == 0 ? null : ConsoleMenu.LastErrorLine(e);
    }

    public static string FreeName()
    {
        string o, e;
        Util.Run("listremotes", out o, out e, null);
        if (!o.Contains("gdrive:")) return "gdrive";
        int n = 2;
        while (o.Contains("gdrive" + n + ":")) n++;
        return "gdrive" + n;
    }

    static string B64Url(byte[] b)
    {
        return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    static byte[] FromB64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        while (s.Length % 4 != 0) s += "=";
        return Convert.FromBase64String(s);
    }

    // ¿Esta conexión es de Google Drive? (para las opciones y mensajes propios de Drive)
    public static bool IsDrive(string type)
    {
        return type == "drive";
    }

    // Errores de Drive explicados. null = no es un error conocido de Drive.
    public static string Explain(string err)
    {
        string l = (err ?? "").ToLowerInvariant();
        if (l.Contains("uploadlimitexceeded") || l.Contains("user rate limit exceeded") && l.Contains("upload"))
            return L.T("Google Drive permite subir hasta 750 GB por día y por cuenta. Llegaste al límite: lo que falta se puede subir mañana (lo ya subido no se repite).");
        if (l.Contains("storagequotaexceeded") || l.Contains("quota") && l.Contains("storage"))
            return L.T("Tu Google Drive está lleno. Liberá espacio (o vaciá la papelera de Drive) y volvé a intentar.");
        if (l.Contains("ratelimitexceeded") || l.Contains("userratelimitexceeded") || l.Contains("403: rate limit") || l.Contains("too many requests"))
            return L.T("Google está frenando las peticiones (límite de velocidad compartido). rclone reintenta solo; si se repite, bajá los simultáneos a 2 o 4.");
        if (l.Contains("invalid_grant") || l.Contains("token expired") || l.Contains("couldn't fetch token") || l.Contains("oauth2: cannot fetch token"))
            return L.T("El permiso de Google venció o se revocó. Borrá la conexión y volvé a conectar con «Google Drive...».");
        if (l.Contains("duplicate object") || l.Contains("duplicate directory") || l.Contains("duplicate"))
            return L.T("En Google Drive hay dos archivos o carpetas con el mismo nombre en el mismo lugar (Drive lo permite, una PC no). Renombrá o borrá uno de los dos en drive.google.com.");
        if (l.Contains("access_denied") || l.Contains("admin_policy_enforced") || l.Contains("org_internal"))
            return L.T("Google no dio el permiso. Si tocaste «Cancelar», volvé a intentar. Con una cuenta de trabajo o de estudio, el administrador puede bloquear apps externas: probá con una cuenta personal o pedile que permita CopyLightRay.");
        if (l.Contains("cannotdownloadabusivefile") || l.Contains("abuse"))
            return L.T("Google marcó un archivo como posible virus y no deja bajarlo con programas.");
        if (l.Contains("exportsizelimitexceeded"))
            return L.T("Un documento de Google es demasiado grande para convertirlo a archivo de Office.");
        return null;
    }
}

// Ventana simple para conectar Google Drive: nombre, nivel de acceso y un botón.
class DriveConnectForm : Form
{
    TextBox tbName;
    RadioButton rbApp, rbAll;
    Button btnGo, btnClose;
    Label lblStatus;
    Process running;
    bool busy;
    public string CreatedName, ResultText;

    public DriveConnectForm()
    {
        Text = L.T("Conectar con Google Drive");
        Font = Theme.Normal;
        BackColor = Theme.Back;
        StartPosition = FormStartPosition.CenterParent;
        ShowIcon = false;
        MinimizeBox = false;
        MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new Size(560, 400);

        FlowLayoutPanel b = new FlowLayoutPanel();
        b.Dock = DockStyle.Fill;
        b.FlowDirection = FlowDirection.TopDown;
        b.WrapContents = false;
        b.Padding = new Padding(18, 14, 18, 10);

        Label title = new Label();
        title.Text = L.T("Google Drive");
        title.Font = Theme.Big;
        title.AutoSize = true;
        Label intro = new Label();
        intro.Text = L.T("Se abre el navegador: elegí tu cuenta de Google y tocá «Permitir». CopyLightRay nunca ve tu contraseña; Google le da un permiso que podés quitar cuando quieras desde tu cuenta de Google (Seguridad › Conexiones con terceros).");
        intro.ForeColor = Theme.Muted;
        intro.AutoSize = true;
        intro.MaximumSize = new Size(520, 0);
        intro.Margin = new Padding(0, 4, 0, 12);
        b.Controls.Add(title);
        b.Controls.Add(intro);

        FlowLayoutPanel row = new FlowLayoutPanel();
        row.AutoSize = true;
        row.WrapContents = false;
        row.Margin = new Padding(0, 0, 0, 10);
        Label ln = new Label();
        ln.Text = L.T("Nombre de la conexión:");
        ln.AutoSize = true;
        ln.Margin = new Padding(0, 5, 8, 0);
        tbName = new TextBox();
        tbName.Width = 160;
        tbName.Text = DriveSetup.FreeName();
        row.Controls.Add(ln);
        row.Controls.Add(tbName);
        b.Controls.Add(row);

        Label la = new Label();
        la.Text = L.T("¿A qué puede entrar CopyLightRay?");
        la.Font = Theme.Bold;
        la.AutoSize = true;
        b.Controls.Add(la);
        rbApp = new RadioButton();
        rbApp.Text = L.T("Solo a lo que suba CopyLightRay  (recomendado para respaldos)");
        rbApp.AutoSize = true;
        rbApp.Checked = true;
        rbApp.Margin = new Padding(0, 6, 0, 0);
        Label ha = Hint(L.T("No ve el resto de tu Drive. Ideal para respaldar la PC o el celular en una carpeta de Drive."));
        rbAll = new RadioButton();
        rbAll.Text = L.T("Todo mi Google Drive");
        rbAll.AutoSize = true;
        rbAll.Margin = new Padding(0, 6, 0, 0);
        Label hb = Hint(L.T("Para bajar a la PC o sincronizar archivos que ya están en Drive. Google va a mostrar «Google no verificó esta app» (este permiso amplio requiere una auditoría paga): si confiás, tocá «Configuración avanzada» › «Ir a CopyLightRay»."));
        b.Controls.Add(rbApp);
        b.Controls.Add(ha);
        b.Controls.Add(rbAll);
        b.Controls.Add(hb);

        lblStatus = new Label();
        lblStatus.AutoSize = true;
        lblStatus.MaximumSize = new Size(520, 0);
        lblStatus.Margin = new Padding(0, 14, 0, 0);
        b.Controls.Add(lblStatus);

        Panel bottom = new Panel();
        bottom.Dock = DockStyle.Bottom;
        bottom.Height = 54;
        bottom.Padding = new Padding(18, 10, 18, 12);
        btnGo = new Button();
        btnGo.Text = L.T("Conectar con Google");
        btnGo.Dock = DockStyle.Right;
        btnGo.Width = 180;
        btnGo.FlatStyle = FlatStyle.Flat;
        btnGo.FlatAppearance.BorderSize = 0;
        btnGo.BackColor = Theme.Blue;
        btnGo.ForeColor = Color.White;
        btnGo.Font = Theme.Bold;
        btnGo.Click += delegate { Go(); };
        Panel gap = new Panel(); gap.Dock = DockStyle.Right; gap.Width = 8;
        btnClose = new Button();
        btnClose.Text = L.T("Cerrar");
        btnClose.Dock = DockStyle.Right;
        btnClose.Width = 110;
        btnClose.Click += delegate { Close(); };
        bottom.Controls.Add(btnClose);
        bottom.Controls.Add(gap);
        bottom.Controls.Add(btnGo);

        Controls.Add(b);
        Controls.Add(bottom);
        AcceptButton = btnGo;
        Util.Fit(this);
        FormClosing += delegate (object s, FormClosingEventArgs e)
        {
            if (!busy) return;
            if (MessageBox.Show(this, L.T("Todavía se está esperando el permiso de Google. ¿Cancelar?"), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { e.Cancel = true; return; }
            try { if (running != null && !running.HasExited) running.Kill(); } catch { }
        };
    }

    static Label Hint(string t)
    {
        Label l = new Label();
        l.Text = t;
        l.ForeColor = Theme.Muted;
        l.Font = Theme.Small;
        l.AutoSize = true;
        l.MaximumSize = new Size(500, 0);
        l.Margin = new Padding(20, 0, 0, 0);
        return l;
    }

    void Status(Color c, string t)
    {
        lblStatus.ForeColor = c;
        lblStatus.Text = t;
    }

    void Ui(Action a)
    {
        try { if (!IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { }
    }

    void Go()
    {
        string name = tbName.Text.Trim();
        if (!Regex.IsMatch(name, "^[A-Za-z0-9_][A-Za-z0-9_.\\-]*$") || name.Length < 2)
        {
            Status(Theme.Red, L.T("Nombre inválido: usá letras, números, guion, punto o guion bajo (sin espacios)."));
            return;
        }
        string o0, e0;
        Util.Run("listremotes", out o0, out e0, null);
        foreach (string l in o0.Split('\n'))
            if (l.Trim() == name + ":") { Status(Theme.Red, L.T("Ya existe una conexión '") + name + "'."); return; }

        string scope = rbApp.Checked ? DriveSetup.ScopeApp : DriveSetup.ScopeAll;
        busy = true;
        btnGo.Enabled = tbName.Enabled = rbApp.Enabled = rbAll.Enabled = false;
        btnClose.Text = L.T("Cancelar");
        Status(Theme.Blue, L.T("Se abrió el navegador: elegí tu cuenta de Google y tocá «Permitir». Después volvé a esta ventana."));
        Task.Factory.StartNew(delegate
        {
            string err;
            string token = DriveSetup.Authorize(scope, delegate (Process p) { running = p; }, out err);
            if (token == null) { Ui(delegate { Done(false, err); }); return; }
            Ui(delegate { Status(Theme.Blue, L.T("Permiso recibido. Guardando la conexión...")); });
            string cerr = DriveSetup.Create(name, scope, token);
            if (cerr != null) { Ui(delegate { Done(false, L.T("rclone no pudo guardar la conexión: ") + cerr); }); return; }
            string o, e;
            int rc = Util.Run("about " + ConsoleMenu.Quote(name + ":") + " --json" + Util.Timeouts, out o, out e, null);
            Dictionary<string, object> about = rc == 0 ? Util.ParseObject(o) : null;
            Ui(delegate
            {
                CreatedName = name;
                string free = about != null && Util.Num(about, "free") >= 0 ? L.T("  ·  libre: ") + Util.Bytes(Util.Num(about, "free")) : "";
                if (rc == 0) Done(true, L.T("✓ Google Drive conectado como '") + name + ":'" + free + L.T(". Ya podés elegirlo como origen o destino."));
                else Done(true, L.T("Conexión guardada, pero la prueba falló: ") + (DriveSetup.Explain(e) ?? ConsoleMenu.LastErrorLine(e)));
            });
        });
    }

    void Done(bool ok, string text)
    {
        busy = false;
        running = null;
        btnClose.Text = L.T("Cerrar");
        if (ok)
        {
            // salió bien: se cierra sola y el aviso queda en la ventana principal (ResultText)
            Status(Theme.Green, text);
            btnGo.Visible = false;
            ResultText = text;
            Timer t = new Timer();
            t.Interval = 900;
            t.Tick += delegate { t.Stop(); Close(); };
            t.Start();
        }
        else
        {
            Status(Theme.Red, text);
            btnGo.Enabled = tbName.Enabled = rbApp.Enabled = rbAll.Enabled = true;
        }
    }
}
