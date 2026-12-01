// Crear o editar una conexión con TODAS las opciones que rclone trae para ese tipo.
// El formulario se arma solo a partir de "rclone config providers": vacío = valor por defecto de rclone.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

static class Backends
{
    static List<Dictionary<string, object>> all;

    // Los más usados primero; después el resto por orden alfabético.
    static readonly string[] popular = { "ftp", "sftp", "smb", "s3", "webdav", "drive", "onedrive", "dropbox", "box", "mega", "pcloud", "b2", "azureblob", "google cloud storage", "local", "alias", "crypt", "union" };

    public static List<Dictionary<string, object>> All
    {
        get
        {
            if (all != null) return all;
            string o, e;
            Util.Run("config providers", out o, out e, null);
            all = new List<Dictionary<string, object>>();
            object[] arr = Util.ParseArray(o);
            if (arr != null)
                foreach (object x in arr)
                {
                    Dictionary<string, object> d = x as Dictionary<string, object>;
                    if (d != null && Util.Str(d, "Hide") != "True") all.Add(d);
                }
            all = all.OrderBy(d => { int i = Array.IndexOf(popular, Util.Str(d, "Name")); return i < 0 ? 999 : i; })
                     .ThenBy(d => Util.Str(d, "Name")).ToList();
            return all;
        }
    }

    public static Dictionary<string, object> Get(string type)
    {
        foreach (Dictionary<string, object> d in All) if (Util.Str(d, "Name") == type) return d;
        return null;
    }

    public static List<Dictionary<string, object>> Options(Dictionary<string, object> backend)
    {
        List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
        object[] opts = backend == null ? null : backend["Options"] as object[];
        if (opts != null)
            foreach (object x in opts)
            {
                Dictionary<string, object> d = x as Dictionary<string, object>;
                if (d != null && Util.Num(d, "Hide") <= 0) list.Add(d);
            }
        return list;
    }

    // Las de navegador (Google Drive, OneDrive, Dropbox...) tienen "token".
    public static bool IsOAuth(Dictionary<string, object> backend)
    {
        foreach (Dictionary<string, object> o in Options(backend)) if (Util.Str(o, "Name") == "token") return true;
        return false;
    }

    // "AWS,Minio" = solo esos; "!AWS,Minio" = todos menos esos; "" = todos.
    public static bool AppliesTo(Dictionary<string, object> item, string provider)
    {
        string p = Util.Str(item, "Provider");
        if (p == "" || provider == null) return true;
        bool neg = p.StartsWith("!");
        bool inList = p.TrimStart('!').Split(',').Contains(provider);
        return neg ? !inList : inList;
    }

    public static object[] Examples(Dictionary<string, object> opt)
    {
        object v;
        return opt.TryGetValue("Examples", out v) ? v as object[] : null;
    }
}

class ExampleItem
{
    public string Value, Help;
    public override string ToString() { return Help == "" ? Value : Value + "    —  " + Help; }
}

