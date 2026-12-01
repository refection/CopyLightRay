// Aviso de versiones nuevas, como Rufus: una vez por día (si el usuario lo permite) baja de GitHub un
// manifiesto chico (copylightray-update.json) y su firma (.sig). Solo se cree en el manifiesto si la firma
// es válida con la clave pública que viene dentro del programa: la clave privada está guardada fuera de
// GitHub y de Drive, así que aunque alguien entre a la cuenta no puede anunciar una versión falsa.
// El programa no baja ni ejecuta nada solo: muestra el aviso y abre la página de la versión en el navegador.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

static class Updates
{
    public const string Repo = "refection/CopyLightRay";
    public const string ReleasesPage = "https://github.com/" + Repo + "/releases";
    const string LatestBase = "https://github.com/" + Repo + "/releases/latest/download/";
    public const string ManifestName = "copylightray-update.json";

    // Clave pública de firma de versiones (RSA 3072, PKCS#1 v1.5 + SHA-256). La privada NO está en el repositorio.
    const string PublicKeyXml = "<RSAKeyValue><Modulus>nR9kCGVH4zRiOh8HWtMRkTc7MDL676nZz5XAO0IZSYrge+Jq4YaTL5Zy9hwV4SD+cJRffN4YxoM8bbHNABQ1WS4NtIuXENHz1aOko/qTeKRtZa1CAyyPRPw38CUl8FBTpls5AW7fNR6kHlgyekZtXDfkAUpz8+vnrm6jDKzAiwzLHUezVVxdPPTm9yUNtjvnH4ygm0Nb7LeprMSPY8ds036GfmIndqqlXYZfp0LbzMAhwz/wNUxpLCMbnMr/XzGh8vBtpuQQAJJtZ/sVu7idBaHK95MMk5i9tHeHepzEM7FU14QpSHC7ZE9gIkUzJfoadzLZfn0H+ChMLOLMpwlrtuupqV8nISveKrJUnIUHX3dAjtwduyX+Mg7SNUwHxeYznfOc45tbfL75B/MFWKTYMjOQTEV9+/dN4K8LgZCQdMBhU7MaHr164zzsTFNNOpW39uF/hRbtae/o9hraObZ4RPDC8788k8rLPeKnIZ+mtNVUNpoCiguqlGisNA476wf/</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

    public class Info
    {
        public string Version, Date, Page, NotesEn, NotesEs, WinUrl, WinSha256, MacUrl, MacSha256;
        public string Notes { get { return L.Spanish && NotesEs != "" ? NotesEs : NotesEn; } }
    }

    static string ManifestUrl
    {
        get
        {
#if NOADMIN_TEST
            // pruebas: un manifiesto local (file:///...) en lugar del de GitHub
            string t = Environment.GetEnvironmentVariable("COPYLIGHTRAY_ACTUALIZAR");
            if (!string.IsNullOrEmpty(t)) return t;
#endif
            return LatestBase + ManifestName;
        }
    }

    // ------------------------------------------------------------------ preferencia del usuario

    static string SettingsFile { get { return Path.Combine(App.DataRoot, "actualizaciones.txt"); } }

    static Dictionary<string, string> Read()
    {
        Dictionary<string, string> d = new Dictionary<string, string>();
        try
        {
            foreach (string line in File.ReadAllLines(SettingsFile))
            {
                int i = line.IndexOf('=');
                if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
            }
        }
        catch { }
        return d;
    }

    static void Write(string key, string value)
    {
        Dictionary<string, string> d = Read();
        d[key] = value;
        List<string> lines = new List<string>();
        foreach (KeyValuePair<string, string> kv in d) lines.Add(kv.Key + "=" + kv.Value);
        try { File.WriteAllLines(SettingsFile, lines.ToArray()); } catch { }
    }

    // null = todavía no se le preguntó
    public static bool? Auto
    {
        get
        {
            string v;
            if (!Read().TryGetValue("auto", out v)) return null;
            return v == "si";
        }
        set { Write("auto", value == true ? "si" : "no"); }
    }

