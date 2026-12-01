// Tarjeta de ORIGEN o DESTINO: elegir ubicación y ruta, y chequear unidad, carpeta, permisos y espacio.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

class LocItem
{
    public string Name; // "" = esta PC
    public string Type;
    public override string ToString()
    {
        if (Name == "+") return L.T("+  Crear una conexión nueva...");
        if (Name == "+drive") return L.T("+  Google Drive...");
        if (Type == "drive") return Name + ":   (Google Drive)";
        if (Discovery.IsDiscoveryRemote(Name)) return Name + ":   (" + L.T("otra PC · Discovery") + ")";
        return Name == "" ? L.T("Esta PC (disco, USB, red)") : Name + ":   (" + Type + ")";
    }
}

class LocationPanel : CardPanel
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

    public readonly bool IsSource;
    public event EventHandler PathChanged;   // para refrescar el comando
    public event EventHandler ChecksChanged; // para refrescar espacio y botón Iniciar
    public event EventHandler NewRemoteRequested;
    public event EventHandler NewDriveRequested;
    int lastIndex;

    ComboBox cbLoc;
    TextBox tbPath;
    Button btnBrowse;
    StatusLine[] lines = new StatusLine[4];
    LinkLabel action;
    Label hint;
    TableLayoutPanel grid;
    ToolTip help;
    Action actionHandler;
    Timer debounce;
    int gen;
    readonly List<Process> procs = new List<Process>();

    public long SizeBytes = -1;  // origen
    public long FreeBytes = -1;  // destino
    public bool IsFile;
    long need = -1;

    public LocationPanel(bool isSource)
    {
        IsSource = isSource;
        Dock = DockStyle.Fill;
        Margin = new Padding(0);

        TableLayoutPanel t = new TableLayoutPanel();
        t.Dock = DockStyle.Fill;
        t.BackColor = Theme.Card;
        t.ColumnCount = 3;
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
        t.RowCount = 4;
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        Label title = new Label();
        title.Text = isSource ? L.T("ORIGEN") : L.T("DESTINO");
        title.Font = Theme.Big;
        title.ForeColor = isSource ? Theme.Blue : Theme.Green;
        title.AutoSize = true;
        title.Margin = new Padding(0, 0, 0, 0);
        t.Controls.Add(title, 0, 0);

        // a la derecha del título: la ayuda, o la acción sugerida cuando hay una
        FlowLayoutPanel top = new FlowLayoutPanel();
        top.Dock = DockStyle.Fill;
        top.Margin = new Padding(0);
        top.WrapContents = false;
        top.BackColor = Theme.Card;
        hint = new Label();
        hint.Text = isSource ? L.T("De dónde salen los archivos") : L.T("A dónde van los archivos");
        hint.Font = Theme.Small;
        hint.ForeColor = Theme.Muted;
        hint.AutoSize = true;
        hint.Margin = new Padding(0, 6, 0, 0);
        top.Controls.Add(hint);
        t.Controls.Add(top, 1, 0);
        t.SetColumnSpan(top, 2);

        cbLoc = new ComboBox();
        cbLoc.DropDownStyle = ComboBoxStyle.DropDownList;
        cbLoc.Dock = DockStyle.Fill;
        cbLoc.Font = Theme.Normal;
        cbLoc.Margin = new Padding(0, 4, 8, 0);
        cbLoc.SelectedIndexChanged += delegate
        {
            if (Loc != null && (Loc.Name == "+" || Loc.Name == "+drive"))
            {
                // vuelve a lo que estaba y pide crear la conexión
                bool drive = Loc.Name == "+drive";
                cbLoc.SelectedIndex = lastIndex;
                EventHandler h = drive ? NewDriveRequested : NewRemoteRequested;
                if (h != null) BeginInvoke((Action)delegate { h(this, EventArgs.Empty); });
                return;
            }
            if (cbLoc.SelectedIndex == lastIndex && tbPath.Text != "") return;
            lastIndex = cbLoc.SelectedIndex;
            tbPath.Text = "";
            OnPathEdited();
        };
        t.Controls.Add(cbLoc, 0, 1);

        tbPath = new TextBox();
        tbPath.Dock = DockStyle.Fill;
        tbPath.Font = Theme.Normal;
        tbPath.Margin = new Padding(0, 4, 8, 0);
        tbPath.AllowDrop = true;
        tbPath.TextChanged += delegate { OnPathEdited(); };
        tbPath.DragEnter += delegate(object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
        tbPath.DragDrop += delegate(object s, DragEventArgs e)
        {
            string[] f = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (f == null || f.Length == 0) return;
            cbLoc.SelectedIndex = 0;
            tbPath.Text = f[0];
        };
        t.Controls.Add(tbPath, 1, 1);

        btnBrowse = new Button();
        btnBrowse.Text = L.T("Examinar...");
        btnBrowse.Dock = DockStyle.Fill;
        btnBrowse.Font = Theme.Normal;
        btnBrowse.Margin = new Padding(0, 3, 0, 0);
        btnBrowse.Click += delegate { Browse(); };
        t.Controls.Add(btnBrowse, 2, 1);

        // chequeos en 2x2:  unidad | carpeta  /  permisos | tamaño o espacio
        grid = new TableLayoutPanel();
        grid.Dock = DockStyle.Fill;
        grid.Margin = new Padding(0, 2, 0, 0);
        grid.BackColor = Theme.Card;
        grid.ColumnCount = 2;
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        grid.RowCount = 2;
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        ToolTip tip = new ToolTip();
        for (int i = 0; i < 4; i++)
        {
            lines[i] = new StatusLine();
            lines[i].Dock = DockStyle.Fill;
            lines[i].Margin = new Padding(0, 0, 6, 0);
            lines[i].BackColor = Theme.Card;
            lines[i].Visible = false;
            StatusLine l = lines[i];
            l.TextChanged += delegate { tip.SetToolTip(l, l.Text); };
            grid.Controls.Add(lines[i], i % 2, i / 2);
        }
        t.Controls.Add(grid, 0, 2);
        t.SetColumnSpan(grid, 3);

        action = new LinkLabel();
        action.AutoSize = true;
        action.Font = Theme.Normal;
        action.Visible = false;
        action.Margin = new Padding(0, 4, 0, 0);
        action.LinkColor = Theme.Blue;
        action.LinkClicked += delegate { if (actionHandler != null) actionHandler(); };
        top.Controls.Add(action);

        // Solo en el destino: copiar la carpeta en sí (como al arrastrarla en Windows) y no solo su contenido.
        chkSub = new CheckBox();
        chkSub.AutoSize = true;
        chkSub.Checked = true;
        chkSub.Visible = false;
        chkSub.Font = Theme.Normal;
        chkSub.Margin = new Padding(0, 3, 0, 0);
        chkSub.CheckedChanged += delegate { if (SubfolderChanged != null) SubfolderChanged(this, EventArgs.Empty); };
        if (!isSource) top.Controls.Add(chkSub);

        help = new ToolTip { AutoPopDelay = 20000, InitialDelay = 350 };
        help.SetToolTip(cbLoc, isSource
            ? L.T("Dónde están los archivos: esta PC (disco, USB, red)\no una conexión (FTP, S3, celular...). Al final: crear una nueva.")
            : L.T("Dónde se guardan: esta PC (disco, USB, red)\no una conexión (FTP, S3, celular...). Al final: crear una nueva."));
        help.SetToolTip(tbPath, isSource
            ? L.T("Carpeta o archivo de origen. Podés escribirla,\npegarla o arrastrarla desde el Explorador.")
            : L.T("Carpeta de destino. Si no existe, se crea.\nPodés escribirla, pegarla o arrastrarla."));
        help.SetToolTip(btnBrowse, isSource ? L.T("Elegir una carpeta o un solo archivo.") : L.T("Elegir la carpeta de destino."));
        help.SetToolTip(title, isSource ? L.T("De dónde salen los archivos.") : L.T("A dónde van los archivos."));
        help.SetToolTip(action, L.T("Acción sugerida para esta ubicación."));
        Controls.Add(t);

        debounce = new Timer();
        debounce.Interval = 700;
        debounce.Tick += delegate { debounce.Stop(); RunChecks(); };

        HandleCreated += delegate
        {
            SendMessage(tbPath.Handle, 0x1501, (IntPtr)1, isSource
                ? L.T("ej: D:\\Fotos   o arrastrá acá una carpeta o archivo")
                : L.T("ej: E:\\Backup\\Fotos   o arrastrá acá una carpeta"));
        };
    }

    // ------------------------------------------------------------------ datos

    public void SetRemotes(List<LocItem> remotes)
    {
        string keep = cbLoc.SelectedItem == null ? "" : ((LocItem)cbLoc.SelectedItem).Name;
        string keepPath = tbPath.Text;
        cbLoc.Items.Clear();
        LocItem pc = new LocItem(); pc.Name = ""; pc.Type = "local";
        cbLoc.Items.Add(pc);
        int sel = 0;
        foreach (LocItem r in remotes)
        {
            cbLoc.Items.Add(r);
            if (r.Name == keep) sel = cbLoc.Items.Count - 1;
        }
        LocItem drive = new LocItem(); drive.Name = "+drive"; drive.Type = "";
        cbLoc.Items.Add(drive);
        LocItem add = new LocItem(); add.Name = "+"; add.Type = "";
        cbLoc.Items.Add(add);
        lastIndex = -1;
        cbLoc.SelectedIndex = sel;
        tbPath.Text = keepPath;
    }

    LocItem Loc { get { return (LocItem)cbLoc.SelectedItem; } }
    public bool IsRemote { get { return Loc != null && Loc.Name != ""; } }
    public string RemoteName { get { return IsRemote ? Loc.Name : ""; } }
    public string PathText { get { return tbPath.Text.Trim().Trim('"'); } }

    public void SetLocation(string remote, string path)
    {
        for (int i = 0; i < cbLoc.Items.Count; i++)
            if (((LocItem)cbLoc.Items[i]).Name == remote) { cbLoc.SelectedIndex = i; break; }
        tbPath.Text = path;
    }

    // Ruta como la entiende rclone: D:\x  o  FZ:carpeta
    public string RclonePath
    {
        get
        {
            if (!IsRemote) return PathText;
            return Loc.Name + ":" + PathText;
        }
    }

    public string Display
    {
        get
        {
            if (IsRemote) return Loc.Name + ":" + (PathText == "" ? L.T("  (raíz)") : PathText);
            return PathText == "" ? L.T("(sin elegir)") : PathText;
        }
    }

    public bool IsEmpty { get { return !IsRemote && PathText == ""; } }

    // Lo peor de los chequeos hechos.
    public Kind Worst
    {
        get
        {
            if (IsEmpty) return Kind.Error;
            Kind w = Kind.Ok;
            foreach (StatusLine l in lines)
            {
                if (!l.Visible) continue;
                if (l.Kind == Kind.Error) return Kind.Error;
                if (l.Kind == Kind.Busy) w = Kind.Busy;
                else if (l.Kind == Kind.Warn && w != Kind.Busy) w = Kind.Warn;
            }
            return w;
        }
    }

    public string FirstProblem
    {
        get
        {
            if (IsEmpty) return L.T("Falta elegir el ") + (IsSource ? L.T("origen") : L.T("destino")) + ".";
            foreach (StatusLine l in lines)
                if (l.Visible && (l.Kind == Kind.Error || l.Kind == Kind.Warn)) return l.Text;
            return "";
        }
    }

    // El destino muestra si el tamaño del origen entra en el espacio libre.
    public void ShowNeed(long bytes)
    {
        need = bytes;
        UpdateSpaceLine();
    }

    void UpdateSpaceLine()
    {
        if (IsSource || IsEmpty) return;
        // si la unidad o la conexión fallaron, no hay espacio que mostrar
        for (int i = 0; i < 3; i++) if (lines[i].Visible && lines[i].Kind == Kind.Error) return;
        if (lines[3].Kind == Kind.Busy && FreeBytes < 0) return;
        if (FreeBytes < 0)
        {
            if (IsRemote) lines[3].Set(Kind.Info, L.T("Espacio libre: el servidor no lo informa"));
            Relayout();
            return;
        }
        string free = L.T("Libres ") + Util.Bytes(FreeBytes);
        if (need < 0) lines[3].Set(Kind.Info, free);
        else if (need <= FreeBytes) lines[3].Set(Kind.Ok, L.T("Espacio OK: ") + Util.Bytes(need) + L.T(" de ") + Util.Bytes(FreeBytes) + L.T(" libres"));
        else lines[3].Set(Kind.Warn, L.T("Espacio: NO alcanza (necesita ") + Util.Bytes(need) + L.T(", hay ") + Util.Bytes(FreeBytes) + ")");
        Relayout();
        FireChecks();
    }

    // ------------------------------------------------------------------ examinar

    void Browse()
    {
        if (IsRemote)
        {
            using (RemoteBrowser rb = new RemoteBrowser(Loc.Name, PathText))
                if (rb.ShowDialog(FindForm()) == DialogResult.OK) tbPath.Text = rb.SelectedPath;
            return;
        }
        if (IsSource)
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Font = Theme.Normal;
            m.Items.Add(L.T("Elegir una carpeta..."), null, delegate { PickFolder(); });
            m.Items.Add(L.T("Elegir un solo archivo..."), null, delegate { PickFile(); });
            m.Show(btnBrowse, new Point(0, btnBrowse.Height));
        }
        else PickFolder();
    }

    void PickFolder()
    {
        using (FolderBrowserDialog d = new FolderBrowserDialog())
        {
            d.Description = IsSource ? L.T("Elegí la carpeta de ORIGEN") : L.T("Elegí la carpeta de DESTINO");
            d.ShowNewFolderButton = !IsSource;
            if (Directory.Exists(PathText)) d.SelectedPath = PathText;
            if (d.ShowDialog(FindForm()) == DialogResult.OK) tbPath.Text = d.SelectedPath;
        }
    }

    void PickFile()
    {
        using (OpenFileDialog d = new OpenFileDialog())
        {
            d.Title = L.T("Elegí el archivo de ORIGEN");
            d.CheckFileExists = true;
            if (d.ShowDialog(FindForm()) == DialogResult.OK) tbPath.Text = d.FileName;
        }
    }

    // ------------------------------------------------------------------ chequeos

    CheckBox chkSub;
    public event EventHandler SubfolderChanged;
    string subName;

    // name = nombre de la carpeta de origen; null = no aplica (origen es un archivo o una raíz)
    public void SetSubfolder(string name)
    {
        if (name == subName) return;
        subName = name;
        chkSub.Visible = name != null;
        if (name != null)
        {
            chkSub.Text = L.T("Crear la carpeta \u00AB") + name + L.T("\u00BB adentro");
            help.SetToolTip(chkSub, L.T("Activado: los archivos quedan en DESTINO\\") + name + L.T("\\ (como al arrastrar la carpeta en Windows).\n") +
                L.T("Desactivado: el contenido de ") + name + L.T(" va suelto, directo al destino."));
        }
        UpdateHint();
    }

    public bool UseSubfolder
    {
        get { return chkSub.Visible && chkSub.Checked; }
        set { chkSub.Checked = value; }
    }

    // a la derecha del título va una sola cosa: acción sugerida, aviso de unidad de red, la casilla, o la ayuda
    void UpdateHint()
    {
        hint.Visible = !action.Visible && (mappedNote != null || chkSub == null || !chkSub.Visible);
    }

    string mappedNote; // "M: → \\SERVIDOR\D" cuando se convirtió una unidad mapeada

    void OnPathEdited()
    {
        if (cbLoc.SelectedItem == null) return;
        if (!IsRemote && PathText != "")
        {
            string unc, resolved = ConsoleMenu.ResolveMapped(PathText, out unc);
            if (unc != null)
            {
                // se cambia sola; el cambio de texto vuelve a entrar acá ya con la ruta de red
                mappedNote = char.ToUpperInvariant(PathText[0]) + ":  \u279C  " + unc + L.T("  (unidad de red)");
                tbPath.Text = resolved;
                tbPath.SelectionStart = tbPath.TextLength;
                return;
            }
        }
        gen++;
        KillProcs();
        SizeBytes = -1; FreeBytes = -1; IsFile = false;
        ShowAction(null, null);
        foreach (StatusLine l in lines) l.Set(Kind.Info, null);
        if (!IsEmpty) lines[0].Set(Kind.Busy, L.T("Revisando..."));
        Relayout();
        // el aviso de la conversión queda mientras la ruta siga empezando con esa ruta de red
        if (mappedNote != null && !PathText.StartsWith("\\\\")) mappedNote = null;
        hint.Text = mappedNote ?? (IsSource ? L.T("De dónde salen los archivos") : L.T("A dónde van los archivos"));
        hint.ForeColor = mappedNote != null ? Theme.Amber : Theme.Muted;
        UpdateHint();
        help.SetToolTip(hint, mappedNote != null
            ? L.T("Esa letra es una unidad de red mapeada. Como el programa corre como administrador,\nWindows no se la muestra: por eso se usa la ruta de red equivalente, que es la misma carpeta.")
            : (IsSource ? L.T("De dónde salen los archivos.") : L.T("A dónde van los archivos.")));
        if (PathChanged != null) PathChanged(this, EventArgs.Empty);
        FireChecks();
        debounce.Stop();
        debounce.Start();
    }

    public void Recheck()
    {
        OnPathEdited();
    }

    // Al iniciar una copia: cortar todo lo que esté consultando el servidor, para no competir por conexiones.
    public void CancelChecks()
    {
        gen++;
        debounce.Stop();
        KillProcs();
        foreach (StatusLine l in lines)
            if (l.Visible && l.Kind == Kind.Busy) l.Set(Kind.Info, L.T("Chequeo cortado al iniciar"));
        if (action.Visible && action.Text == L.T("Calcular tamaño")) ShowAction(null, null);
    }

    public string RemoteType { get { return IsRemote ? Loc.Type : "local"; } }

    void FireChecks()
    {
        if (ChecksChanged != null) ChecksChanged(this, EventArgs.Empty);
    }

    void KillProcs()
    {
        lock (procs)
        {
            foreach (Process p in procs) { try { if (!p.HasExited) p.Kill(); } catch { } }
            procs.Clear();
        }
    }

    // Resultado desde el hilo de chequeo: solo se aplica si la ruta no cambió mientras tanto.
    void Post(int g, int line, Kind k, string text)
    {
        if (IsDisposed) return;
        try
        {
            BeginInvoke((Action)delegate
            {
                if (g != gen) return;
                lines[line].Set(k, text);
                Relayout();
                if (!IsSource && line == 3 && k != Kind.Busy) UpdateSpaceLine();
                FireChecks();
            });
        }
        catch (InvalidOperationException) { }
    }

    void PostUi(int g, Action a)
    {
        try { BeginInvoke((Action)delegate { if (g == gen) a(); }); } catch (InvalidOperationException) { }
    }

    int RunTracked(string cmd, out string output, out string errors)
    {
        return Util.Run(cmd, out output, out errors, delegate(Process p) { lock (procs) procs.Add(p); });
    }

    void ShowAction(string text, Action handler)
    {
        actionHandler = handler;
        action.Text = text ?? "";
        action.Visible = text != null;
        UpdateHint();
        if (text == null) return;
        help.SetToolTip(action, text.StartsWith(L.T("Calcular")) ? L.T("Recorre la carpeta remota para saber cuánto ocupa.\nPuede tardar con muchos archivos (usa una sola conexión).")
            : text.StartsWith(L.T("Probar escritura")) ? L.T("Crea y borra un archivo de prueba en el destino\npara confirmar que se puede escribir.")
            : text.StartsWith(L.T("Usar la ruta de red")) ? L.T("Las unidades de red mapeadas no se ven como administrador:\nusa la ruta \\\\servidor\\carpeta equivalente.")
            : L.T("Acción sugerida para esta ubicación."));
    }

    // Si la línea de la derecha no se usa (porque la de la izquierda falló), la izquierda ocupa todo el ancho.
    void Relayout()
    {
        for (int r = 0; r < 2; r++)
            grid.SetColumnSpan(lines[r * 2], lines[r * 2 + 1].Visible ? 1 : 2);
    }

    void RunChecks()
    {
        if (IsEmpty) { FireChecks(); return; }
        int g = gen;
        bool remote = IsRemote;
        string path = PathText;
        string name = RemoteName;
        string type = remote ? Loc.Type : "local";
        if (remote) Task.Factory.StartNew(delegate { CheckRemote(g, name, type, path); });
        else Task.Factory.StartNew(delegate { CheckLocal(g, path); });
    }

    void CheckLocal(int g, string path)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch { Post(g, 0, Kind.Error, L.T("La ruta no es válida")); return; }
        string root = Path.GetPathRoot(full);

        // 1) unidad
        long free;
        Kind k; string t = DescribeDrive(full, root, out free, out k);
        Post(g, 0, k, t);
        if (k == Kind.Error)
        {
            string unc = MappedDrive(root);
            if (unc != null)
                PostUi(g, delegate
                {
                    ShowAction(L.T("Usar la ruta de red ") + unc, delegate { tbPath.Text = unc + full.Substring(2); });
                });
            return;
        }

        bool isDir = Directory.Exists(full), isFile = File.Exists(full);
        if (IsSource)
        {
            // 2) existe
            if (!isDir && !isFile) { Post(g, 1, Kind.Error, L.T("No existe: ") + full); return; }
            if (isFile)
            {
                long len = new FileInfo(full).Length;
                PostUi(g, delegate { IsFile = true; SizeBytes = len; FireChecks(); });
                Post(g, 1, Kind.Ok, L.T("Archivo encontrado (") + Util.Bytes(len) + ")");
                Post(g, 2, CanRead(full, true) ? Kind.Ok : Kind.Error, CanRead(full, true) ? L.T("Permiso de lectura: OK") : L.T("Sin permiso de lectura sobre el archivo"));
                Post(g, 3, Kind.Ok, L.T("Tamaño: ") + Util.Bytes(len) + L.T(" en 1 archivo"));
                return;
            }
            Post(g, 1, Kind.Ok, L.T("Carpeta encontrada"));
            // 3) lectura
            if (!CanRead(full, false)) { Post(g, 2, Kind.Error, L.T("Sin permiso de lectura sobre la carpeta")); return; }
            Post(g, 2, Kind.Ok, L.T("Permiso de lectura: OK"));
            // 4) tamaño
            ComputeSize(g, full);
        }
        else
        {
            PostUi(g, delegate { FreeBytes = free; });
            if (isFile) { Post(g, 1, Kind.Error, L.T("El destino tiene que ser una carpeta, no un archivo")); return; }
            string probe = full;
            if (isDir)
            {
                int n = 0;
                try { foreach (string e in Directory.EnumerateFileSystemEntries(full)) { n++; if (n > 999) break; } } catch { }
                Post(g, 1, Kind.Ok, n == 0 ? L.T("Carpeta existente (vacía)") : L.T("Carpeta existente (") + (n > 999 ? L.T("más de 1000") : n.ToString()) + (n == 1 ? L.T(" elemento)") : L.T(" elementos)")));
            }
            else
            {
                while (probe != null && !Directory.Exists(probe)) probe = Path.GetDirectoryName(probe);
                if (probe == null) { Post(g, 1, Kind.Error, L.T("No se puede crear la carpeta en esa ubicación")); return; }
                Post(g, 1, Kind.Info, L.T("No existe: se va a crear"));
            }
            // 3) escritura: archivo temporal que se borra solo
            string err = CanWrite(probe);
            if (err == null) Post(g, 2, Kind.Ok, L.T("Permiso de escritura: OK"));
            else Post(g, 2, Kind.Error, L.T("Sin permiso de escritura: ") + err);
            Post(g, 3, Kind.Info, L.T("Libres ") + Util.Bytes(free));
        }
    }

    void ComputeSize(int g, string target)
    {
        ComputeSize(g, target, "");
    }

    void ComputeSize(int g, string target, string extra)
    {
        Post(g, 3, Kind.Busy, L.T("Calculando cuánto ocupa..."));
        string o, e;
        int code = RunTracked("size " + ConsoleMenu.Quote(target) + " --json" + extra + Util.Timeouts, out o, out e);
        if (code != 0) { Post(g, 3, Kind.Warn, L.T("No se pudo calcular el tamaño")); return; }
        Dictionary<string, object> d = Util.ParseObject(o);
        long bytes = (long)Util.Num(d, "bytes");
        long count = (long)Util.Num(d, "count");
        PostUi(g, delegate { SizeBytes = bytes; FireChecks(); });
        Post(g, 3, Kind.Ok, L.T("Tamaño: ") + Util.Bytes(bytes) + L.T(" en ") + count.ToString("N0") + L.T(" archivos"));
    }

    void CheckRemote(int g, string name, string type, string path)
    {
        string target = name + ":" + path;
        Post(g, 0, Kind.Busy, L.T("Conectando con ") + name + ": (" + type + ")...");
        string o, e;
        int code = RunTracked("lsjson --stat " + ConsoleMenu.Quote(target) + Util.Timeouts, out o, out e);
        string le = e.ToLowerInvariant();
        bool missing = code != 0 && (le.Contains("not found") || le.Contains("doesn't exist") || le.Contains("no such file"));
        if (code != 0 && !missing)
        {
            Post(g, 0, Kind.Error, L.T("Conexión ") + name + L.T(": falla. ") + ConsoleMenu.ExplainError(e, name));
            return;
        }
        Post(g, 0, Kind.Ok, L.T("Conexión ") + name + ": (" + type + ") OK");
        Dictionary<string, object> st = Util.ParseObject(o);
        bool isDir = st == null || Util.Str(st, "IsDir") != "False";

        if (IsSource)
        {
            if (missing) { Post(g, 1, Kind.Error, L.T("No existe en ") + name + ": " + (path == "" ? L.T("(raíz)") : path)); return; }
            if (!isDir)
            {
                long len = (long)Util.Num(st, "Size");
                PostUi(g, delegate { IsFile = true; SizeBytes = len; FireChecks(); });
                Post(g, 1, Kind.Ok, L.T("Archivo encontrado (") + Util.Bytes(len) + ")");
                Post(g, 2, Kind.Ok, L.T("Permiso de lectura: OK"));
                Post(g, 3, Kind.Ok, L.T("Tamaño: ") + Util.Bytes(len) + L.T(" en 1 archivo"));
                return;
            }
            Post(g, 1, Kind.Ok, L.T("Carpeta encontrada"));
            Post(g, 2, Kind.Ok, L.T("Permiso de lectura: OK"));
            // En un servidor remoto medir el tamaño es recorrer TODO (y en FTP ocupa conexiones que la copia
            // necesita: un celular con pocas conexiones deja de responder). Solo si el usuario lo pide.
            Post(g, 3, Kind.Info, L.T("Tamaño: sin calcular"));
            PostUi(g, delegate
            {
                ShowAction(L.T("Calcular tamaño"), delegate
                {
                    ShowAction(null, null);
                    Task.Factory.StartNew(delegate { ComputeSize(g, target, " --checkers 1"); });
                });
            });
        }
        else
        {
            if (missing) Post(g, 1, Kind.Info, L.T("No existe: se va a crear al copiar"));
            else if (!isDir) { Post(g, 1, Kind.Error, L.T("El destino tiene que ser una carpeta, no un archivo")); return; }
            else Post(g, 1, Kind.Ok, L.T("Carpeta existente"));
            Post(g, 2, Kind.Info, L.T("Escritura: sin probar"));
            PostUi(g, delegate { ShowAction(L.T("Probar escritura"), delegate { TestRemoteWrite(g, target); }); });
            // espacio libre, si el servidor lo informa
            Post(g, 3, Kind.Busy, L.T("Consultando espacio libre..."));
            int c2 = RunTracked("about " + ConsoleMenu.Quote(name + ":") + " --json" + Util.Timeouts, out o, out e);
            long free = -1;
            if (c2 == 0) free = (long)Util.Num(Util.ParseObject(o), "free");
            PostUi(g, delegate { FreeBytes = free; lines[3].Set(Kind.Info, ""); UpdateSpaceLine(); });
        }
    }

    void TestRemoteWrite(int g, string target)
    {
        ShowAction(null, null);
        lines[2].Set(Kind.Busy, L.T("Probando escritura..."));
        string file = target.TrimEnd('/') + (target.EndsWith(":") ? "" : "/") + ".rclonemenu-prueba.txt";
        Task.Factory.StartNew(delegate
        {
            string o, e;
            int code = RunTracked("touch " + ConsoleMenu.Quote(file) + Util.Timeouts, out o, out e);
            if (code == 0) RunTracked("deletefile " + ConsoleMenu.Quote(file) + Util.Timeouts, out o, out e);
            if (code == 0) Post(g, 2, Kind.Ok, L.T("Escritura: OK (archivo de prueba creado y borrado)"));
            else Post(g, 2, Kind.Error, L.T("Sin permiso de escritura: ") + ConsoleMenu.ExplainError(e, RemoteName));
        });
    }

    // ------------------------------------------------------------------ disco local

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool GetDiskFreeSpaceEx(string dir, out ulong freeForUser, out ulong total, out ulong totalFree);

    static string DescribeDrive(string full, string root, out long free, out Kind kind)
    {
        free = -1;
        kind = Kind.Ok;
        if (root.StartsWith("\\\\"))
        {
            ulong f, tot, tf;
            if (!Directory.Exists(root) || !GetDiskFreeSpaceEx(root, out f, out tot, out tf))
            {
                kind = Kind.Error;
                return L.T("No se puede acceder a la ruta de red ") + root.TrimEnd('\\');
            }
            free = (long)f;
            return L.T("Red ") + root.TrimEnd('\\') + "  ·  " + Util.Bytes(f) + L.T(" libres de ") + Util.Bytes(tot);
        }
        DriveInfo d;
        try { d = new DriveInfo(root); }
        catch { kind = Kind.Error; return L.T("Unidad no válida: ") + root; }
        string letter = root.TrimEnd('\\');
        if (!d.IsReady)
        {
            kind = Kind.Error;
            if (MappedDrive(root) != null) return L.T("La unidad ") + letter + L.T(" es de red mapeada y en modo administrador no se ve");
            return d.DriveType == DriveType.NoRootDirectory ? L.T("No hay ninguna unidad ") + letter + L.T(" en esta PC") : L.T("La unidad ") + letter + L.T(" no está lista (¿USB desconectado?)");
        }
        free = d.AvailableFreeSpace;
        string tipo;
        switch (d.DriveType)
        {
            case DriveType.Fixed: tipo = L.T("Disco local"); break;
            case DriveType.Removable: tipo = L.T("Extraíble (USB)"); break;
            case DriveType.Network: tipo = L.T("Unidad de red"); break;
            case DriveType.CDRom: tipo = "CD/DVD"; break;
            default: tipo = L.T("Unidad"); break;
        }
        string label = d.VolumeLabel == "" ? "" : " \"" + d.VolumeLabel + "\"";
        return letter + label + "  " + tipo + " " + d.DriveFormat + "  ·  " + Util.Bytes(d.AvailableFreeSpace) + L.T(" libres de ") + Util.Bytes(d.TotalSize);
    }

    // Las unidades mapeadas viven en HKCU\Network\<letra>, con la ruta \\servidor\recurso.
    static string MappedDrive(string root)
    {
        if (root.Length < 2 || root[1] != ':') return null;
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey("Network\\" + root[0]))
                return k == null ? null : k.GetValue("RemotePath") as string;
        }
        catch { return null; }
    }

    static bool CanRead(string path, bool file)
    {
        try
        {
            if (file) { using (File.OpenRead(path)) { } }
            else { using (IEnumerator<string> e = Directory.EnumerateFileSystemEntries(path).GetEnumerator()) e.MoveNext(); }
            return true;
        }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException) { return false; }
    }

    static string CanWrite(string dir)
    {
        try
        {
            string f = Path.Combine(dir, ".rclonemenu-" + Guid.NewGuid().ToString("N") + ".tmp");
            using (FileStream s = new FileStream(f, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
                s.WriteByte(1);
            return null;
        }
        catch (UnauthorizedAccessException) { return L.T("acceso denegado"); }
        catch (IOException ex) { return ex.Message; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { KillProcs(); debounce.Dispose(); }
        base.Dispose(disposing);
    }
}
