// «Mis tareas»: la memoria del usuario. Tareas guardadas con nombre (origen, destino, operación y opciones) y
// las últimas que se hicieron, para repetirlas con un clic sin configurar todo de nuevo.
// Documentos\CopyLightRay\mis-tareas.json
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

static class MyTasks
{
    public const int MaxRecent = 8, MaxSaved = 40;
    static readonly object gate = new object();

    static string StoreFile { get { return Path.Combine(App.DataRoot, "mis-tareas.json"); } }

    static Dictionary<string, object> Load()
    {
        try
        {
            if (File.Exists(StoreFile))
            {
                Dictionary<string, object> d = Util.ParseObject(File.ReadAllText(StoreFile, Encoding.UTF8));
                if (d != null) return d;
            }
        }
        catch { }
        return new Dictionary<string, object>();
    }

    static List<Dictionary<string, object>> Get(string key)
    {
        List<Dictionary<string, object>> r = new List<Dictionary<string, object>>();
        object v;
        Dictionary<string, object> d = Load();
        object[] arr = d.TryGetValue(key, out v) ? v as object[] : null;
        System.Collections.ArrayList al = v as System.Collections.ArrayList;
        if (arr == null && al != null) arr = al.ToArray();
        if (arr != null) foreach (object o in arr) { Dictionary<string, object> x = o as Dictionary<string, object>; if (x != null) r.Add(x); }
        return r;
    }

    static void Put(string key, List<Dictionary<string, object>> list)
    {
        Dictionary<string, object> d = Load();
        d[key] = list;
        try { File.WriteAllText(StoreFile, Util.ToJson(d), Encoding.UTF8); } catch { }
    }

    public static List<Dictionary<string, object>> Saved() { lock (gate) return Get("guardadas"); }
    public static List<Dictionary<string, object>> Recent() { lock (gate) return Get("recientes"); }