    static bool DueToday
    {
        get
        {
            string v; DateTime last;
            if (!Read().TryGetValue("ultima", out v) || !DateTime.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out last)) return true;
            return (DateTime.Now - last).TotalHours >= 20;
        }
    }

    public static string Skipped
    {
        get { string v; return Read().TryGetValue("omitir", out v) ? v : ""; }
        set { Write("omitir", value); }
    }

    // ------------------------------------------------------------------ consulta

    static byte[] Get(string url)
    {
        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2 (GitHub no acepta menos)
        WebRequest req = WebRequest.Create(url);
        req.Timeout = 10000;
        HttpWebRequest http = req as HttpWebRequest;
        if (http != null)
        {
            http.UserAgent = App.Name + "/" + App.Version;
            http.ReadWriteTimeout = 10000;
            http.AllowAutoRedirect = true;
        }
        using (WebResponse resp = req.GetResponse())
        using (Stream s = resp.GetResponseStream())
        using (MemoryStream m = new MemoryStream())
        {
            byte[] buf = new byte[8192];
            int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0)
            {
                m.Write(buf, 0, n);
                if (m.Length > 256 * 1024) throw new InvalidDataException("too big");
            }
            return m.ToArray();
        }
    }

    public static bool Verify(byte[] data, byte[] signature)
    {
        try
        {
            using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider())
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(PublicKeyXml);
                return rsa.VerifyData(data, "SHA256", signature);
            }
        }
        catch { return false; }
    }

    // Baja y verifica el manifiesto. error: null = bien; "firma" = no está firmado por nosotros; otro texto = no se pudo.
    public static Info Fetch(out string error)
    {
        error = null;
        byte[] json, sig;
        try
        {
            json = Get(ManifestUrl);
            sig = Get(ManifestUrl + ".sig");
        }
        catch (Exception ex) { error = ex.Message; return null; }
        if (!Verify(json, sig)) { error = "firma"; return null; }
        Dictionary<string, object> d = Util.ParseObject(Encoding.UTF8.GetString(json));
        if (d == null || Util.Str(d, "app") != App.Name) { error = "formato"; return null; }
        Info i = new Info();
        i.Version = Util.Str(d, "version");
        i.Date = Util.Str(d, "date");
        i.Page = Util.Str(d, "page");
        i.NotesEn = Util.Str(d, "notes_en");
        i.NotesEs = Util.Str(d, "notes_es");
        Dictionary<string, object> w = d.ContainsKey("windows") ? d["windows"] as Dictionary<string, object> : null;
        Dictionary<string, object> m = d.ContainsKey("mac") ? d["mac"] as Dictionary<string, object> : null;
        i.WinUrl = Util.Str(w, "url"); i.WinSha256 = Util.Str(w, "sha256");
        i.MacUrl = Util.Str(m, "url"); i.MacSha256 = Util.Str(m, "sha256");
        // solo se abren enlaces del repositorio oficial
        if (!i.Page.StartsWith("https://github.com/" + Repo + "/")) i.Page = ReleasesPage;
        if (ParseVersion(i.Version) == null) { error = "formato"; return null; }
        return i;
    }

    static Version ParseVersion(string s)
    {
        Version v;
        if (string.IsNullOrEmpty(s)) return null;
        if (s.IndexOf('.') < 0) s += ".0";
        return Version.TryParse(s.TrimStart('v', 'V'), out v) ? v : null;
    }

    public static bool IsNewer(string version)
    {
        Version a = ParseVersion(version), b = ParseVersion(App.Version);
        return a != null && b != null && a > b;
    }

    // Consulta automática al abrir (en segundo plano). found se llama en el hilo de la ventana.
    public static void CheckInBackground(Control ui, Action<Info> found)
    {
        if (Auto != true || !DueToday) return;
        Task.Factory.StartNew(delegate
        {
            string err;
            Info i = Fetch(out err);
            if (err == null) Write("ultima", DateTime.Now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture));
            if (i != null && IsNewer(i.Version) && i.Version != Skipped)
                try { ui.BeginInvoke(found, i); } catch { }
        });
    }

    public static void OpenPage(Info i)
    {
        try { Process.Start(new ProcessStartInfo(i != null && i.Page != "" ? i.Page : ReleasesPage) { UseShellExecute = true }); } catch { }
    }

    // La primera vez: preguntar (como Rufus). Se guarda la respuesta.
    public static void AskOnce(IWin32Window owner)
    {
        if (Auto != null) return;
        DialogResult r = MessageBox.Show(owner,
            L.T("¿Querés que CopyLightRay te avise cuando haya una versión nueva?\n\nUna vez por día consulta un archivo chico y firmado en GitHub. No se envía nada sobre vos ni tu PC, y nada se instala solo: solo aparece un aviso con el enlace.\n\nSe puede cambiar después en «Acerca de»."),
            App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        Auto = r == DialogResult.Yes;
    }
}

// La barra que aparece arriba cuando hay una versión nueva.
class UpdateBar : Panel
{
    readonly Label text;
    Updates.Info info;

