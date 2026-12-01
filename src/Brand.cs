// Marca: el rayo, la ventana "Apoyar" (donaciones opcionales) y "Acerca de" (versión y licencias).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

static class Brand
{
    // El mismo rayo del ícono (build.ps1), dibujado en el tamaño pedido.
    public static Bitmap Bolt(int s)
    {
        Bitmap bmp = new Bitmap(s, s);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float k = s / 256f;
            using (GraphicsPath p = OpCard.Rounded(new Rectangle(0, 0, s - 1, s - 1), Math.Max(2, (int)(52 * k))))
            using (LinearGradientBrush bg = new LinearGradientBrush(new Point(0, 0), new Point(s, s), Color.FromArgb(30, 64, 175), Color.FromArgb(14, 116, 224)))
                g.FillPath(bg, p);
            PointF[] pts = {
                new PointF(150 * k, 22 * k), new PointF(64 * k, 144 * k), new PointF(120 * k, 144 * k), new PointF(100 * k, 234 * k),
                new PointF(196 * k, 106 * k), new PointF(138 * k, 106 * k), new PointF(170 * k, 22 * k) };
            using (Brush b = new SolidBrush(Color.FromArgb(250, 204, 21))) g.FillPolygon(b, pts);
            using (Pen pen = new Pen(Color.FromArgb(161, 98, 7), Math.Max(1f, 5 * k))) g.DrawPolygon(pen, pts);
        }
        return bmp;
    }

    public static Label Text(string text, Font font, Color color, int maxWidth)
    {
        Label l = new Label();
        l.Text = text;
        l.Font = font;
        l.ForeColor = color;
        l.AutoSize = true;
        l.MaximumSize = new Size(maxWidth, 0);
        l.Margin = new Padding(0, 0, 0, 8);
        l.UseMnemonic = false;
        return l;
    }
}

// Aviso legal (sin garantía, sin responsabilidad por mal uso o pérdida de datos). Se acepta una vez, al primer uso.
static class Legal
{
    const string Version = "1"; // si el texto cambia de fondo, subir el número para volver a pedir la aceptación

    static string Marker { get { return System.IO.Path.Combine(App.DataRoot, "aviso-legal-aceptado.txt"); } }

    public static string Text { get { return App.Resource(L.Spanish ? "AVISO-LEGAL.txt" : "LEGAL-NOTICE.txt"); } }

    public static bool Accepted
    {
        get { try { return System.IO.File.Exists(Marker) && System.IO.File.ReadAllText(Marker).Trim() == Version; } catch { return false; } }
    }

    public static void Accept()
    {
        try { System.IO.File.WriteAllText(Marker, Version); } catch { }
    }
}

class LegalForm : Form
{
    public LegalForm()
    {
        Text = App.Name + "  —  " + L.T("Aviso legal");
        Font = Theme.Normal;
        BackColor = Theme.Card;
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = false; MaximizeBox = false; ShowIcon = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        Size = new Size(720, 600);
        Padding = new Padding(18, 14, 18, 12);

        Label head = new Label();
        head.Text = L.T("Antes de empezar, leé y aceptá este aviso:");
        head.Font = Theme.Section;
        head.Dock = DockStyle.Top;
        head.Height = 30;

        TextBox text = new TextBox();
        text.Multiline = true;
        text.ReadOnly = true;
        text.ScrollBars = ScrollBars.Vertical;
        text.Dock = DockStyle.Fill;
        text.Font = Theme.Mono;
        text.BackColor = Color.FromArgb(248, 250, 252);
        text.Text = Legal.Text.Replace("\r\n", "\n").Replace("\n", "\r\n");

        Panel bottom = new Panel();
        bottom.Dock = DockStyle.Bottom;
        bottom.Height = 82;
        CheckBox ok = new CheckBox();
        ok.Text = L.T("Leí el aviso legal y lo acepto");
        ok.Dock = DockStyle.Top;
        ok.Height = 34;
        // los botones en una fila a la derecha, que se acomoda sola con cualquier escala de pantalla
        FlowLayoutPanel buttons = new FlowLayoutPanel();
        buttons.Dock = DockStyle.Bottom;
        buttons.Height = 44;
        buttons.FlowDirection = FlowDirection.RightToLeft;
        Button accept = new Button();
        accept.Text = L.T("Acepto");
        accept.Enabled = false;
        accept.Size = new Size(130, 36);
        accept.ForeColor = Color.White; accept.FlatStyle = FlatStyle.Flat; accept.FlatAppearance.BorderSize = 0;
        accept.Click += delegate { Legal.Accept(); DialogResult = DialogResult.OK; };
        Button exit = new Button();
        exit.Text = L.T("Salir");
        exit.Size = new Size(110, 36);
        exit.DialogResult = DialogResult.Cancel;
        ok.CheckedChanged += delegate { accept.Enabled = ok.Checked; accept.BackColor = ok.Checked ? Theme.Green : Theme.Border; };
        accept.BackColor = Theme.Border;
        buttons.Controls.Add(accept);
        buttons.Controls.Add(exit);
        bottom.Controls.Add(buttons);
        bottom.Controls.Add(ok);
        CancelButton = exit;
        Shown += delegate { text.Select(0, 0); ActiveControl = ok; }; // que no abra con todo el texto seleccionado

        Controls.Add(text);
        Controls.Add(head);
        Controls.Add(bottom);
        Util.Fit(this);
        Size = new Size(Util.Px(720), Util.Px(600));
    }
}