    public static void Save(string name, Dictionary<string, object> job)
    {
        lock (gate)
        {
            List<Dictionary<string, object>> l = Get("guardadas");
            l.RemoveAll(x => string.Equals(Util.Str(x, "name"), name, StringComparison.OrdinalIgnoreCase));
            Dictionary<string, object> j = new Dictionary<string, object>(job);
            j["name"] = name;
            j["savedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            j.Remove("status");
            l.Insert(0, j);
            if (l.Count > MaxSaved) l.RemoveRange(MaxSaved, l.Count - MaxSaved);
            Put("guardadas", l);
        }
    }

    public static bool Exists(string name)
    {
        foreach (Dictionary<string, object> x in Saved()) if (string.Equals(Util.Str(x, "name"), name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static void Delete(string name)
    {
        lock (gate)
        {
            List<Dictionary<string, object>> l = Get("guardadas");
            l.RemoveAll(x => Util.Str(x, "name") == name);
            Put("guardadas", l);
        }
    }

    public static void Rename(string from, string to)
    {
        lock (gate)
        {
            List<Dictionary<string, object>> l = Get("guardadas");
            foreach (Dictionary<string, object> x in l) if (Util.Str(x, "name") == from) x["name"] = to;
            Put("guardadas", l);
        }
    }

    static string Route(Dictionary<string, object> j)
    {
        return Util.Str(j, "op") + "|" + Util.Str(j, "srcRemote") + "|" + Util.Str(j, "srcPath") + "|" + Util.Str(j, "dstRemote") + "|" + Util.Str(j, "dstPath");
    }

    // Al terminar: queda arriba de las recientes (la misma ruta no se repite).
    public static void AddRecent(Dictionary<string, object> job)
    {
        lock (gate)
        {
            List<Dictionary<string, object>> l = Get("recientes");
            string r = Route(job);
            l.RemoveAll(x => Route(x) == r);
            Dictionary<string, object> j = new Dictionary<string, object>(job);
            j["doneAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            l.Insert(0, j);
            if (l.Count > MaxRecent) l.RemoveRange(MaxRecent, l.Count - MaxRecent);
            Put("recientes", l);
        }
    }

    // Quita una de las recientes (la ✕ del menú). No toca ningún archivo.
    public static void RemoveRecent(Dictionary<string, object> job)
    {
        lock (gate)
        {
            List<Dictionary<string, object>> l = Get("recientes");
            string r = Route(job);
            l.RemoveAll(x => Route(x) == r);
            Put("recientes", l);
        }
    }

    // "D:\Fotos  ➜  gdrive:Respaldo"
    public static string RouteText(Dictionary<string, object> j)
    {
        return SideText(j, "src") + "  ➜  " + SideText(j, "dst");
    }

    // Un lado de la tarea: side = "src" o "dst"
    public static string SideText(Dictionary<string, object> j, string side)
    {
        return Where(Util.Str(j, side + "Remote"), Util.Str(j, side + "Path"), Util.Str(j, side + "Folder"));
    }

    static string Where(string remote, string path, string discFolder)
    {
        if (remote == "") return path;
        if (Discovery.IsDiscoveryRemote(remote))
        {
            // el nombre real de la PC si está vinculada (lan_studio_pc -> STUDIO-PC)
            KnownPc k = Linked.ForRemote(remote, discFolder, null);
            string pc = k != null ? k.Pc : remote.Substring(4).ToUpperInvariant();
            return pc + (discFolder != "" ? "\\" + discFolder : "") + (path != "" ? "\\" + path.Replace('/', '\\') : "");
        }
        return remote + ":" + path;
    }

    // "hoy 18:42", "ayer 09:10", "2026-11-28"
    public static string When(string stamp)
    {
        DateTime t;
        if (!DateTime.TryParse(stamp, out t)) return stamp;
        if (t.Date == DateTime.Today) return L.T("hoy ") + t.ToString("HH:mm");
        if (t.Date == DateTime.Today.AddDays(-1)) return L.T("ayer ") + t.ToString("HH:mm");
        return t.ToString("yyyy-MM-dd");
    }
}

// Pide un nombre (guardar o renombrar una tarea).
class NameDialog : Form
{
    TextBox tb;
    public string Value { get { return tb.Text.Trim(); } }

    public NameDialog(string title, string prompt, string initial)
    {
        Text = title;
        Font = Theme.Normal;
        BackColor = Theme.Back;
        StartPosition = FormStartPosition.CenterParent;
        ShowIcon = false;
        MinimizeBox = MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new Size(520, 140);
        Label l = new Label();
        l.Text = prompt;
        l.AutoSize = true;
        l.MaximumSize = new Size(480, 0);
        l.Location = new Point(16, 14);
        tb = new TextBox();
        tb.Text = initial ?? "";
        tb.MaxLength = 80;
        tb.SetBounds(16, 54, 488, 26);
        Button ok = new Button();
        ok.Text = L.T("Guardar");
        ok.DialogResult = DialogResult.OK;
        ok.SetBounds(304, 96, 96, 30);
        Button cancel = new Button();
        cancel.Text = L.T("Cancelar");
        cancel.DialogResult = DialogResult.Cancel;
        cancel.SetBounds(408, 96, 96, 30);
        Controls.Add(l); Controls.Add(tb); Controls.Add(ok); Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        Util.Fit(this);
        Shown += delegate { tb.SelectAll(); tb.Focus(); };
    }
}

// Administrar las tareas guardadas: cargar, renombrar, borrar.
class TasksForm : Form
{
    ListView list;
    readonly Func<string, string> opName;
    public Dictionary<string, object> Chosen;

    public TasksForm(Func<string, string> opName)
    {
        this.opName = opName;
        Text = L.T("Mis tareas");
        Font = Theme.Normal;
        BackColor = Theme.Back;
        StartPosition = FormStartPosition.CenterParent;
        ShowIcon = false;
        MinimizeBox = false;
        ClientSize = new Size(860, 440);
        MinimumSize = new Size(700, 360);

        Label intro = new Label();
        intro.Dock = DockStyle.Top;
        intro.Height = 44;
        intro.Padding = new Padding(16, 12, 16, 0);
        intro.ForeColor = Theme.Muted;
        intro.Text = L.T("Tus tareas guardadas: doble clic (o «Cargar») deja todo listo; revisás y tocás INICIAR. Las que usan otra PC vinculada se vuelven a conectar solas.");

        list = new ListView();
        list.View = View.Details;
        list.FullRowSelect = true;
        list.HideSelection = false;
        list.MultiSelect = false;
        list.Dock = DockStyle.Fill;
        list.Columns.Add(L.T("Nombre"), 210);
        list.Columns.Add(L.T("Operación"), 150);
        list.Columns.Add(L.T("Origen  ➜  destino"), 360);
        list.Columns.Add(L.T("Guardada"), 100);
        list.DoubleClick += delegate { LoadSelected(); };
        Panel mid = new Panel();
        mid.Dock = DockStyle.Fill;
        mid.Padding = new Padding(16, 4, 16, 4);
        mid.Controls.Add(list);

        FlowLayoutPanel bottom = new FlowLayoutPanel();
        bottom.Dock = DockStyle.Bottom;
        bottom.Height = 50;
        bottom.FlowDirection = FlowDirection.RightToLeft;
        bottom.Padding = new Padding(12, 8, 12, 8);
        Button close = Btn(L.T("Cerrar"), delegate { Close(); });
        Button load = Btn(L.T("Cargar"), delegate { LoadSelected(); });
        load.BackColor = Theme.Blue; load.ForeColor = Color.White; load.FlatStyle = FlatStyle.Flat; load.FlatAppearance.BorderSize = 0;
        Button del = Btn(L.T("Borrar"), delegate
        {
            Dictionary<string, object> j = Sel();
            if (j == null) return;
            if (MessageBox.Show(this, L.T("¿Borrar la tarea «") + Util.Str(j, "name") + L.T("»? (No toca ningún archivo.)"), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            MyTasks.Delete(Util.Str(j, "name"));
            Fill();
        });
        Button ren = Btn(L.T("Renombrar..."), delegate
        {
            Dictionary<string, object> j = Sel();
            if (j == null) return;
            using (NameDialog d = new NameDialog(L.T("Renombrar tarea"), L.T("Nombre nuevo:"), Util.Str(j, "name")))
            {
                if (d.ShowDialog(this) != DialogResult.OK || d.Value == "" || d.Value == Util.Str(j, "name")) return;
                if (MyTasks.Exists(d.Value)) { MessageBox.Show(this, L.T("Ya hay una tarea con ese nombre."), Text); return; }
                MyTasks.Rename(Util.Str(j, "name"), d.Value);
                Fill();
            }
        });
        bottom.Controls.Add(close); bottom.Controls.Add(load); bottom.Controls.Add(del); bottom.Controls.Add(ren);
        CancelButton = close;

        Controls.Add(mid);
        Controls.Add(intro);
        Controls.Add(bottom);
        Util.Fit(this);
        Fill();
    }

    static Button Btn(string text, EventHandler click)
    {
        Button b = new Button();
        b.Text = text;
        b.Width = 120;
        b.Height = 30;
        b.Margin = new Padding(6, 0, 0, 0);
        b.Click += click;
        return b;
    }

    Dictionary<string, object> Sel()
    {
        return list.SelectedItems.Count == 0 ? null : list.SelectedItems[0].Tag as Dictionary<string, object>;
    }

    void LoadSelected()
    {
        Chosen = Sel();
        if (Chosen != null) { DialogResult = DialogResult.OK; Close(); }
    }

    void Fill()
    {
        list.Items.Clear();
        foreach (Dictionary<string, object> j in MyTasks.Saved())
        {
            ListViewItem it = new ListViewItem(new[] { Util.Str(j, "name"), opName(Util.Str(j, "op")), MyTasks.RouteText(j), MyTasks.When(Util.Str(j, "savedAt")) });
            it.Tag = j;
            list.Items.Add(it);
        }
        if (list.Items.Count > 0) list.Items[0].Selected = true;
    }
}
