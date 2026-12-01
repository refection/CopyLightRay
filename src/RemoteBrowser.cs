// Diálogo para elegir una carpeta dentro de una conexión (FTP, S3...), cargando el árbol a medida que se abre.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

class RemoteBrowser : Form
{
    readonly string remote;
    TreeView tree;
    Label status;
    public string SelectedPath = "";

    public RemoteBrowser(string remote, string start)
    {
        this.remote = remote;
        Text = L.T("Elegir carpeta en ") + remote + ":";
        Font = Theme.Normal;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(560, 520);
        MinimizeBox = false;
        ShowIcon = false;
        BackColor = Theme.Back;
        Padding = new Padding(12);

        tree = new TreeView();
        tree.Dock = DockStyle.Fill;
        tree.HideSelection = false;
        tree.Font = Theme.Normal;
        tree.BeforeExpand += delegate(object s, TreeViewCancelEventArgs e) { LoadNode(e.Node); };
        tree.AfterSelect += delegate(object s, TreeViewEventArgs e) { status.Text = L.T("Seleccionado:  ") + remote + ":" + (string)e.Node.Tag; };

        status = new Label();
        status.Dock = DockStyle.Bottom;
        status.Height = 26;
        status.TextAlign = ContentAlignment.MiddleLeft;
        status.ForeColor = Theme.Muted;

        FlowLayoutPanel buttons = new FlowLayoutPanel();
        buttons.Dock = DockStyle.Bottom;
        buttons.Height = 40;
        buttons.FlowDirection = FlowDirection.RightToLeft;
        Button cancel = new Button(); cancel.Text = L.T("Cancelar"); cancel.Width = 100; cancel.Height = 30; cancel.DialogResult = DialogResult.Cancel;
        Button ok = new Button(); ok.Text = L.T("Elegir esta carpeta"); ok.Width = 150; ok.Height = 30;
        ok.Click += delegate
        {
            SelectedPath = tree.SelectedNode == null ? "" : (string)tree.SelectedNode.Tag;
            DialogResult = DialogResult.OK;
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        ToolTip tip = new ToolTip { AutoPopDelay = 20000, InitialDelay = 350 };
        tip.SetToolTip(tree, L.T("Abrí las carpetas con la flecha y elegí una.\nSe leen del servidor a medida que las abrís."));
        tip.SetToolTip(ok, L.T("Usar la carpeta marcada."));
        tip.SetToolTip(cancel, L.T("Cerrar sin elegir."));
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.Add(tree);
        Controls.Add(status);
        Controls.Add(buttons);

        TreeNode root = new TreeNode(remote + L.T(":  (raíz)"));
        root.Tag = "";
        root.Nodes.Add(Placeholder());
        tree.Nodes.Add(root);
        tree.SelectedNode = root;
        Shown += delegate { root.Expand(); };
    }

    static TreeNode Placeholder()
    {
        TreeNode n = new TreeNode(L.T("cargando..."));
        n.Tag = null;
        n.ForeColor = Theme.Muted;
        return n;
    }

    void LoadNode(TreeNode node)
    {
        if (node.Nodes.Count != 1 || node.Nodes[0].Tag != null) return; // ya cargado
        string path = (string)node.Tag;
        status.Text = L.T("Leyendo ") + remote + ":" + path + " ...";
        Task.Factory.StartNew(delegate
        {
            string o, e;
            int code = Util.Run("lsjson --dirs-only " + ConsoleMenu.Quote(remote + ":" + path) + Util.Timeouts, out o, out e, null);
            List<string> names = new List<string>();
            if (code == 0)
            {
                object[] arr = Util.ParseArray(o);
                if (arr != null)
                    foreach (object x in arr)
                    {
                        string n = Util.Str(x as Dictionary<string, object>, "Name");
                        if (n != "") names.Add(n);
                    }
                names.Sort(StringComparer.CurrentCultureIgnoreCase);
            }
            try
            {
                BeginInvoke((Action)delegate
                {
                    node.Nodes.Clear();
                    if (code != 0)
                    {
                        TreeNode err = new TreeNode(L.T("No se pudo leer: ") + ConsoleMenu.ExplainError(e, remote));
                        err.ForeColor = Theme.Red;
                        err.Tag = path;
                        node.Nodes.Add(err);
                        status.Text = L.T("Error al leer ") + remote + ":" + path;
                        return;
                    }
                    foreach (string n in names)
                    {
                        TreeNode c = new TreeNode(n);
                        c.Tag = path == "" ? n : path.TrimEnd('/') + "/" + n;
                        c.Nodes.Add(Placeholder());
                        node.Nodes.Add(c);
                    }
                    if (names.Count == 0) { TreeNode empty = new TreeNode(L.T("(sin subcarpetas)")); empty.ForeColor = Theme.Muted; empty.Tag = path; node.Nodes.Add(empty); }
                    status.Text = names.Count + L.T(" carpetas en ") + remote + ":" + path;
                });
            }
            catch (InvalidOperationException) { }
        });
    }
}
