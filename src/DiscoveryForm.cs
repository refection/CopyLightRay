// Ventana del modo Discovery: a la izquierda, compartir una carpeta de esta PC; a la derecha, las PCs de la
// red que están compartiendo, para usar su carpeta como origen o destino. Ver Discovery.cs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

class DiscoveryForm : Form
{
    // remoto, como origen (true) o destino (false), texto para mostrar
    readonly Action<string, bool, string> use;

    TextBox tbFolder, tbIp, tbCode;
    RadioButton rbRead, rbWrite;
    Button btnShare, btnBrowse, btnConnect, btnUseSrc, btnUseDst;
    Label lblFw, lblCodeCaption, lblCode, lblShareInfo, lblSearch, lblConn;
    ListBox activity;
    Panel codeBoxPanel;
    ListView peers;
    readonly ToolTip tips = new ToolTip { AutoPopDelay = 20000, InitialDelay = 350 };

    Share share;
    PeerListener listener;
    readonly Dictionary<string, Peer> found = new Dictionary<string, Peer>();
    string connectedRemote, connectedName;
    bool connectedReadOnly;
    Timer tick;

    public bool Sharing { get { return share != null; } }

    public DiscoveryForm(Action<string, bool, string> use)
    {
        this.use = use;
        Text = L.T("Discovery: PCs en la misma red");
        Font = Theme.Normal;
        BackColor = Theme.Back;
        StartPosition = FormStartPosition.CenterParent;
        ShowIcon = false;
        MinimizeBox = true;
        Padding = new Padding(14, 10, 14, 12);

        // ---------- arriba: qué es y estado del firewall
        Panel top = new Panel();
        top.Dock = DockStyle.Top;
        top.Height = 62;
        Label title = new Label();
        title.Text = L.T("Discovery: conectá dos PCs de la misma red");
        title.Font = Theme.Big;
        title.AutoSize = true;
        title.Location = new Point(0, 0);
        Label intro = new Label();
        intro.Text = L.T("Abrí CopyLightRay en las dos PCs. En una, compartí una carpeta; en la otra, elegila de la lista y escribí el código. Sin cables, sin configurar nada.");
        intro.ForeColor = Theme.Muted;
        intro.AutoSize = true;
        intro.MaximumSize = new Size(960, 0);
        intro.Location = new Point(1, 28);
        top.Controls.Add(title);
        top.Controls.Add(intro);

        // barra de estado del firewall; en redes públicas se vuelve un aviso con botón para permitirlo
        fwBar = new Panel();
        fwBar.Dock = DockStyle.Top;
        fwBar.Height = 34;
        fwBar.Padding = new Padding(0, 2, 0, 4);
        lblFw = new Label();
        lblFw.Dock = DockStyle.Fill;
        lblFw.ForeColor = Theme.Muted;
        lblFw.TextAlign = ContentAlignment.MiddleLeft;
        lblFw.Text = L.T("Preparando el Firewall de Windows...");
        lblFw.AutoEllipsis = true;
        tips.SetToolTip(lblFw, L.T("Como administrador, CopyLightRay abre los puertos 47100 a 47120 solo para tu red local\n(no para internet) y los vuelve a cerrar al cerrar esta ventana."));
        btnPublic = new Button();
        btnPublic.Text = L.T("Usarlo igual en esta red...");
        btnPublic.Dock = DockStyle.Right;
        btnPublic.Width = 210;
        btnPublic.Visible = false;
        btnPublic.Click += delegate { ConfirmPublic(); };
        tips.SetToolTip(btnPublic, L.T("Solo si confiás en todos los que están en esta red\n(por ejemplo, la red de tu casa marcada como pública por error)."));
        fwBar.Controls.Add(lblFw);
        fwBar.Controls.Add(btnPublic);

        // ---------- centro: dos tarjetas
        TableLayoutPanel cols = new TableLayoutPanel();
        cols.Dock = DockStyle.Fill;
        cols.ColumnCount = 2;
        cols.RowCount = 1;
        cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        cols.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        cols.Controls.Add(BuildShareCard(), 0, 0);
        cols.Controls.Add(BuildUseCard(), 1, 0);

        // ---------- abajo
        Panel bottom = new Panel();
        bottom.Dock = DockStyle.Bottom;
        bottom.Height = 46;
        bottom.Padding = new Padding(0, 10, 0, 0);
        Button close = new Button();
        close.Text = L.T("Cerrar");
        close.Dock = DockStyle.Right;
        close.Width = 110;
        close.Click += delegate { Close(); };
        Label note = new Label();
        note.Dock = DockStyle.Fill;
        note.ForeColor = Theme.Muted;
        note.TextAlign = ContentAlignment.MiddleLeft;
        note.Text = L.T("Usa SFTP (FTP cifrado). No se guarda nada: el código cambia cada vez y la conexión dura mientras la otra PC siga compartiendo.");
        bottom.Controls.Add(note);
        bottom.Controls.Add(close);

        Controls.Add(cols);
        Controls.Add(fwBar);
        Controls.Add(top);
        Controls.Add(bottom);
        Util.Fit(this);
        Size = new Size(Util.Px(1010), Util.Px(640));
        MinimumSize = new Size(Util.Px(900), Util.Px(600));

        Shown += delegate { StartNetwork(); };
        FormClosing += OnClosing;
        FormClosed += delegate { Cleanup(); };
    }