// Apoyar: nada invasivo. Se abre solo desde el botón y no bloquea nada.
class SupportForm : Form
{
    public SupportForm()
    {
        Text = L.T("Apoyar ") + App.Name;
        Font = Theme.Normal;
        BackColor = Theme.Card;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false; ShowIcon = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(22, 18, 22, 16);

        FlowLayoutPanel f = new FlowLayoutPanel();
        f.FlowDirection = FlowDirection.TopDown;
        f.AutoSize = true;
        f.WrapContents = false;
        f.Dock = DockStyle.Fill;
        f.BackColor = Theme.Card;

        f.Controls.Add(Brand.Text(L.T("Apoyar ") + App.Name + "  ☕", Theme.Big, Theme.Text, 460));
        f.Controls.Add(Brand.Text(L.T("Es gratis y lo va a seguir siendo. Si te ahorró tiempo, cualquier aporte nos ayuda a seguir ") +
            L.T("creciendo y formándonos como profesionales y emprendedores. Si no te sirvió, no pasa nada: para eso estamos."),
            Theme.Normal, Theme.Text, 460));

        ToolTip tip = new ToolTip();
        int shown = 0;
        shown += Row(f, tip, L.T("Binance Pay ID"), Donate.BinancePayId);
        shown += Row(f, tip, L.T("USDT  ·  red TRC20 (Tron)"), Donate.UsdtTrc20);
        shown += Row(f, tip, L.T("USDT  ·  red BEP20 (BNB Smart Chain)"), Donate.UsdtBep20);
        if (shown > 0)
            f.Controls.Add(Brand.Text(L.T("⚠  Revisá bien la red antes de enviar: TRC20 y BEP20 no son lo mismo y un envío a la red equivocada se pierde."),
                Theme.Small, Theme.Amber, 460));
        else
            f.Controls.Add(Brand.Text(L.T("Los datos para aportar se van a publicar pronto. ¡Gracias por querer sumar!"),
                Theme.Normal, Theme.Muted, 460));

        FlowLayoutPanel buttons = new FlowLayoutPanel();
        buttons.AutoSize = true;
        buttons.FlowDirection = FlowDirection.RightToLeft;
        buttons.Margin = new Padding(0, 10, 0, 0);
        buttons.MinimumSize = new Size(460, 0);
        Button close = new Button(); close.Text = L.T("Cerrar"); close.AutoSize = true; close.DialogResult = DialogResult.OK;
        Button about = new Button(); about.Text = L.T("Acerca de y licencias"); about.AutoSize = true;
        about.Click += delegate { using (AboutForm a = new AboutForm()) a.ShowDialog(this); };
        buttons.Controls.Add(close);
        buttons.Controls.Add(about);
        f.Controls.Add(buttons);
        AcceptButton = close;
        CancelButton = close;

        Shown += delegate { ActiveControl = close; }; // sin dirección preseleccionada
        Controls.Add(f);
        Util.Fit(this);
    }

