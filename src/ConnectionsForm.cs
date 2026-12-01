// Administrar conexiones: lista con estado, nueva, editar, borrar y probar.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

class ConnectionsForm : Form
{
    ListView list;
    Label lblConf;
    public bool Changed;

    public ConnectionsForm()
    {
        Text = L.T("Conexiones");
        Font = Theme.Normal;
        BackColor = Theme.Back;
        StartPosition = FormStartPosition.CenterParent;
        ShowIcon = false;
        MinimizeBox = false;
        Padding = new Padding(14);

        list = new ListView();
        list.Dock = DockStyle.Fill;
        list.View = View.Details;
        list.FullRowSelect = true;
        list.MultiSelect = false;
        list.HideSelection = false;
        list.Columns.Add(L.T("Nombre"), 150);
        list.Columns.Add(L.T("Tipo"), 110);
        list.Columns.Add(L.T("Estado"), 520);
        list.DoubleClick += delegate { Edit(); };
        tips.SetToolTip(list, L.T("Tus conexiones. Doble clic para editar una."));

        FlowLayoutPanel buttons = new FlowLayoutPanel();
        buttons.Dock = DockStyle.Right;
        buttons.Width = 190;
        buttons.FlowDirection = FlowDirection.TopDown;
        buttons.Padding = new Padding(12, 0, 0, 0);
        buttons.Controls.Add(Btn(L.T("Nueva conexión..."), Theme.Green, L.T("Crear una conexión: FTP, SFTP, SMB, S3, Google Drive, OneDrive...\nCampos vacíos = valores por defecto."), delegate { New(); }));
        buttons.Controls.Add(Btn(L.T("Editar..."), Color.Empty, L.T("Cambiar los datos de la conexión elegida\n(también con doble clic en la lista)."), delegate { Edit(); }));
        buttons.Controls.Add(Btn(L.T("Probar la elegida"), Color.Empty, L.T("Se conecta y lista la raíz para ver si funciona."), delegate { TestSelected(); }));
        buttons.Controls.Add(Btn(L.T("Probar todas"), Color.Empty, L.T("Prueba cada conexión y muestra por qué falla la que falle."), delegate { TestAll(); }));
        buttons.Controls.Add(Btn(L.T("Borrar"), Theme.Red, L.T("Borra la conexión de esta PC.\nLos archivos del servidor no se tocan."), delegate { Delete(); }));
        Label gap = new Label(); gap.Height = 18; buttons.Controls.Add(gap);
        buttons.Controls.Add(Btn(L.T("Menú de consola..."), Color.Empty, L.T("Abre el menú de texto clásico\n(incluye el asistente completo de rclone)."), delegate
        {
            ProcessStartInfo psi = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--consola");
            psi.UseShellExecute = true;
            try { Process p = Process.Start(psi); p.EnableRaisingEvents = true; p.Exited += delegate { Ui(Reload); }; } catch { }
        }));
        buttons.Controls.Add(Btn(L.T("Cerrar"), Color.Empty, L.T("Volver a la ventana principal."), delegate { Close(); }));

        lblConf = new Label();
        lblConf.Dock = DockStyle.Bottom;
        lblConf.Height = 26;
        lblConf.ForeColor = Theme.Muted;
        lblConf.TextAlign = ContentAlignment.BottomLeft;
        lblConf.AutoEllipsis = true;

        Controls.Add(list);
        Controls.Add(buttons);
        Controls.Add(lblConf);
        Util.Fit(this);
        Size = new Size(Util.Px(1000), Util.Px(460));
        Shown += delegate { Reload(); };
    }

    readonly ToolTip tips = new ToolTip { AutoPopDelay = 20000, InitialDelay = 350 };

    Button Btn(string text, Color color, string tip, EventHandler click)
    {
        Button b = new Button();
        b.Text = text;
        b.Width = 170;
        b.Height = 34;
        b.Margin = new Padding(0, 0, 0, 6);
        if (color != Color.Empty)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = color;
            b.ForeColor = Color.White;
            b.Font = Theme.Bold;
        }
        b.Click += click;
        tips.SetToolTip(b, tip);
        return b;
    }

    void Ui(Action a)
    {
        try { BeginInvoke(a); } catch (InvalidOperationException) { }
    }

    void Reload()
    {
        Task.Factory.StartNew(delegate
        {
            string o, e, cf, ce;
            Util.Run("listremotes --long", out o, out e, null);
            Util.Run("config file", out cf, out ce, null);
            Ui(delegate
            {
                list.Items.Clear();
                foreach (string line in o.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int c = line.IndexOf(':');
                    if (c <= 0) continue;
                    ListViewItem it = new ListViewItem(line.Substring(0, c));
                    it.SubItems.Add(line.Substring(c + 1).Trim());
                    it.SubItems.Add("");
                    list.Items.Add(it);
                }
                if (list.Items.Count == 0)
                {
                    ListViewItem empty = new ListViewItem(L.T("(ninguna)"));
                    empty.ForeColor = Theme.Muted;
                    empty.SubItems.Add("");
                    empty.SubItems.Add(L.T("Creá una con 'Nueva conexión...'"));
                    list.Items.Add(empty);
                }
                string[] lines = cf.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                lblConf.Text = L.T("Archivo de configuración:  ") + (lines.Length > 0 ? lines[lines.Length - 1].Trim() : "?");
            });
        });
    }

    string Selected
    {
        get
        {
            if (list.SelectedItems.Count == 0 || list.SelectedItems[0].Text == L.T("(ninguna)")) return null;
            return list.SelectedItems[0].Text;
        }
    }

    void New()
    {
        using (RemoteEditor ed = new RemoteEditor(null))
            if (ed.ShowDialog(this) == DialogResult.OK) { Changed = true; Reload(); }
    }

    void Edit()
    {
        string name = Selected;
        if (name == null) return;
        using (RemoteEditor ed = new RemoteEditor(name)) ed.ShowDialog(this);
        Changed = true;
        Reload();
    }

    void Delete()
    {
        string name = Selected;
        if (name == null) return;
        if (MessageBox.Show(this, L.T("¿Borrar la conexión '") + name + L.T(":'?\n\nSolo se borra la configuración de esta PC; los archivos del servidor no se tocan."),
            L.T("Borrar conexión"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        string o, e;
        Util.Run("config delete " + ConsoleMenu.Quote(name), out o, out e, null);
        Changed = true;
        Reload();
    }

    void TestSelected()
    {
        if (list.SelectedItems.Count == 0 || Selected == null) return;
        Test(list.SelectedItems[0]);
    }

    void TestAll()
    {
        foreach (ListViewItem it in list.Items) if (it.Text != L.T("(ninguna)")) Test(it);
    }

    void Test(ListViewItem it)
    {
        string name = it.Text;
        it.SubItems[2].Text = L.T("Probando...");
        it.ForeColor = Theme.Blue;
        Task.Factory.StartNew(delegate
        {
            string o, e;
            int code = Util.Run("lsf " + ConsoleMenu.Quote(name + ":") + " --max-depth 1" + Util.Timeouts, out o, out e, null);
            int n = o.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
            Ui(delegate
            {
                if (code == 0) { it.SubItems[2].Text = L.T("OK  (") + n + L.T(" elementos en la raíz)"); it.ForeColor = Theme.Green; }
                else { it.SubItems[2].Text = L.T("FALLA:  ") + ConsoleMenu.ExplainError(e, name); it.ForeColor = Theme.Red; }
            });
        });
    }
}