    // ------------------------------------------------------------------ armado

    Panel Card(out FlowLayoutPanel body, string heading, string sub)
    {
        Panel card = new Panel();
        card.Dock = DockStyle.Fill;
        card.BackColor = Theme.Card;
        card.Padding = new Padding(16, 12, 16, 12);
        card.Margin = new Padding(0, 4, 8, 0);
        body = new FlowLayoutPanel();
        body.Dock = DockStyle.Fill;
        body.FlowDirection = FlowDirection.TopDown;
        body.WrapContents = false;
        Label h = new Label();
        h.Text = heading;
        h.Font = Theme.Section;
        h.AutoSize = true;
        h.Margin = new Padding(0, 0, 0, 2);
        Label s = new Label();
        s.Text = sub;
        s.ForeColor = Theme.Muted;
        s.AutoSize = true;
        s.MaximumSize = new Size(440, 0);
        s.Margin = new Padding(0, 0, 0, 10);
        body.Controls.Add(h);
        body.Controls.Add(s);
        card.Controls.Add(body);
        return card;
    }

    Control BuildShareCard()
    {
        FlowLayoutPanel b;
        Panel card = Card(out b, L.T("1 · Compartir una carpeta de esta PC"), L.T("La otra PC la va a ver en su lista. Elegí qué puede hacer con ella."));

        FlowLayoutPanel row = Row();
        tbFolder = new TextBox();
        tbFolder.Width = 330;
        tbFolder.Margin = new Padding(0, 1, 6, 0);
        btnBrowse = new Button();
        btnBrowse.Text = L.T("Examinar...");
        btnBrowse.Width = 100;
        btnBrowse.Height = 26;
        btnBrowse.Margin = Padding.Empty;
        btnBrowse.Click += delegate { Browse(); };
        row.Controls.Add(tbFolder);
        row.Controls.Add(btnBrowse);
        b.Controls.Add(Caption(L.T("Carpeta a compartir:")));
        b.Controls.Add(row);
        tips.SetToolTip(tbFolder, L.T("La carpeta que va a ver la otra PC. Solo esa carpeta y lo que tiene adentro:\nel resto de esta PC no se ve."));

        rbRead = new RadioButton();
        rbRead.Text = L.T("Solo leer  ·  esta PC es el ORIGEN");
        rbRead.AutoSize = true;
        rbRead.Checked = true;
        rbRead.Margin = new Padding(0, 10, 0, 2);
        rbWrite = new RadioButton();
        rbWrite.Text = L.T("Leer y escribir  ·  esta PC es el DESTINO");
        rbWrite.AutoSize = true;
        rbWrite.Margin = new Padding(0, 0, 0, 10);
        tips.SetToolTip(rbRead, L.T("La otra PC puede copiar desde esta carpeta, pero no puede cambiar ni borrar nada."));
        tips.SetToolTip(rbWrite, L.T("La otra PC puede copiar hacia esta carpeta, y también cambiar o borrar archivos\n(por ejemplo con Clonar, Mover o Sincronizar). Usalo solo con PCs de confianza."));
        b.Controls.Add(rbRead);
        b.Controls.Add(rbWrite);

        btnShare = new Button();
        btnShare.Width = 210;
        btnShare.Height = 36;
        btnShare.FlatStyle = FlatStyle.Flat;
        btnShare.FlatAppearance.BorderSize = 0;
        btnShare.ForeColor = Color.White;
        btnShare.Font = Theme.Bold;
        btnShare.Margin = new Padding(0, 0, 0, 10);
        btnShare.Click += delegate { if (share == null) StartShare(); else StopShare(L.T("Se dejó de compartir.")); };
        b.Controls.Add(btnShare);

        // título y código en un panel propio, con posiciones fijas (el código va siempre debajo del título)
        Panel codeBox = new Panel();
        codeBox.Width = 440;
        codeBox.Height = 66;
        codeBox.Margin = new Padding(0, 0, 0, 2);
        lblCodeCaption = Caption(L.T("Código para la otra PC:"));
        lblCodeCaption.Location = new Point(0, 0);
        lblCode = new Label();
        lblCode.Font = new Font("Consolas", 26F, FontStyle.Bold);
        lblCode.ForeColor = Theme.Blue;
        lblCode.AutoSize = true;
        lblCode.Location = new Point(0, 20);
        codeBox.Controls.Add(lblCodeCaption);
        codeBox.Controls.Add(lblCode);
        tips.SetToolTip(lblCode, L.T("Escribilo en la otra PC (con o sin guion, mayúsculas o minúsculas).\nCambia cada vez que empezás a compartir."));
        lblShareInfo = new Label();
        lblShareInfo.ForeColor = Theme.Muted;
        lblShareInfo.AutoSize = true;
        lblShareInfo.MaximumSize = new Size(440, 0);
        lblShareInfo.Margin = new Padding(0, 0, 0, 8);
        b.Controls.Add(codeBox);
        b.Controls.Add(lblShareInfo);
        codeBoxPanel = codeBox;

        activity = new ListBox();
        activity.Width = 440;
        activity.Height = 96;
        activity.IntegralHeight = false;
        activity.Font = Theme.Small;
        activity.BorderStyle = BorderStyle.FixedSingle;
        tips.SetToolTip(activity, L.T("Quién se conectó y qué archivos llegaron."));
        b.Controls.Add(activity);

        SetShareUi();
        return card;
    }