    // Una fila "nombre / valor / Copiar"; si el valor no está cargado, no se muestra.
    static int Row(FlowLayoutPanel f, ToolTip tip, string label, string value)
    {
        if (!App.Has(value)) return 0;
        f.Controls.Add(Brand.Text(label, Theme.Bold, Theme.Text, 460));
        FlowLayoutPanel r = new FlowLayoutPanel();
        r.AutoSize = true;
        r.WrapContents = false;
        r.Margin = new Padding(0, 0, 0, 8);
        TextBox t = new TextBox();
        t.Text = value;
        t.ReadOnly = true;
        t.Font = Theme.Mono;
        t.Width = 360;
        Button copy = new Button();
        copy.Text = L.T("Copiar");
        copy.AutoSize = true;
        copy.Click += delegate
        {
            try { Clipboard.SetText(value); copy.Text = L.T("✔ Copiado"); } catch { }
        };
        tip.SetToolTip(copy, L.T("Copia el dato exacto al portapapeles.\nRevisá la red antes de enviar."));
        r.Controls.Add(t);
        r.Controls.Add(copy);
        f.Controls.Add(r);
        return 1;
    }
}

class AboutForm : Form
{
    public AboutForm()
    {
        Text = L.T("Acerca de ") + App.Name;
        Font = Theme.Normal;
        BackColor = Theme.Card;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false; ShowIcon = false;
        Size = new Size(640, 600);
        Padding = new Padding(20, 16, 20, 14);

        TableLayoutPanel top = new TableLayoutPanel();
        top.Dock = DockStyle.Top;
        top.Height = 204;
        top.ColumnCount = 2;
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        PictureBox logo = new PictureBox();
        logo.Image = Brand.Bolt(128);
        logo.SizeMode = PictureBoxSizeMode.Zoom;
        logo.Size = new Size(68, 68);
        logo.Margin = new Padding(0, 4, 0, 0);
        top.Controls.Add(logo, 0, 0);

        FlowLayoutPanel info = new FlowLayoutPanel();
        info.FlowDirection = FlowDirection.TopDown;
        info.WrapContents = false;
        info.Dock = DockStyle.Fill;
        info.Controls.Add(Brand.Text(App.Name + " " + App.Version, Theme.Title, Theme.Text, 500));
        info.Controls.Add(Brand.Text(L.T(App.Tagline), Theme.Normal, Theme.Muted, 500));
        info.Controls.Add(Brand.Text(App.CreatedLine, Theme.Normal, Theme.Text, 500));
        LinkLabel mail = new LinkLabel();
        mail.Text = L.T("Contacto: ") + App.ContactEmail;
        mail.LinkArea = new LinkArea(mail.Text.Length - App.ContactEmail.Length, App.ContactEmail.Length);
        mail.AutoSize = true;
        mail.Font = Theme.Normal;
        mail.Margin = new Padding(0, 0, 0, 8);
        mail.Padding = Padding.Empty;
        mail.LinkClicked += delegate { try { Process.Start(new ProcessStartInfo("mailto:" + App.ContactEmail + "?subject=" + App.Name) { UseShellExecute = true }); } catch { } };
        new ToolTip().SetToolTip(mail, L.T("Abre tu programa de correo para escribir. Si no tenés uno configurado, copiá la dirección."));
        info.Controls.Add(mail);
        info.Controls.Add(Brand.Text(L.T("Usa rclone v") + ConsoleMenu.RcloneVersion + " (rclone.org)", Theme.Normal, Theme.Muted, 500));

        // versiones nuevas: casilla, «Buscar ahora» y la página oficial
        FlowLayoutPanel upd = new FlowLayoutPanel();
        upd.FlowDirection = FlowDirection.LeftToRight;
        upd.WrapContents = false;
        upd.AutoSize = true;
        upd.Margin = new Padding(0, 0, 0, 4);
        CheckBox auto = new CheckBox();
        auto.Text = L.T("Avisarme cuando haya una versión nueva");
        auto.AutoSize = true;
        auto.Checked = Updates.Auto == true;
        auto.Margin = new Padding(0, 4, 10, 0);
        auto.CheckedChanged += delegate { Updates.Auto = auto.Checked; };
        Button now = new Button();
        now.Text = L.T("Buscar ahora");
        now.AutoSize = true;
        now.Margin = new Padding(0, 0, 10, 0);
        now.Click += delegate { CheckNow(now); };
        LinkLabel gh = new LinkLabel();
        gh.Text = "github.com/" + Updates.Repo;
        gh.AutoSize = true;
        gh.Margin = new Padding(0, 5, 0, 0);
        gh.LinkClicked += delegate { try { Process.Start(new ProcessStartInfo("https://github.com/" + Updates.Repo) { UseShellExecute = true }); } catch { } };
        upd.Controls.Add(auto);
        upd.Controls.Add(now);
        gh.Margin = new Padding(0, 0, 0, 6);
        info.Controls.Add(gh);
        ToolTip tt = new ToolTip();
        tt.SetToolTip(auto, L.T("Una vez por día consulta en GitHub un archivo chico y firmado.\nNo se envía nada sobre vos ni tu PC, y nada se instala solo."));
        tt.SetToolTip(now, L.T("Consulta ahora si hay una versión más nueva."));
        tt.SetToolTip(gh, L.T("Página oficial: código fuente, versiones y novedades."));
        info.Controls.Add(upd);
        if (App.Has(App.ContactUrl))
        {
            LinkLabel link = new LinkLabel();
            link.Text = L.T("Consultas y desarrollos a medida: ") + App.ContactUrl;
            link.AutoSize = true;
            link.LinkClicked += delegate { try { Process.Start(new ProcessStartInfo(App.ContactUrl) { UseShellExecute = true }); } catch { } };
            info.Controls.Add(link);
        }
        top.Controls.Add(info, 1, 0);

        Label lic = new Label();
        lic.Text = L.T("Licencias");
        lic.Font = Theme.Section;
        lic.Dock = DockStyle.Top;
        lic.Height = 26;
        lic.TextAlign = ContentAlignment.BottomLeft;

        TextBox text = new TextBox();
        text.Multiline = true;
        text.ReadOnly = true;
        text.ScrollBars = ScrollBars.Vertical;
        text.Dock = DockStyle.Fill;
        text.Font = Theme.Mono;
        text.BackColor = Color.FromArgb(248, 250, 252);
        text.Text = Licenses.Replace("\r\n", "\n").Replace("\n", "\r\n");

        Panel bottom = new Panel();
        bottom.Dock = DockStyle.Bottom;
        bottom.Height = 44;
        bottom.Padding = new Padding(0, 10, 0, 0);
        Button close = new Button();
        close.Text = L.T("Cerrar");
        close.Dock = DockStyle.Right;
        close.Width = 100;
        close.DialogResult = DialogResult.OK;
        bottom.Controls.Add(close);
        AcceptButton = close;
        CancelButton = close;
        Shown += delegate { text.Select(0, 0); ActiveControl = close; }; // que no abra con todo el texto seleccionado

        Controls.Add(text);
        Controls.Add(lic);
        Controls.Add(top);
        Controls.Add(bottom);
        Util.Fit(this);
        Size = new Size(Util.Px(640), Util.Px(600));
    }