    public UpdateBar()
    {
        Dock = DockStyle.Top;
        Height = 42;
        BackColor = Color.FromArgb(219, 234, 254);
        Padding = new Padding(16, 7, 16, 7);
        Visible = false;

        text = new Label();
        text.Dock = DockStyle.Fill;
        text.TextAlign = ContentAlignment.MiddleLeft;
        text.ForeColor = Color.FromArgb(30, 64, 175);
        text.Font = Theme.Bold;
        text.AutoEllipsis = true;
        text.UseMnemonic = false;

        Button get = Btn(L.T("Descargar"), Theme.Blue, 110, true);
        get.Click += delegate { Updates.OpenPage(info); };
        Button notes = Btn(L.T("Novedades"), Theme.Blue, 110, false);
        notes.Click += delegate { ShowNotes(FindForm(), info); };
        Button later = Btn(L.T("Más tarde"), Theme.Blue, 100, false);
        later.Click += delegate { Visible = false; };
        Button skip = Btn(L.T("Omitir esta versión"), Theme.Blue, 150, false);
        skip.Click += delegate { if (info != null) Updates.Skipped = info.Version; Visible = false; };

        ToolTip tips = new ToolTip();
        tips.SetToolTip(get, L.T("Abre la página oficial de la versión en GitHub para bajarla.\nCopyLightRay no baja ni instala nada solo."));
        tips.SetToolTip(later, L.T("Oculta el aviso hasta la próxima vez que abras el programa."));
        tips.SetToolTip(skip, L.T("No avisar más de esta versión (sí de las siguientes)."));

        Controls.Add(text);
        foreach (Button b in new[] { skip, later, notes, get })
        {
            Panel gap = new Panel(); gap.Dock = DockStyle.Right; gap.Width = 8;
            Controls.Add(gap);
            Controls.Add(b);
        }
    }

    static Button Btn(string t, Color c, int w, bool filled)
    {
        Button b = new Button();
        b.Text = t;
        b.Dock = DockStyle.Right;
        b.Width = w;
        b.FlatStyle = FlatStyle.Flat;
        if (filled) { b.FlatAppearance.BorderSize = 0; b.BackColor = c; b.ForeColor = Color.White; b.Font = Theme.Bold; }
        else b.FlatAppearance.BorderColor = c;
        return b;
    }

    public void ShowUpdate(Updates.Info i)
    {
        info = i;
        text.Text = "⬆  " + App.Name + " " + i.Version + L.T(" está disponible (tenés la ") + App.Version + ")" +
            (i.Notes != "" ? "  ·  " + FirstLine(i.Notes) : "");
        Visible = true;
    }

    static string FirstLine(string s)
    {
        int n = s.IndexOf('\n');
        return (n >= 0 ? s.Substring(0, n) : s).Trim();
    }

    public static void ShowNotes(Form owner, Updates.Info i)
    {
        if (i == null) return;
        string body = App.Name + " " + i.Version + (i.Date != "" ? "  (" + i.Date + ")" : "") + "\r\n\r\n" +
            (i.Notes == "" ? L.T("(sin notas)") : i.Notes.Replace("\r\n", "\n").Replace("\n", "\r\n")) + "\r\n\r\n" +
            L.T("Verificación (SHA-256):") + "\r\n" +
            (i.WinSha256 != "" ? "  CopyLightRay.exe      " + i.WinSha256 + "\r\n" : "") +
            (i.MacSha256 != "" ? "  CopyLightRay-mac.zip  " + i.MacSha256 + "\r\n" : "") +
            "\r\n" + L.T("Este aviso está firmado digitalmente por Refection Engineer y fue verificado por CopyLightRay.");
        using (Form f = new Form())
        {
            f.Text = L.T("Novedades de ") + App.Name + " " + i.Version;
            f.Font = Theme.Normal;
            f.StartPosition = FormStartPosition.CenterParent;
            f.MinimizeBox = false; f.ShowIcon = false;
            f.Padding = new Padding(14);
            TextBox t = new TextBox();
            t.Multiline = true; t.ReadOnly = true; t.ScrollBars = ScrollBars.Vertical; t.Dock = DockStyle.Fill;
            t.Font = Theme.Mono; t.BackColor = Color.FromArgb(248, 250, 252);
            t.Text = body;
            Panel bottom = new Panel(); bottom.Dock = DockStyle.Bottom; bottom.Height = 44; bottom.Padding = new Padding(0, 10, 0, 0);
            Button close = new Button(); close.Text = L.T("Cerrar"); close.Dock = DockStyle.Right; close.Width = 100; close.DialogResult = DialogResult.OK;
            Button get = new Button(); get.Text = L.T("Descargar"); get.Dock = DockStyle.Right; get.Width = 120;
            get.Click += delegate { Updates.OpenPage(i); };
            Panel gap = new Panel(); gap.Dock = DockStyle.Right; gap.Width = 8;
            bottom.Controls.Add(get); bottom.Controls.Add(gap); bottom.Controls.Add(close);
            f.Controls.Add(t); f.Controls.Add(bottom);
            f.AcceptButton = close; f.CancelButton = close;
            f.Shown += delegate { t.Select(0, 0); f.ActiveControl = close; };
            Util.Fit(f);
            f.Size = new Size(Util.Px(720), Util.Px(480));
            f.ShowDialog(owner);
        }
    }
}