    Control BuildUseCard()
    {
        FlowLayoutPanel b;
        Panel card = Card(out b, L.T("2 · Usar una carpeta de otra PC"), L.T("Las PCs que están compartiendo en esta red aparecen solas en la lista."));
        card.Margin = new Padding(8, 4, 0, 0);

        peers = new ListView();
        peers.View = View.Details;
        peers.FullRowSelect = true;
        peers.MultiSelect = false;
        peers.HideSelection = false;
        peers.Width = 440;
        peers.Height = 150;
        peers.Columns.Add(L.T("Equipo"), 112);
        peers.Columns.Add("IP", 104);
        peers.Columns.Add(L.T("Carpeta"), 112);
        peers.Columns.Add(L.T("Permiso"), 106);
        peers.SelectedIndexChanged += delegate
        {
            Peer p = Selected();
            if (p != null) tbIp.Text = Discovery.ShownIp(p.Ip) + (p.Port != Discovery.FirstPort ? ":" + p.Port : "");
        };
        peers.DoubleClick += delegate { tbCode.Focus(); };
        tips.SetToolTip(peers, L.T("Elegí la PC y escribí el código que muestra su pantalla."));
        b.Controls.Add(peers);

        lblSearch = new Label();
        lblSearch.ForeColor = Theme.Muted;
        lblSearch.AutoSize = true;
        lblSearch.Margin = new Padding(0, 4, 0, 10);
        lblSearch.Text = L.T("Buscando en la red...");
        b.Controls.Add(lblSearch);

        FlowLayoutPanel r1 = Row();
        tbIp = new TextBox();
        tbIp.Width = 150;
        r1.Controls.Add(Caption(L.T("IP de la otra PC:"), 130));
        r1.Controls.Add(tbIp);
        tips.SetToolTip(tbIp, L.T("Se completa al elegir una PC de la lista. Si no aparece (algunas redes bloquean los avisos),\nescribí la IP que muestra la otra PC debajo del código."));
        b.Controls.Add(r1);

        FlowLayoutPanel r2 = Row();
        r2.Margin = new Padding(0, 6, 0, 0);
        tbCode = new TextBox();
        tbCode.Width = 150;
        tbCode.Font = new Font("Consolas", 12F, FontStyle.Bold);
        tbCode.CharacterCasing = CharacterCasing.Upper;
        tbCode.MaxLength = 12;
        tbCode.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Connect(); } };
        btnConnect = ColorButton(L.T("Conectar"), Theme.Blue, 110);
        btnConnect.Margin = new Padding(8, 0, 0, 0);
        btnConnect.Click += delegate { Connect(); };
        r2.Controls.Add(Caption(L.T("Código:"), 130));
        r2.Controls.Add(tbCode);
        r2.Controls.Add(btnConnect);
        tips.SetToolTip(tbCode, L.T("El código de 8 caracteres que muestra la otra PC."));
        b.Controls.Add(r2);

        lblConn = new Label();
        lblConn.AutoSize = true;
        lblConn.MaximumSize = new Size(440, 0);
        lblConn.Margin = new Padding(0, 10, 0, 10);
        b.Controls.Add(lblConn);

        FlowLayoutPanel r3 = Row();
        btnUseSrc = ColorButton(L.T("Usar como ORIGEN"), Theme.Green, 200);
        btnUseDst = ColorButton(L.T("Usar como DESTINO"), Theme.Purple, 200);
        btnUseDst.Margin = new Padding(10, 0, 0, 0);
        btnUseSrc.Click += delegate { Use(true); };
        btnUseDst.Click += delegate { Use(false); };
        tips.SetToolTip(btnUseSrc, L.T("Copiar desde la carpeta de la otra PC hacia esta PC.\nQueda elegida como ORIGEN en la ventana principal."));
        tips.SetToolTip(btnUseDst, L.T("Copiar desde esta PC hacia la carpeta de la otra PC.\nQueda elegida como DESTINO en la ventana principal."));
        r3.Controls.Add(btnUseSrc);
        r3.Controls.Add(btnUseDst);
        b.Controls.Add(r3);
        btnUseSrc.Enabled = btnUseDst.Enabled = false;
        return card;
    }

    static FlowLayoutPanel Row()
    {
        FlowLayoutPanel r = new FlowLayoutPanel();
        r.FlowDirection = FlowDirection.LeftToRight;
        r.WrapContents = false;
        r.AutoSize = true;
        r.Margin = Padding.Empty;
        return r;
    }

    static Label Caption(string text)
    {
        return Caption(text, 0);
    }

    static Label Caption(string text, int width)
    {
        Label l = new Label();
        l.Text = text;
        if (width > 0) { l.Width = width; l.Height = 26; l.TextAlign = ContentAlignment.MiddleLeft; }
        else l.AutoSize = true;
        l.Margin = new Padding(0, 0, 0, 3);
        return l;
    }

    static Button ColorButton(string text, Color color, int width)
    {
        Button b = new Button();
        b.Text = text;
        b.Width = width;
        b.Height = 30;
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.BackColor = color;
        b.ForeColor = Color.White;
        b.Font = Theme.Bold;
        b.Margin = Padding.Empty;
        b.EnabledChanged += delegate { b.BackColor = b.Enabled ? color : Color.FromArgb(203, 213, 225); };
        return b;
    }

    void Ui(Action a)
    {
        try { if (!IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { }
    }

    // ------------------------------------------------------------------ red y firewall

    // En las pruebas, la PC que comparte no escucha: en 127.0.0.1 un aviso le llega a un solo oyente.
    public bool NoListen;

    Panel fwBar;
    Button btnPublic;
    bool isPublic, publicConfirmed;
    string publicName = "";
    string fwError;

    void ShowFirewallState()
    {
        btnPublic.Visible = isPublic && !publicConfirmed;
        if (isPublic && !publicConfirmed)
        {
            fwBar.BackColor = Color.FromArgb(254, 243, 199);
            lblFw.ForeColor = Color.FromArgb(146, 64, 14);
            lblFw.Text = "  ⚠ " + L.T("Estás en una red pública") + (publicName != "" ? " (" + publicName + ")" : "") +
                L.T(": otros pueden ver tu PC. Discovery queda apagado en esta red; usalo solo en redes de confianza.");
            tips.SetToolTip(lblFw, L.T("Windows marca esta red como Pública (bar, aeropuerto, hotel...).\nSi es tu red de confianza, podés permitirlo con el botón de la derecha."));
            return;
        }
        fwBar.BackColor = Color.Transparent;
        if (fwError == null)
        {
            lblFw.ForeColor = Theme.Green;
            lblFw.Text = isPublic
                ? L.T("✓ Firewall de Windows: abierto también en esta red pública (lo confirmaste), solo para la red local, hasta que cierres esta ventana.")
                : L.T("✓ Firewall de Windows: puertos 47100-47120 abiertos solo para tu red local, hasta que cierres esta ventana.");
        }
        else
        {
            lblFw.ForeColor = Discovery.LoopbackOnly ? Theme.Muted : Theme.Amber;
            lblFw.Text = (Discovery.LoopbackOnly ? "" : "⚠ ") + fwError;
            tips.SetToolTip(lblFw, fwError);
        }
    }

    // Confirmación explícita para usar Discovery en una red pública. true = el usuario aceptó.
    bool ConfirmPublic()
    {
        if (!isPublic || publicConfirmed) return true;
#if NOADMIN_TEST
        // pruebas automáticas: COPYLIGHTRAY_RESPUESTA=si|no contesta la pregunta sin mostrarla
        string answer = Environment.GetEnvironmentVariable("COPYLIGHTRAY_RESPUESTA");
        if (answer == "no") return false;
        if (answer == "si") { publicConfirmed = true; fwError = Discovery.OpenFirewall(true); ShowFirewallState(); return true; }
#endif
        if (MessageBox.Show(this,
                L.T("Estás en una red pública") + (publicName != "" ? " (" + publicName + ")" : "") + ".\n\n" +
                L.T("En un bar, aeropuerto u hotel, otras personas conectadas pueden ver tu PC en la lista e intentar conectarse. El código y la clave protegen la carpeta, pero lo más seguro es usar Discovery solo en redes de confianza.\n\n¿Usarlo igual en esta red?"),
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return false;
        publicConfirmed = true;
        // en el momento (medio segundo): las reglas tienen que estar antes de que el servidor empiece a escuchar
        Cursor = Cursors.WaitCursor;
        fwError = Discovery.OpenFirewall(true);
        Cursor = Cursors.Default;
        ShowFirewallState();
        return true;
    }

    void StartNetwork()
    {
        // primero las reglas del firewall y después escuchar, para que Windows no pregunte
        Task.Factory.StartNew(delegate
        {
            string name;
            bool pub = NetCategory.IsPublic(out name);
            string err = Discovery.OpenFirewall(false); // las redes públicas, solo si el usuario lo confirma
            try { HostKey.Ensure(); } catch { }        // la primera vez crea la clave del servidor (tarda un poco)
            Ui(delegate
            {
                isPublic = pub;
                publicName = name ?? "";
                fwError = err;
                ShowFirewallState();
                if (IsDisposed || NoListen) return;
                listener = new PeerListener();
                listener.Seen += delegate (Peer p) { Ui(delegate { OnPeer(p); }); };
                listener.Start();
                if (listener.Error != null) lblSearch.Text = L.T("No se pudo escuchar la red: ") + listener.Error;
            });
        });

        tick = new Timer();
        tick.Interval = 1000;
        tick.Tick += delegate { Expire(); };
        tick.Start();
    }

    void OnPeer(Peer p)
    {
        Peer old;
        // la misma PC puede llegar por la red y por 127.0.0.1 (si está en esta misma PC): se prefiere la de la red
        // la clave incluye la del servidor: alguien que copie el nombre o el id de otra PC aparece como otra fila
        // (y al conectar se rechaza porque no puede firmar con el código)
        if (found.TryGetValue(p.Key, out old) && old.Ip != "127.0.0.1" && p.Ip == "127.0.0.1") p.Ip = old.Ip;
        if (old == null && found.Count >= 50) return; // una red que inunda de avisos no llena la lista
        bool isNew = old == null || old.Ip != p.Ip || old.Folder != p.Folder || old.ReadOnly != p.ReadOnly;
        found[p.Key] = p;
        if (isNew) RefreshPeers();
    }

    void Expire()
    {
        List<string> gone = new List<string>();
        foreach (KeyValuePair<string, Peer> kv in found)
            if ((DateTime.Now - kv.Value.LastSeen).TotalSeconds > 6) gone.Add(kv.Key);
        foreach (string k in gone) found.Remove(k);
        if (gone.Count > 0) RefreshPeers();
    }

    void RefreshPeers()
    {
        string sel = Selected() == null ? null : Selected().Key;
        peers.BeginUpdate();
        peers.Items.Clear();
        foreach (Peer p in found.Values)
        {
            ListViewItem it = new ListViewItem(new[] { p.Pc, Discovery.ShownIp(p.Ip), p.Folder, p.ReadOnly ? L.T("Solo leer") : L.T("Leer y escribir") });
            it.Tag = p;
            peers.Items.Add(it);
            if (p.Key == sel) it.Selected = true;
        }
        if (sel == null && peers.Items.Count == 1) peers.Items[0].Selected = true;
        peers.EndUpdate();
        lblSearch.Text = found.Count == 0 ? L.T("Buscando en la red...")
            : found.Count == 1 ? L.T("1 PC compartiendo en la red.") : found.Count + L.T(" PCs compartiendo en la red.");
    }

    Peer Selected()
    {
        if (peers == null || peers.SelectedItems.Count == 0) return null;
        return peers.SelectedItems[0].Tag as Peer;
    }

    // ------------------------------------------------------------------ compartir

    void Browse()
    {
        using (FolderBrowserDialog d = new FolderBrowserDialog())
        {
            d.Description = L.T("Carpeta a compartir con la otra PC");
            if (Directory.Exists(tbFolder.Text)) d.SelectedPath = tbFolder.Text;
            if (d.ShowDialog(this) == DialogResult.OK) tbFolder.Text = d.SelectedPath;
        }
    }

    void StartShare()
    {
        string folder = tbFolder.Text.Trim().Trim('"');
        if (folder == "" || !Directory.Exists(folder))
        {
            MessageBox.Show(this, L.T("Elegí una carpeta que exista en esta PC."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!ConfirmPublic()) return; // red pública: solo con confirmación explícita
        if (rbWrite.Checked && MessageBox.Show(this,
                L.T("Con «Leer y escribir», la otra PC puede cambiar y borrar archivos de:\n\n") + folder +
                L.T("\n\nCompartila solo con una PC de confianza. ¿Seguir?"), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;
        share = new Share();
        share.Folder = folder;
        share.ReadOnly = rbRead.Checked;
        share.Activity += delegate (string text, bool error) { Ui(delegate { AddActivity(text, error); }); };
        share.Stopped += delegate { Ui(delegate { if (share != null) StopShare(null); }); };
        string err = share.Start();
        if (err != null)
        {
            share.Dispose();
            share = null;
            MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        activity.Items.Clear();
        AddActivity(DateTime.Now.ToString("HH:mm:ss") + "  " + (share.ReadOnly ? L.T("Compartiendo (solo leer): ") : L.T("Compartiendo (leer y escribir): ")) + folder, false);
        SetShareUi();
    }

    void StopShare(string why)
    {
        if (share != null) { share.Dispose(); share = null; }
        if (why != null) AddActivity(DateTime.Now.ToString("HH:mm:ss") + "  " + why, false);
        SetShareUi();
    }

    void AddActivity(string text, bool error)
    {
        activity.Items.Add((error ? "⚠ " : "") + text);
        while (activity.Items.Count > 200) activity.Items.RemoveAt(0);
        activity.TopIndex = Math.Max(0, activity.Items.Count - 1);
    }

    void SetShareUi()
    {
        bool on = share != null;
        tbFolder.Enabled = btnBrowse.Enabled = rbRead.Enabled = rbWrite.Enabled = !on;
        btnShare.Text = on ? L.T("Dejar de compartir") : L.T("Empezar a compartir");
        btnShare.BackColor = on ? Theme.Red : Theme.Green;
        tips.SetToolTip(btnShare, on ? L.T("Corta el acceso de la otra PC y cierra el puerto.")
            : L.T("Muestra un código para escribir en la otra PC. Mientras esta ventana esté abierta,\nla carpeta se puede usar desde la otra PC."));
        codeBoxPanel.Visible = on;
        lblCode.Text = on ? share.Code : "";
        lblShareInfo.Text = on
            ? L.T("Esta PC: ") + Discovery.PcName + "  ·  IP " + Discovery.LocalIps() + (share.Port != Discovery.FirstPort ? "  ·  " + L.T("puerto ") + share.Port : "") +
              "\n" + L.T("Huella de la clave: ") + ShortFingerprint(HostKey.PublicBlob)
            : L.T("Esta PC: ") + Discovery.PcName + "  ·  IP " + Discovery.LocalIps();
    }

    // ------------------------------------------------------------------ usar la carpeta de otra PC

    void Connect()
    {
        string ipText = tbIp.Text.Trim();
        if (ipText == "")
        {
            lblConn.ForeColor = Theme.Amber;
            lblConn.Text = L.T("Elegí una PC de la lista o escribí su IP.");
            return;
        }
        if (!Discovery.ValidCode(tbCode.Text))
        {
            lblConn.ForeColor = Theme.Amber;
            lblConn.Text = L.T("El código tiene 8 caracteres, como K7P4-9QXM.");
            tbCode.Focus();
            return;
        }
        int port = Discovery.FirstPort;
        string ip = ipText;
        int colon = ipText.LastIndexOf(':');
        if (colon > 0 && int.TryParse(ipText.Substring(colon + 1), out port)) ip = ipText.Substring(0, colon);
        else port = Discovery.FirstPort;
        ip = Discovery.RealIp(ip);
        System.Net.IPAddress parsed;
        if (!System.Net.IPAddress.TryParse(ip, out parsed))
        {
            lblConn.ForeColor = Theme.Amber;
            lblConn.Text = L.T("La IP no es válida (ejemplo: 192.168.0.25).");
            return;
        }

        // Candidatos: los avisos de esa IP y puerto (puede haber más de uno si alguien copia el nombre de otra PC).
        List<Peer> candidates = new List<Peer>();
        Peer sel = Selected();
        if (sel != null && sel.Ip == ip && sel.Port == port) candidates.Add(sel);
        foreach (Peer p in found.Values) if (p.Ip == ip && p.Port == port && !candidates.Contains(p)) candidates.Add(p);
        string code = tbCode.Text;

        btnConnect.Enabled = btnUseSrc.Enabled = btnUseDst.Enabled = false;
        lblConn.ForeColor = Theme.Muted;
        lblConn.Text = L.T("Verificando que sea la PC correcta...");
        Task.Factory.StartNew(delegate
        {
            // IP escrita a mano: se le pide el aviso directamente
            if (candidates.Count == 0)
            {
                Peer probed = Discovery.Probe(ip, port, 2500);
                if (probed != null) candidates.Add(probed);
            }
            // Antes de conectar: la PC tiene que demostrar que conoce el código. Si no, no se le manda nada.
            Peer peer = null;
            foreach (Peer c in candidates) if (Discovery.Verify(c, code)) { peer = c; break; }
            if (peer == null)
            {
                bool any = candidates.Count > 0;
                Ui(delegate
                {
                    btnConnect.Enabled = true;
                    lblConn.ForeColor = Theme.Red;
                    lblConn.Text = any
                        ? L.T("El código no corresponde a esta PC. Revisá el código en la pantalla de la otra PC. Si es correcto, puede ser otra PC haciéndose pasar por ella: no te conectes. No se envió nada.")
                        : L.T("Esa IP no responde como una PC compartiendo con CopyLightRay. Revisá la IP y que la otra PC esté compartiendo.");
                });
                return;
            }
            string name = peer.Pc;
            bool readOnly = peer.ReadOnly;
            string remote = Discovery.RemoteNameFor(peer.Pc);
            Ui(delegate { lblConn.Text = L.T("Conectando con ") + name + "..."; });
            Discovery.Define(remote, ip, port, code, peer.KeyBlob);
            string o, e;
            int rc = Util.Run("lsf --max-depth 1 " + remote + ":" + Util.Timeouts, out o, out e, null);
            Ui(delegate
            {
                btnConnect.Enabled = true;
                if (rc == 0)
                {
                    connectedRemote = remote;
                    connectedName = name + (peer != null && peer.Folder != "" ? " · " + peer.Folder : "");
                    connectedReadOnly = readOnly;
                    if (peer != null && peer.Folder != "" && peer.Folder.IndexOfAny(Path.GetInvalidFileNameChars()) < 0) Discovery.FolderOf[remote] = peer.Folder;
                    else Discovery.FolderOf.Remove(remote);
                    int items = o.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
                    lblConn.ForeColor = Theme.Green;
                    lblConn.Text = L.T("✓ Conectado con ") + connectedName + "  (" + items + (items == 1 ? L.T(" elemento") : L.T(" elementos")) + ")" +
                        (readOnly ? L.T(". Solo lectura: se puede usar como ORIGEN.") : ".") +
                        "\n" + L.T("PC verificada con el código · huella ") + ShortFingerprint(peer.KeyBlob);
                    btnUseSrc.Enabled = true;
                    btnUseDst.Enabled = !readOnly;
                }
                else
                {
                    Discovery.Forget(remote);
                    lblConn.ForeColor = Theme.Red;
                    lblConn.Text = Why(e);
                }
            });
        });
    }

    // "F9MX-xYLR": los primeros caracteres de la huella SHA256 de la clave, para comparar a simple vista
    static string ShortFingerprint(string blob)
    {
        string f = HostKey.Fingerprint(blob).Substring(7);
        return f.Substring(0, 4) + "-" + f.Substring(4, 4);
    }

    static string Why(string err)
    {
        string e = (err ?? "").ToLowerInvariant();
        if (e.Contains("host key") || e.Contains("hostkey") || e.Contains("knownhosts") || e.Contains("key mismatch"))
            return L.T("La PC que respondió no tiene la clave que mostró el aviso: puede ser otra PC haciéndose pasar por ella. Se cortó antes de enviar el código.");
        if (e.Contains("unable to authenticate") || e.Contains("password")) return L.T("Código incorrecto. Revisalo en la pantalla de la otra PC (cambia cada vez que empieza a compartir).");
        if (e.Contains("refused") || e.Contains("actively refused")) return L.T("La otra PC no está compartiendo (o cambió de puerto). Tocá «Empezar a compartir» allá.");
        if (e.Contains("timeout") || e.Contains("timed out") || e.Contains("no route") || e.Contains("unreachable"))
            return L.T("No responde. Revisá que las dos PCs estén en la misma red y que la otra tenga CopyLightRay abierto como administrador (para el firewall).");
        string first = (err ?? "").Trim();
        int nl = first.LastIndexOf('\n');
        if (nl >= 0) first = first.Substring(nl + 1);
        return L.T("No se pudo conectar: ") + (first.Length > 200 ? first.Substring(0, 200) : first);
    }

    void Use(bool asSource)
    {
        if (connectedRemote == null) return;
        if (!asSource && connectedReadOnly) return;
        use(connectedRemote, asSource, connectedName);
        if (share == null) Close();
        else if (Owner != null) Owner.Activate();
    }

    // ------------------------------------------------------------------ cierre

    void OnClosing(object sender, FormClosingEventArgs e)
    {
        if (share == null || e.CloseReason != CloseReason.UserClosing) return;
        if (MessageBox.Show(this, L.T("Se va a dejar de compartir y la otra PC pierde el acceso. ¿Cerrar?"), Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            e.Cancel = true;
    }

    void Cleanup()
    {
        if (tick != null) tick.Stop();
        if (share != null) { share.Dispose(); share = null; }
        if (listener != null) { listener.Dispose(); listener = null; }
        if (Discovery.FirewallOpened) Discovery.CloseFirewall();
    }

    // ------------------------------------------------------------------ pruebas automáticas (solo -Test)

#if NOADMIN_TEST
    public void TestShare(string folder, bool write)
    {
        NoListen = Discovery.LoopbackOnly;
        tbFolder.Text = folder;
        rbWrite.Checked = write;
        rbRead.Checked = !write;
        share = new Share();
        share.Folder = folder;
        share.ReadOnly = !write;
        share.Activity += delegate (string text, bool error) { Ui(delegate { AddActivity(text, error); }); };
        share.Stopped += delegate { Ui(delegate { if (share != null) StopShare(null); }); };
        string err = share.Start();
        if (err != null) { AddActivity(err, true); share = null; }
        else AddActivity(DateTime.Now.ToString("HH:mm:ss") + "  " + (write ? L.T("Compartiendo (leer y escribir): ") : L.T("Compartiendo (solo leer): ")) + folder, false);
        SetShareUi();
    }

    // Comparte como lo haría el usuario con el botón (incluida la confirmación de red pública).
    public void TestShareUi(string folder)
    {
        NoListen = Discovery.LoopbackOnly;
        tbFolder.Text = folder;
        Timer t = new Timer();
        t.Interval = 2500; // que termine la detección de la red
        t.Tick += delegate { t.Stop(); StartShare(); };
        t.Start();
    }

    // Espera a ver otra PC, escribe el código y conecta. done(estado) se llama al terminar.
    // ipPort (opcional): conectar a esa IP:puerto escrita a mano en lugar de la elegida en la lista.
    public void TestConnect(string code, string ipPort, Action<string> done)
    {
        int ticks = 0;
        Timer t = new Timer();
        t.Interval = 500;
        t.Tick += delegate
        {
            ticks++;
            if (ticks == 1) tbCode.Text = code;
            if (ipPort != null && ticks == 8) { peers.SelectedItems.Clear(); tbIp.Text = ipPort; }
            if (connectedRemote != null || (lblConn.ForeColor == Theme.Red && lblConn.Text != "")) { t.Stop(); done(lblConn.Text); return; }
            if (ticks > 60) { t.Stop(); done("TIMEOUT: " + lblSearch.Text + " / " + lblConn.Text); return; }
            if ((ipPort == null || ticks >= 8) && btnConnect.Enabled && tbIp.Text != "" && lblConn.Text == "") Connect();
        };
        t.Start();
    }

    public string TestRemote { get { return connectedRemote; } }
    public string TestStatus
    {
        get
        {
            return lblFw.Text + "\n" + lblSearch.Text + "\n" + lblConn.Text + "\n" +
                "RED PUBLICA=" + isPublic + " CONFIRMADA=" + publicConfirmed + " REGLAS_PUBLICA=" + Discovery.FirewallPublic + " COMPARTIENDO=" + (share != null) +
                " PCS=" + found.Count + "\n" + string.Join("\n", ActivityLines());
        }
    }

    IEnumerable<string> ActivityLines()
    {
        foreach (object o in activity.Items) yield return o.ToString();
    }

    public void TestUse(bool asSource) { Use(asSource); }

    // para cerrar desde la prueba sin la pregunta "¿dejar de compartir?"
    public void TestStopSharing() { StopShare(null); }
#endif
}