    void CheckNow(Button b)
    {
        b.Enabled = false;
        Cursor = Cursors.WaitCursor;
        System.Threading.Tasks.Task.Factory.StartNew(delegate
        {
            string err;
            Updates.Info i = Updates.Fetch(out err);
            try
            {
                BeginInvoke((Action)delegate
                {
                    b.Enabled = true;
                    Cursor = Cursors.Default;
                    if (i != null && Updates.IsNewer(i.Version)) { UpdateBar.ShowNotes(this, i); return; }
                    string msg = i != null ? L.T("Tenés la última versión (") + App.Version + ")."
                        : err == "firma" ? L.T("La información de versiones no tiene una firma válida de Refection Engineer y se ignoró por seguridad.")
                        : L.T("No se pudo consultar GitHub: ") + err;
                    MessageBox.Show(this, msg, App.Name, MessageBoxButtons.OK, i != null ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                });
            }
            catch { }
        });
    }

    // El mismo texto que muestra "--licencias" en el menú de consola.
    public static string Licenses
    {
        get
        {
            return Legal.Text.Trim() + "\n\n\n" +
                App.Name + " " + App.Version + " - " + App.CreatedLine + " - " + App.ContactEmail + "\n" +
                "========================================================\n\n" +
                App.Resource("LICENSE.txt").Trim() + "\n\n\n" +
                L.T("rclone (incluido dentro de ") + App.Name + ")\n" +
                "========================================================\n\n" +
                App.Resource("rclone-COPYING.txt").Trim() + "\n";
        }
    }
}
