// «PCs vinculadas»: las que pueden entrar sin código a carpetas de esta PC, y las que esta PC recuerda.
using System;
using System.Drawing;
using System.Windows.Forms;

class LinkedForm : Form
{
    ListView allowed, known;

    public LinkedForm()
    {
        Text = L.T("PCs vinculadas");
        Font = Theme.Normal;
        BackColor = Theme.Back;
        StartPosition = FormStartPosition.CenterParent;
        ShowIcon = false;
        MinimizeBox = false;
        ClientSize = new Size(760, 520);
        MinimumSize = new Size(640, 420);

        TableLayoutPanel t = new TableLayoutPanel();
        t.Dock = DockStyle.Fill;
        t.Padding = new Padding(16, 12, 16, 8);
        t.ColumnCount = 1;
        t.RowCount = 4;
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

        allowed = List(new[] { L.T("Equipo"), L.T("Carpeta de esta PC"), L.T("Desde") }, new[] { 170, 400, 100 });
        known = List(new[] { L.T("Equipo"), L.T("Su carpeta"), L.T("Última IP"), L.T("Permiso"), L.T("Desde") }, new[] { 170, 170, 150, 90, 90 });

        t.Controls.Add(Header(L.T("Pueden entrar sin código a carpetas de esta PC"),
            L.T("Cuando compartís esa carpeta, esas PCs entran con su propia clave (solo a esa carpeta)."),
            L.T("Quitar acceso"), delegate
            {
                foreach (ListViewItem it in allowed.SelectedItems) { AllowedPc a = (AllowedPc)it.Tag; Linked.Revoke(a.Key, a.Path); }
                Fill();
            }), 0, 0);
        t.Controls.Add(allowed, 0, 1);
        t.Controls.Add(Header(L.T("PCs que esta PC recuerda"),
            L.T("Las tareas guardadas que usan su carpeta se vuelven a conectar solas cuando la comparten."),
            L.T("Olvidar"), delegate
            {
                foreach (ListViewItem it in known.SelectedItems) { KnownPc k = (KnownPc)it.Tag; Linked.Forget(k.Key, k.Folder); }
                Fill();
            }), 0, 2);
        t.Controls.Add(known, 0, 3);

        Panel bottom = new Panel();
        bottom.Dock = DockStyle.Bottom;
        bottom.Height = 48;
        bottom.Padding = new Padding(16, 8, 16, 10);
        Button close = new Button();
        close.Text = L.T("Cerrar");
        close.Dock = DockStyle.Right;
        close.Width = 110;
        close.Click += delegate { Close(); };
        bottom.Controls.Add(close);
        CancelButton = close;

        Controls.Add(t);
        Controls.Add(bottom);
        Util.Fit(this);
        Fill();
    }

    static ListView List(string[] cols, int[] widths)
    {
        ListView l = new ListView();
        l.View = View.Details;
        l.FullRowSelect = true;
        l.HideSelection = false;
        l.Dock = DockStyle.Fill;
        for (int i = 0; i < cols.Length; i++) l.Columns.Add(cols[i], widths[i]);
        return l;
    }

    static Control Header(string title, string sub, string button, EventHandler click)
    {
        // texto a la izquierda, botón a la derecha
        TableLayoutPanel p = new TableLayoutPanel();
        p.Dock = DockStyle.Fill;
        p.AutoSize = true;
        p.ColumnCount = 2;
        p.RowCount = 2;
        p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        p.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        p.Margin = new Padding(0, 6, 0, 4);
        Label h = new Label();
        h.Text = title;
        h.Font = Theme.Section;
        h.AutoSize = true;
        Label s = new Label();
        s.Text = sub;
        s.ForeColor = Theme.Muted;
        s.AutoSize = true;
        s.Margin = new Padding(3, 2, 3, 0);
        Button b = new Button();
        b.Text = button;
        b.AutoSize = true;
        b.MinimumSize = new Size(130, 28);
        b.Click += click;
        p.Controls.Add(h, 0, 0);
        p.Controls.Add(s, 0, 1);
        p.Controls.Add(b, 1, 0);
        p.SetRowSpan(b, 2);
        return p;
    }

    void Fill()
    {
        allowed.Items.Clear();
        foreach (AllowedPc a in Linked.Allowed())
        {
            ListViewItem it = new ListViewItem(new[] { a.Pc, a.Path, a.Since });
            it.Tag = a;
            allowed.Items.Add(it);
        }
        known.Items.Clear();
        foreach (KnownPc k in Linked.Known())
        {
            ListViewItem it = new ListViewItem(new[] { k.Pc, k.Folder, Discovery.ShownIp(k.Ip) + (k.Net == "tailscale" ? L.T(" (internet)") : ""),
                k.ReadOnly ? L.T("Solo leer") : L.T("Leer y escribir"), k.Since });
            it.Tag = k;
            known.Items.Add(it);
        }
    }
}