class RemoteEditor : Form
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

    readonly bool editing;
    readonly Dictionary<string, string> original = new Dictionary<string, string>();
    readonly Dictionary<string, string> typed = new Dictionary<string, string>(); // lo escrito, para no perderlo al cambiar de vista
    readonly List<KeyValuePair<Dictionary<string, object>, Control>> fields = new List<KeyValuePair<Dictionary<string, object>, Control>>();

    TextBox tbName;
    ComboBox cbType, cbProvider;
    Label lblDesc, lblProvider, lblStatus;
    CheckBox chkAdvanced;
    Panel scroll;
    TableLayoutPanel grid;
    Button btnSave;
    ToolTip tip = new ToolTip();

    public string CreatedName;
    public bool Quiet; // pruebas: sin carteles

    public RemoteEditor(string editName)
    {
        editing = editName != null;
        Text = editing ? L.T("Editar conexión ") + editName + ":" : L.T("Nueva conexión");
        Font = Theme.Normal;
        BackColor = Theme.Back;
        StartPosition = FormStartPosition.CenterParent;
        ShowIcon = false;
        MinimizeBox = false;
        Size = new Size(820, 680);
        MinimumSize = new Size(640, 480);
        tip.AutoPopDelay = 30000;

        TableLayoutPanel top = new TableLayoutPanel();
        top.Dock = DockStyle.Top;
        top.Height = 128;
        top.Padding = new Padding(14, 12, 14, 0);
        top.ColumnCount = 4;
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 50));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.RowCount = 4;
        top.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        top.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        top.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        top.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));

        top.Controls.Add(FieldLabel(L.T("Nombre")), 0, 0);
        tbName = new TextBox();
        tbName.Dock = DockStyle.Fill;
        tbName.Text = editing ? editName : "";
        tbName.ReadOnly = editing;
        top.Controls.Add(tbName, 1, 0);
        top.Controls.Add(FieldLabel(L.T("Tipo")), 2, 0);
        cbType = new ComboBox();
        cbType.DropDownStyle = ComboBoxStyle.DropDownList;
        cbType.Dock = DockStyle.Fill;
        cbType.MaxDropDownItems = 20;
        top.Controls.Add(cbType, 3, 0);
        tip.SetToolTip(tbName, L.T("Nombre corto para reconocerla (sin espacios), ej: celular, nas, backup-s3."));
        tip.SetToolTip(cbType, L.T("Tipo de servidor o servicio. Arriba los más usados."));

        lblDesc = new Label();
        lblDesc.Dock = DockStyle.Fill;
        lblDesc.ForeColor = Theme.Muted;
        lblDesc.AutoEllipsis = true;
        top.Controls.Add(lblDesc, 0, 1);
        top.SetColumnSpan(lblDesc, 4);

        lblProvider = FieldLabel(L.T("Proveedor"));
        top.Controls.Add(lblProvider, 0, 2);
        cbProvider = new ComboBox();
        cbProvider.DropDownStyle = ComboBoxStyle.DropDownList;
        cbProvider.Dock = DockStyle.Fill;
        cbProvider.MaxDropDownItems = 20;
        top.Controls.Add(cbProvider, 1, 2);
        top.SetColumnSpan(cbProvider, 3);

        chkAdvanced = new CheckBox();
        chkAdvanced.Text = L.T("Mostrar también las opciones avanzadas");
        chkAdvanced.AutoSize = true;
        top.Controls.Add(chkAdvanced, 0, 3);
        top.SetColumnSpan(chkAdvanced, 4);

        scroll = new Panel();
        scroll.Dock = DockStyle.Fill;
        scroll.AutoScroll = true;
        scroll.BackColor = Theme.Card;
        scroll.Padding = new Padding(14, 10, 14, 10);

        Panel bottom = new Panel();
        bottom.Dock = DockStyle.Bottom;
        bottom.Height = 54;
        bottom.Padding = new Padding(14, 10, 14, 10);
        lblStatus = new Label();
        lblStatus.Dock = DockStyle.Fill;
        lblStatus.TextAlign = ContentAlignment.MiddleLeft;
        lblStatus.AutoEllipsis = true;
        btnSave = new Button();
        btnSave.Text = editing ? L.T("Guardar y probar") : L.T("Crear y probar");
        btnSave.Dock = DockStyle.Right;
        btnSave.Width = 150;
        btnSave.FlatStyle = FlatStyle.Flat;
        btnSave.FlatAppearance.BorderSize = 0;
        btnSave.BackColor = Theme.Green;
        btnSave.ForeColor = Color.White;
        btnSave.Font = Theme.Bold;
        btnSave.Click += delegate { Save(); };
        Button cancel = new Button();
        cancel.Text = L.T("Cerrar");
        cancel.Dock = DockStyle.Right;
        cancel.Width = 100;
        cancel.DialogResult = DialogResult.Cancel;
        Panel gap = new Panel(); gap.Dock = DockStyle.Right; gap.Width = 8;
        tip.SetToolTip(cbProvider, L.T("Empresa o software del servidor S3: muestra solo las opciones que le corresponden."));
        tip.SetToolTip(chkAdvanced, L.T("Opciones poco usadas: tiempos de espera, cifrado, proxies...\nNormalmente no hace falta tocarlas."));
        tip.SetToolTip(btnSave, L.T("Guarda la conexión y prueba que funcione."));
        tip.SetToolTip(cancel, L.T("Cerrar sin guardar."));
        bottom.Controls.Add(lblStatus);
        bottom.Controls.Add(cancel);
        bottom.Controls.Add(gap);
        bottom.Controls.Add(btnSave);
        CancelButton = cancel;

        Controls.Add(scroll);
        Controls.Add(top);
        Controls.Add(bottom);
        Util.Fit(top);
        Util.Fit(bottom);
        Size = new Size(Util.Px(820), Math.Min(Util.Px(680), Screen.PrimaryScreen.WorkingArea.Height - 40));

        foreach (Dictionary<string, object> b in Backends.All)
            cbType.Items.Add(new ExampleItem { Value = Util.Str(b, "Name"), Help = Util.Str(b, "Description") });

        if (editing) LoadExisting(editName);
        cbType.SelectedIndexChanged += delegate { Remember(); typed.Clear(); FillProviders(); Rebuild(); SuggestName(); };
        cbProvider.SelectedIndexChanged += delegate { Remember(); Rebuild(); };
        chkAdvanced.CheckedChanged += delegate { Remember(); Rebuild(); };
        if (!editing && cbType.Items.Count > 0) cbType.SelectedIndex = 0;
        else { FillProviders(); Rebuild(); }
        cbType.Enabled = !editing;
    }

    // ftp1, ftp2... el primero libre, mientras el usuario no haya escrito otro
    string suggested;
    void SuggestName()
    {
        if (editing || Backend == null) return;
        if (tbName.Text != "" && tbName.Text != suggested) return;
        string o, e;
        Util.Run("listremotes", out o, out e, null);
        string baseName = Regex.Replace(Util.Str(Backend, "Name"), "[^A-Za-z0-9]", "");
        int n = 1;
        while (o.Contains(baseName + n + ":")) n++;
        suggested = baseName + n;
        tbName.Text = suggested;
    }

    static Label FieldLabel(string text)
    {
        Label l = new Label();
        l.Text = text;
        l.Dock = DockStyle.Fill;
        l.TextAlign = ContentAlignment.MiddleLeft;
        l.Font = Theme.Bold;
        return l;
    }

    Dictionary<string, object> Backend
    {
        get { return cbType.SelectedItem == null ? null : Backends.Get(((ExampleItem)cbType.SelectedItem).Value); }
    }

    string Provider
    {
        get { return cbProvider.Visible && cbProvider.SelectedItem != null ? ((ExampleItem)cbProvider.SelectedItem).Value : null; }
    }

    // ------------------------------------------------------------------ editar una existente

    void LoadExisting(string name)
    {
        string o, e;
        Util.Run("config dump", out o, out e, null);
        Dictionary<string, object> all = Util.ParseObject(o);
        object v;
        if (all == null || !all.TryGetValue(name, out v)) return;
        Dictionary<string, object> conf = v as Dictionary<string, object>;
        if (conf == null) return;
        foreach (KeyValuePair<string, object> kv in conf) original[kv.Key] = kv.Value == null ? "" : kv.Value.ToString();
        string type = Util.Str(conf, "type");
        for (int i = 0; i < cbType.Items.Count; i++)
            if (((ExampleItem)cbType.Items[i]).Value == type) { cbType.SelectedIndex = i; break; }
        // si tiene opciones avanzadas cargadas, mostrarlas
        foreach (Dictionary<string, object> opt in Backends.Options(Backend))
            if (Util.Str(opt, "Advanced") == "True" && original.ContainsKey(Util.Str(opt, "Name"))) { chkAdvanced.Checked = true; break; }
    }

    // ------------------------------------------------------------------ armar el formulario

    void FillProviders()
    {
        cbProvider.Items.Clear();
        Dictionary<string, object> provOpt = null;
        foreach (Dictionary<string, object> o in Backends.Options(Backend))
            if (Util.Str(o, "Name") == "provider") { provOpt = o; break; }
        object[] ex = provOpt == null ? null : Backends.Examples(provOpt);
        bool has = ex != null && ex.Length > 0;
        cbProvider.Visible = lblProvider.Visible = has;
        if (!has) return;
        string want = original.ContainsKey("provider") ? original["provider"] : "AWS";
        int sel = 0;
        foreach (object x in ex)
        {
            Dictionary<string, object> d = (Dictionary<string, object>)x;
            ExampleItem it = new ExampleItem { Value = Util.Str(d, "Value"), Help = FirstLine(Util.Str(d, "Help")) };
            cbProvider.Items.Add(it);
            if (it.Value == want) sel = cbProvider.Items.Count - 1;
        }
        cbProvider.SelectedIndex = sel;
    }

    void Remember()
    {
        foreach (KeyValuePair<Dictionary<string, object>, Control> f in fields)
            typed[Util.Str(f.Key, "Name")] = ValueOf(f.Value);
    }

    void Rebuild()
    {
        Dictionary<string, object> b = Backend;
        lblDesc.Text = b == null ? "" : Util.Str(b, "Description") + (DriveSetup.IsDrive(Util.Str(b, "Name"))
            ? L.T("   ·   Se autoriza en el navegador (scope drive.file = solo lo que suba CopyLightRay).")
            : Backends.IsOAuth(b) ? L.T("   ·   Se autoriza en el navegador: al crear se abre una ventana de rclone.") : "");
        scroll.SuspendLayout();
        scroll.Controls.Clear();
        fields.Clear();

        grid = new TableLayoutPanel();
        grid.Dock = DockStyle.Top;
        grid.AutoSize = true;
        grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        grid.ColumnCount = 2;
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.BackColor = Theme.Card;

        string provider = Provider;
        int row = 0, hiddenAdvanced = 0;
        foreach (Dictionary<string, object> opt in Backends.Options(b))
        {
            string name = Util.Str(opt, "Name");
            if (name == "provider" && cbProvider.Visible) continue;
            if (!Backends.AppliesTo(opt, provider)) continue;
            bool adv = Util.Str(opt, "Advanced") == "True";
            if (adv && !chkAdvanced.Checked) { hiddenAdvanced++; continue; }
            if (name == "token") continue; // lo completa el navegador

            Label l = new Label();
            bool req = Util.Str(opt, "Required") == "True";
            l.Text = Human(name) + (req ? "  *" : "");
            l.ForeColor = req ? Theme.Red : Theme.Text;
            l.Font = adv ? Theme.Normal : Theme.Bold;
            l.AutoSize = false;
            l.Dock = DockStyle.Fill;
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.Margin = new Padding(0, 6, 8, 0);
            tip.SetToolTip(l, name);
            grid.Controls.Add(l, 0, row);

            Control ed = MakeEditor(opt, provider);
            grid.Controls.Add(ed, 1, row);
            fields.Add(new KeyValuePair<Dictionary<string, object>, Control>(opt, ed));
            row++;

            string help = Util.Str(opt, "Help");
            Label h = new Label();
            h.Text = FirstLine(help);
            h.ForeColor = Theme.Muted;
            h.Font = Theme.Small;
            h.AutoSize = true;
            h.MaximumSize = new Size(560, 0);
            h.Margin = new Padding(0, 0, 0, 8);
            tip.SetToolTip(h, help);
            tip.SetToolTip(ed, help);
            grid.Controls.Add(h, 1, row);
            row++;
        }
        if (hiddenAdvanced > 0) chkAdvanced.Text = L.T("Mostrar también las ") + hiddenAdvanced + L.T(" opciones avanzadas");
        else if (!chkAdvanced.Checked) chkAdvanced.Text = L.T("Mostrar también las opciones avanzadas");
        grid.RowCount = row;
        Util.Fit(grid);
        scroll.Controls.Add(grid);
        scroll.ResumeLayout();
        lblStatus.ForeColor = Theme.Muted;
        lblStatus.Text = L.T("Los campos vacíos usan el valor por defecto de rclone.   * = obligatorio");
    }

    Control MakeEditor(Dictionary<string, object> opt, string provider)
    {
        string name = Util.Str(opt, "Name");
        string type = Util.Str(opt, "Type");
        string def = Util.Str(opt, "DefaultStr");
        bool req = Util.Str(opt, "Required") == "True";
        string current = typed.ContainsKey(name) ? typed[name] : original.ContainsKey(name) && Util.Str(opt, "IsPassword") != "True" ? original[name] : "";

        if (type == "bool")
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.Dock = DockStyle.Fill;
            c.Items.Add(L.T("Por defecto (") + (def == "true" ? L.T("sí") : "no") + ")");
            c.Items.Add(L.T("Sí"));
            c.Items.Add(L.T("No"));
            c.SelectedIndex = current == "true" ? 1 : current == "false" ? 2 : 0;
            c.Margin = new Padding(0, 3, 0, 0);
            return c;
        }
        if (Util.Str(opt, "IsPassword") == "True")
        {
            TextBox t = new TextBox();
            t.UseSystemPasswordChar = true;
            t.Dock = DockStyle.Fill;
            t.Text = current;
            t.Margin = new Padding(0, 3, 0, 0);
            Cue(t, editing && original.ContainsKey(name) ? L.T("(guardada: vacío = no cambiarla)") : L.T("vacío = sin contraseña"));
            return t;
        }
        List<ExampleItem> ex = new List<ExampleItem>();
        object[] arr = Backends.Examples(opt);
        if (arr != null)
            foreach (object x in arr)
            {
                Dictionary<string, object> d = (Dictionary<string, object>)x;
                if (Backends.AppliesTo(d, provider))
                    ex.Add(new ExampleItem { Value = Util.Str(d, "Value"), Help = FirstLine(Util.Str(d, "Help")) });
            }
        if (ex.Count > 0)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDown;
            c.Dock = DockStyle.Fill;
            c.MaxDropDownItems = 16;
            c.Margin = new Padding(0, 3, 0, 0);
            foreach (ExampleItem it in ex) c.Items.Add(it);
            c.Text = current;
            // al elegir de la lista queda solo el valor, sin la explicación
            c.SelectionChangeCommitted += delegate
            {
                ExampleItem it = c.SelectedItem as ExampleItem;
                if (it != null) BeginInvoke((Action)delegate { c.Text = it.Value; });
            };
            string cue = req ? L.T("obligatorio") : def == "" ? L.T("vacío = por defecto") : L.T("por defecto: ") + def;
            c.HandleCreated += delegate { Cue(c, cue); };
            return c;
        }
        TextBox tb = new TextBox();
        tb.Dock = DockStyle.Fill;
        tb.Text = current;
        tb.Margin = new Padding(0, 3, 0, 0);
        string tcue = req ? L.T("obligatorio") : def == "" ? L.T("vacío = por defecto") : L.T("por defecto: ") + def;
        tb.HandleCreated += delegate { Cue(tb, tcue); };
        return tb;
    }

    void Cue(Control c, string text)
    {
        IntPtr h = c.Handle;
        if (c is ComboBox)
        {
            // el texto de ayuda va en el cuadro de edición interno del combo
            SendMessage(h, 0x1703, IntPtr.Zero, text); // CB_SETCUEBANNER
            return;
        }
        SendMessage(h, 0x1501, (IntPtr)1, text); // EM_SETCUEBANNER
    }

    static string ValueOf(Control c)
    {
        ComboBox cb = c as ComboBox;
        if (cb != null && cb.DropDownStyle == ComboBoxStyle.DropDownList)
            return cb.SelectedIndex == 1 ? "true" : cb.SelectedIndex == 2 ? "false" : "";
        if (cb != null)
        {
            ExampleItem it = cb.SelectedItem as ExampleItem;
            if (it != null && cb.Text == it.ToString()) return it.Value;
            return cb.Text.Trim();
        }
        return c.Text.Trim();
    }

    static string FirstLine(string s)
    {
        s = s.Replace("\r", "");
        int i = s.IndexOf("\n\n");
        if (i > 0) s = s.Substring(0, i);
        s = s.Replace("\n", " ").Trim();
        return s.Length > 160 ? s.Substring(0, 157) + "..." : s;
    }

    // "no_check_certificate" -> "No check certificate"
    static string Human(string name)
    {
        string s = name.Replace('_', ' ');
        return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }

    // ------------------------------------------------------------------ guardar

    void Save()
    {
        string name = tbName.Text.Trim();
        if (!Regex.IsMatch(name, "^[A-Za-z0-9_][A-Za-z0-9_.\\-]*$"))
        {
            Status(Kind.Error, L.T("Nombre inválido: usá letras, números, guion, punto o guion bajo (sin espacios)."));
            return;
        }
        Dictionary<string, object> b = Backend;
        if (b == null) return;
        string type = Util.Str(b, "Name");
        if (!editing)
        {
            string o0, e0;
            Util.Run("listremotes", out o0, out e0, null);
            if (o0.Split('\n').Any(l => l.Trim() == name + ":")) { Status(Kind.Error, L.T("Ya existe una conexión '") + name + "'."); return; }
        }

        List<string> kv = new List<string>();
        bool hasPass = false;
        if (Provider != null) { kv.Add("provider"); kv.Add(Provider); }
        foreach (KeyValuePair<Dictionary<string, object>, Control> f in fields)
        {
            string key = Util.Str(f.Key, "Name");
            string val = ValueOf(f.Value);
            bool isPass = Util.Str(f.Key, "IsPassword") == "True";
            if (Util.Str(f.Key, "Required") == "True" && val == "" && !(editing && original.ContainsKey(key)))
            {
                Status(Kind.Error, L.T("Falta completar: ") + Human(key));
                f.Value.Focus();
                return;
            }
            if (editing)
            {
                string was = original.ContainsKey(key) ? original[key] : "";
                if (isPass ? val == "" : val == was) continue; // sin cambios
            }
            else if (val == "") continue; // vacío = default de rclone
            kv.Add(key); kv.Add(val);
            if (isPass) hasPass = true;
        }
        // El FTP de rclone falla si no hay pass ("is it obscured?"): sin contraseña se guarda una vacía ofuscada.
        if (type == "ftp" && !editing && !kv.Contains("pass")) { kv.Add("pass"); kv.Add(""); hasPass = true; }

        List<string> a = new List<string>();
        a.Add("config"); a.Add(editing ? "update" : "create"); a.Add(name);
        if (!editing) a.Add(type);
        a.AddRange(kv);
        if (hasPass) a.Add("--obscure");

        btnSave.Enabled = false;
        Status(Kind.Busy, editing ? L.T("Guardando...") : L.T("Creando la conexión..."));
        bool oauth = Backends.IsOAuth(b) && !editing;
        bool drive = oauth && DriveSetup.IsDrive(type);
        string driveScope = DriveSetup.ScopeAll, ownId = null, ownSecret = null;
        bool hasScope = false;
        for (int i = 0; i + 1 < kv.Count; i += 2)
        {
            if (kv[i] == "scope" && kv[i + 1] != "") { driveScope = kv[i + 1]; hasScope = true; }
            if (kv[i] == "client_id") ownId = kv[i + 1];
            if (kv[i] == "client_secret") ownSecret = kv[i + 1];
        }
        if (drive) Status(Kind.Busy, L.T("Se abrió el navegador: elegí tu cuenta de Google y tocá «Permitir». Después volvé a esta ventana."));
        Task.Factory.StartNew(delegate
        {
            int code; string o, e = "";
            if (drive)
            {
                // Google Drive: el navegador y nada más (sin la consola de rclone)
                string err;
                string token = DriveSetup.Authorize(driveScope, ownId, ownSecret, null, out err);
                if (token == null)
                {
                    Ui(delegate { btnSave.Enabled = true; Status(Kind.Error, L.T("No se completó el permiso de Google: ") + err); });
                    return;
                }
                if (!hasScope) { a.Add("scope"); a.Add(driveScope); }
                // el token sale del permiso de CopyLightRay: la conexión tiene que usar el mismo para renovarlo
                if (string.IsNullOrEmpty(ownId) && DriveSetup.HasOwnClient)
                {
                    a.Add("client_id"); a.Add(GoogleClient.Id);
                    a.Add("client_secret"); a.Add(GoogleClient.Secret);
                }
                a.Add("token"); a.Add(token);
                a.Add("--non-interactive");
                code = Util.Run(ConsoleMenu.JoinArgs(a), out o, out e, null);
            }
            else if (oauth)
            {
                // necesita el navegador: se hace en una ventana de rclone visible
                ProcessStartInfo psi = new ProcessStartInfo(ConsoleMenu.rclone, ConsoleMenu.JoinArgs(a));
                psi.UseShellExecute = true;
                using (Process p = Process.Start(psi)) { p.WaitForExit(); code = p.ExitCode; }
            }
            else
            {
                a.Add("--non-interactive");
                code = Util.Run(ConsoleMenu.JoinArgs(a), out o, out e, null);
            }
            if (code != 0)
            {
                Ui(delegate { btnSave.Enabled = true; Status(Kind.Error, L.T("rclone no pudo guardar la conexión: ") + ConsoleMenu.LastErrorLine(e)); });
                return;
            }
            CreatedName = name;
            Ui(delegate { Status(Kind.Busy, L.T("Guardada. Probando la conexión...")); });
            int t = Util.Run("lsjson --stat " + ConsoleMenu.Quote(name + ":") + Util.Timeouts, out o, out e, null);
            Ui(delegate
            {
                btnSave.Enabled = true;
                btnSave.Text = L.T("Guardar y probar");
                if (t == 0) Status(Kind.Ok, L.T("Conexión '") + name + L.T(":' guardada y funcionando."));
                else Status(Kind.Warn, L.T("Guardada, pero la prueba falló: ") + ConsoleMenu.ExplainError(e, name));
                if (editing) return;
                if (t != 0 && !Quiet)
                    MessageBox.Show(this, L.T("La conexión '") + name + L.T(":' se guardó, pero la prueba falló:\n\n") + ConsoleMenu.ExplainError(e, name) +
                        L.T("\n\nPodés corregirla con Conexiones > Editar."), L.T("Conexión guardada"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.OK;
            });
        });
    }

    // ------------------------------------------------------------------ pruebas automáticas (solo -Test)

    public string StatusText
    {
        get
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(lblStatus.Text + "\n");
            foreach (KeyValuePair<Dictionary<string, object>, Control> f in fields)
                sb.AppendLine(Util.Str(f.Key, "Name") + "  " + f.Value.GetType().Name + "  " + f.Value.Bounds + "  visible=" + f.Value.Visible);
            return sb.ToString();
        }
    }

    public void TestSetup(string type, bool advanced, string provider)
    {
        for (int i = 0; i < cbType.Items.Count; i++)
            if (((ExampleItem)cbType.Items[i]).Value == type) { cbType.SelectedIndex = i; break; }
        if (provider != null)
            for (int i = 0; i < cbProvider.Items.Count; i++)
                if (((ExampleItem)cbProvider.Items[i]).Value == provider) { cbProvider.SelectedIndex = i; break; }
        chkAdvanced.Checked = advanced;
    }

    // "host=1.2.3.4;user=pepe"
    public void TestFill(string spec)
    {
        if (!editing && spec.StartsWith("name=")) { tbName.Text = spec.Substring(5).Split(';')[0]; }
        foreach (string pair in spec.Split(';'))
        {
            int eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            string k = pair.Substring(0, eq), v = pair.Substring(eq + 1);
            foreach (KeyValuePair<Dictionary<string, object>, Control> f in fields)
                if (Util.Str(f.Key, "Name") == k)
                {
                    ComboBox cb = f.Value as ComboBox;
                    if (cb != null && cb.DropDownStyle == ComboBoxStyle.DropDownList) cb.SelectedIndex = v == "true" ? 1 : v == "false" ? 2 : 0;
                    else f.Value.Text = v;
                }
        }
    }

    public void TestSave()
    {
        Quiet = true;
        Save();
    }

    void Ui(Action a)
    {
        try { BeginInvoke(a); } catch (InvalidOperationException) { }
    }

    void Status(Kind k, string text)
    {
        lblStatus.ForeColor = k == Kind.Error ? Theme.Red : k == Kind.Ok ? Theme.Green : k == Kind.Warn ? Theme.Amber : Theme.Blue;
        lblStatus.Text = text;
        tip.SetToolTip(lblStatus, text);
    }
}
