// Ventana principal: origen y destino con chequeos, operación, opciones, progreso y registro.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

class MainForm : Form
{
    LocationPanel src, dst;
    List<OpCard> cards = new List<OpCard>();
    string op = "copy";

    ComboBox cbTransfers, cbBw;
    NumericUpDown nuRetries;
    CheckBox chkDry, chkLog, chkChecksum, chkUpdate, chkDownload, chkAccess;
    string resyncMode;          // bisync: primera pasada (newer / path1 / path2), null = pasada normal
    bool bisyncNeedsResync;     // rclone pidió repetir la primera pasada
    bool bisyncSafetyAbort;     // rclone frenó porque iba a borrar demasiado de un lado
    readonly HashSet<string> conflictFiles = new HashSet<string>(); // bisync: cambiados en los dos lados y distintos
    int conflicts { get { lock (conflictFiles) return conflictFiles.Count; } }
    TextBox tbInclude, tbExclude, tbExtra;

    PathRow rowSrc, rowDst;
    Label lblOpHint;
    TextBox tbCmd;
    Button btnStart, btnStop, btnPause, btnBat, btnCopyCmd;
    bool paused;
    DateTime pausedAt;
    TimeSpan pausedTotal;

    Label lblState, lblPct, lblDetail;
    ProgressBar bar;
    RichTextBox log;
    LinkLabel lnkReport;

    // explicaciones cortas al pasar el mouse por cada control
    readonly ToolTip tips = new ToolTip { AutoPopDelay = 20000, InitialDelay = 350, ReshowDelay = 100 };

    void Tip(string text, params Control[] controls)
    {
        foreach (Control c in controls) tips.SetToolTip(c, text);
    }

    Process running;
    bool stopRequested;
    DateTime startedAt;
    string stamp;
    string combinedFile;
    string lastStatsText = "";
    readonly List<KeyValuePair<string, Color>> pending = new List<KeyValuePair<string, Color>>();
    Timer flush;
    string[] testArgs;

    public MainForm(string[] args)
    {
        testArgs = args;
        Text = App.Name + " " + App.Version + L.T("  —  Copiá, respaldá y sincronizá");
        Font = Theme.Normal;
        BackColor = Theme.Back;
        AutoScaleMode = AutoScaleMode.None;
        MinimumSize = new Size(1100, 720);
        Size = new Size(1320, 860);
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }
        if (Screen.PrimaryScreen.WorkingArea.Height < 900) WindowState = FormWindowState.Maximized;

        SuspendLayout();
        Panel body = new Panel();
        body.Dock = DockStyle.Fill;
        body.Padding = new Padding(16, 10, 16, 8);
        body.AutoScroll = true;
        body.AutoScrollMinSize = new Size(1040, 560);

        // Pensado para entrar sin scroll en una notebook 1920x1080 al 125% (≈ 630 de alto útil).
        TableLayoutPanel main = new TableLayoutPanel();
        main.Dock = DockStyle.Fill;
        main.ColumnCount = 1;
        main.RowCount = 5;
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 124));
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
        main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        main.Controls.Add(BuildLocations(), 0, 0);
        main.Controls.Add(SectionLabel(L.T("¿QUÉ QUERÉS HACER?")), 0, 1);
        main.Controls.Add(BuildOps(), 0, 2);
        main.Controls.Add(BuildOptions(), 0, 3);
        main.Controls.Add(BuildExec(), 0, 4);
        body.Controls.Add(main);

        Controls.Add(body);
        Controls.Add(BuildResumeBar());
        updateBar = new UpdateBar();
        Controls.Add(updateBar);
        Controls.Add(BuildHeader());
        ResumeLayout(false);
        // Los tamaños están pensados a 96 DPI; con escala 125% o 150% se agrandan acá.
        // (el AutoScale de WinForms no los toca porque los controles se crean por código)
        float f;
        using (Graphics g = CreateGraphics()) f = g.DpiX / 96f;
        if (f > 1.01f)
        {
            foreach (Control c in Controls) c.Scale(new SizeF(f, f));
            MinimumSize = new Size((int)(MinimumSize.Width * f), (int)(MinimumSize.Height * Math.Min(f, 1.1f)));
            body.AutoScrollMinSize = new Size((int)(1040 * f), (int)(560 * f));
        }

        flush = new Timer();
        flush.Interval = 250;
        flush.Tick += delegate { FlushLog(); ShowConnecting(); ShowSharingState(); };
        flush.Start();

        Shown += delegate { LoadRemotes(delegate { CheckLastJob(); }); RunTestHooks(); CheckUpdates(); StartAutoShare(); };
        FormClosing += OnClosing;
        SelectOp("copy");
        RefreshCommand();
    }

    // ------------------------------------------------------------------ armado

    Control BuildHeader()
    {
        Panel h = new Panel();
        h.Dock = DockStyle.Top;
        h.Height = 46;
        h.BackColor = Theme.Header;

        // rayo + nombre; al lado, la frase y la versión en dos renglones
        PictureBox logo = new PictureBox();
        logo.Image = Brand.Bolt(64);
        logo.SizeMode = PictureBoxSizeMode.Zoom;
        logo.Size = new Size(34, 34);
        logo.Location = new Point(14, 7);
        Label t = new Label();
        t.Text = App.Name;
        t.Font = Theme.Title;
        t.ForeColor = Color.White;
        t.AutoSize = true;
        t.Location = new Point(52, 1);
        // versión y autor siempre a la vista, debajo del nombre
        Label v = new Label();
        v.Text = App.VersionLine + L.T("  ·  por ") + App.Author;
        v.ForeColor = Theme.HeaderMuted;
        v.Font = Theme.Small;
        v.AutoSize = true;
        v.Location = new Point(54, 28);
        // la frase va al lado y se esconde si no hay lugar
        Label s = new Label();
        s.Text = L.T(App.Tagline);
        s.ForeColor = Theme.HeaderText;
        s.Font = Theme.Small;
        s.AutoSize = true;
        s.Location = new Point(330, 17);
        h.Controls.Add(logo);
        h.Controls.Add(t);
        h.Controls.Add(s);
        h.Controls.Add(v);

        FlowLayoutPanel right = new FlowLayoutPanel();
        right.Dock = DockStyle.Right;
        right.FlowDirection = FlowDirection.RightToLeft;
        right.AutoSize = true;
        right.WrapContents = false;
        right.Padding = new Padding(0, 8, 12, 0);
        right.BackColor = Theme.Header;

        // «Más»: lo que se usa poco (actualizar y la interfaz web de rclone), para que el encabezado entre en 1536 px
        Button web = HeaderButton(L.T("Más ▾"));
        ContextMenuStrip more = new ContextMenuStrip();
        more.Font = Theme.Normal;
        more.Items.Add(L.T("Actualizar conexiones y chequeos"), null, delegate { LoadRemotes(); src.Recheck(); dst.Recheck(); });
        more.Items.Add(L.T("Interfaz web de rclone"), null, delegate
        {
            ProcessStartInfo psi = new ProcessStartInfo(ConsoleMenu.rclone, "rcd --rc-web-gui");
            psi.UseShellExecute = true;
            Process.Start(psi);
        });
        web.Click += delegate { more.Show(web, new Point(web.Width - more.PreferredSize.Width, web.Height)); };
        Button con = HeaderButton(L.T("Conexiones..."));
        con.Click += delegate
        {
            using (ConnectionsForm cf = new ConnectionsForm()) { cf.ShowDialog(this); if (cf.Changed) LoadRemotes(); }
        };

        Label admin = new Label();
        bool isAdmin = ConsoleMenu.IsAdmin();
#if NOADMIN_TEST
        // capturas: la versión de prueba no corre como administrador, pero CopyLightRay.exe sí
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "--como-produccion") >= 0) isAdmin = true;
#endif
        admin.Text = isAdmin ? L.T("●  Administrador") : L.T("●  Sin administrador");
        admin.ForeColor = isAdmin ? Color.FromArgb(74, 222, 128) : Color.FromArgb(251, 191, 36);
        admin.AutoSize = true;
        admin.Margin = new Padding(10, 7, 8, 0);

        Tip(L.T("Volver a leer las conexiones y revisar origen y destino;\ny la interfaz web de rclone (explorador de archivos, montajes, estadísticas)."), web);
        Tip(L.T("Ver, crear, editar, probar o borrar conexiones\n(FTP, SFTP, S3, Google Drive, OneDrive...)."), con);
        Tip(isAdmin ? L.T("Corriendo como administrador: puede leer y escribir\ncarpetas protegidas del sistema.")
            : L.T("Sin permisos de administrador: algunas carpetas\nprotegidas pueden dar 'acceso denegado'."), admin);
        // en ventanas angostas el subtítulo se esconde para no pisar los botones
        h.Resize += delegate { s.Visible = right.Left > s.Right + 12; };
        Button support = HeaderButton(L.T("Apoyar ☕"));
        support.Click += delegate { using (SupportForm f = new SupportForm()) f.ShowDialog(this); };
        Button about = HeaderButton(L.T("Acerca de"));
        about.Click += delegate { using (AboutForm f = new AboutForm()) f.ShowDialog(this); };
        Tip(L.T("Es gratis y lo va a seguir siendo.\nSi te ahorró tiempo, acá podés hacer un aporte (opcional)."), support);
        Tip(L.T("Versión, autor y licencias (") + App.Name + L.T(" y rclone)."), about);
        Button disc = HeaderButton(L.T("Discovery ⇄"));
        disc.BackColor = Theme.Teal;
        disc.ForeColor = Color.White;
        disc.FlatAppearance.BorderColor = Theme.Teal;
        disc.FlatAppearance.MouseOverBackColor = Color.FromArgb(15, 118, 110);
        disc.Click += delegate { OpenDiscovery(); };
        discButton = disc;
        Tip(L.T("Conectar con otra PC de la misma red que tenga CopyLightRay:\ncompartir una carpeta de esta PC, o usar como origen o destino una carpeta de la otra.\nSin cables y sin configurar nada: solo un código."), disc);
        Button tasks = HeaderButton(L.T("Mis tareas ▾"));
        tasks.BackColor = Color.FromArgb(30, 64, 175);
        tasks.ForeColor = Color.White;
        tasks.FlatAppearance.BorderColor = Color.FromArgb(30, 64, 175);
        tasks.FlatAppearance.MouseOverBackColor = Color.FromArgb(29, 78, 216);
        tasks.Click += delegate { ShowTasksMenu(tasks); };
        tasksButton = tasks;
        Tip(L.T("Tus tareas guardadas y las últimas que hiciste:\nun clic y queda todo listo (origen, destino, operación y opciones).\nTambién para guardar la tarea actual con un nombre."), tasks);
        right.Controls.Add(web);
        right.Controls.Add(tasks);
        right.Controls.Add(disc);
        right.Controls.Add(con);
        right.Controls.Add(about);
        right.Controls.Add(support);
        // idioma: el botón muestra el OTRO idioma; al tocarlo se guarda y la ventana se vuelve a abrir
        Button lang = HeaderButton(L.Spanish ? "English" : "Español");
        lang.Click += delegate
        {
            if (running != null) { Alert(L.T("Esperá a que termine la operación para cambiar el idioma."), MessageBoxIcon.Information); return; }
            L.Save(L.Spanish ? "en" : "es");
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true }); } catch { }
            Close();
        };
        Tip("Language / Idioma", lang);
        right.Controls.Add(lang);
        right.Controls.Add(admin);
        h.Controls.Add(right);
        return h;
    }

    static Button HeaderButton(string text)
    {
        Button b = new Button();
        b.Text = text;
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderColor = Color.FromArgb(51, 65, 85);
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(30, 41, 59);
        b.BackColor = Theme.Header;
        b.ForeColor = Theme.HeaderText;
        b.AutoSize = true;
        b.Height = 28;
        b.Margin = new Padding(5, 0, 0, 0);
        b.Padding = new Padding(5, 0, 5, 0);
        return b;
    }

    static Label SectionLabel(string text)
    {
        Label l = new Label();
        l.Text = text;
        l.Font = Theme.Bold;
        l.ForeColor = Theme.Muted;
        l.Dock = DockStyle.Fill;
        l.TextAlign = ContentAlignment.BottomLeft;
        l.Padding = new Padding(2, 0, 0, 4);
        return l;
    }

    Control BuildLocations()
    {
        TableLayoutPanel t = new TableLayoutPanel();
        t.Dock = DockStyle.Fill;
        t.Margin = new Padding(0);
        t.ColumnCount = 3;
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 44));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        src = new LocationPanel(true);
        dst = new LocationPanel(false);
        src.PathChanged += delegate { RefreshCommand(); };
        dst.PathChanged += delegate { RefreshCommand(); };
        src.ChecksChanged += delegate { dst.ShowNeed(src.SizeBytes); RefreshCommand(); };
        dst.ChecksChanged += delegate { RefreshCommand(); };
        dst.SubfolderChanged += delegate { RefreshCommand(); };
        src.NewRemoteRequested += delegate { NewRemoteFor(src); };
        dst.NewRemoteRequested += delegate { NewRemoteFor(dst); };
        src.NewDriveRequested += delegate { NewDriveFor(src); };
        dst.NewDriveRequested += delegate { NewDriveFor(dst); };
        Label arrow = new Label();
        arrow.Text = "➜";
        arrow.Font = new Font("Segoe UI Symbol", 20F);
        arrow.ForeColor = Theme.Muted;
        arrow.Dock = DockStyle.Fill;
        arrow.TextAlign = ContentAlignment.MiddleCenter;
        t.Controls.Add(src, 0, 0);
        t.Controls.Add(arrow, 1, 0);
        t.Controls.Add(dst, 2, 0);
        return t;
    }

    Control BuildOps()
    {
        TableLayoutPanel t = new TableLayoutPanel();
        t.Dock = DockStyle.Fill;
        t.Margin = new Padding(0, 0, 0, 6);
        t.ColumnCount = 6;
        for (int i = 0; i < 6; i++) t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 6));
        cards.Add(new OpCard("copy", L.T("Copiar"), L.T("Agrega lo nuevo. No borra nada."), Theme.Blue));
        cards.Add(new OpCard("backup", L.T("Backup con historial"), L.T("Espejo; lo viejo va a _versiones."), Theme.Green));
        cards.Add(new OpCard("clone", L.T("Clonar (espejo)"), L.T("Espejo: BORRA lo que sobra."), Theme.Amber));
        cards.Add(new OpCard("bisync", L.T("Sincronizar ⇄"), L.T("Los dos lados quedan iguales."), Theme.Teal));
        cards.Add(new OpCard("move", L.T("Mover"), L.T("Copia y borra del origen."), Theme.Purple));
        cards.Add(new OpCard("check", L.T("Verificar"), L.T("Lista diferencias. No cambia nada."), Theme.Slate));
        string[] tips = {
            L.T("Copia lo nuevo y lo modificado del origen al destino.\nNunca borra nada en el destino."),
            L.T("El destino queda igual al origen, pero lo que se borraría o reemplazaría\nse guarda en DESTINO\\_versiones\\fecha. No se pierde nada."),
            L.T("El destino queda IDÉNTICO al origen.\nTodo lo que está en el destino y no en el origen se BORRA."),
            L.T("Sincronizar (bidireccional): mantiene iguales las dos carpetas,\nlos cambios de cada lado pasan al otro (también los borrados).\n") +
            L.T("Si un archivo cambió en los dos lados, gana el más nuevo y el otro queda como archivo.conflict1.\nLa primera vez se juntan las dos carpetas sin borrar nada."),
            L.T("Copia al destino y, cuando cada archivo termina, lo borra del origen."),
            L.T("Compara origen y destino archivo por archivo y lista lo que falta, sobra o es distinto.\nNo copia ni borra nada.") };
        ToolTip tip = new ToolTip();
        for (int i = 0; i < cards.Count; i++)
        {
            OpCard c = cards[i];
            tip.SetToolTip(c, tips[i]);
            if (i == cards.Count - 1) c.Margin = new Padding(0);
            c.Click += delegate { if (c.Enabled && running == null) SelectOp(c.Op); };
            t.Controls.Add(c, i, 0);
        }
        return t;
    }

    Control BuildOptions()
    {
        CardPanel card = new CardPanel();
        card.Dock = DockStyle.Fill;
        card.Margin = new Padding(0, 0, 0, 8);
        card.Padding = new Padding(14, 5, 14, 3);

        FlowLayoutPanel r1 = OptionRow();
        cbTransfers = new ComboBox();
        cbTransfers.Width = 150;
        cbTransfers.Items.AddRange(new object[] { L.T("1  (de a uno)"), "2", L.T("4  (recomendado)"), "8", "16", "32" });
        cbTransfers.SelectedIndex = 2;
        cbTransfers.TextChanged += delegate { RefreshCommand(); };
        Label lT = OptLabel(L.T("ARCHIVOS SIMULTÁNEOS"));
        r1.Controls.Add(lT);
        r1.Controls.Add(cbTransfers);
        cbBw = new ComboBox();
        cbBw.Width = 100;
        cbBw.Items.AddRange(new object[] { L.T("Sin límite"), "1M", "5M", "10M", "50M", "100M" });
        cbBw.SelectedIndex = 0;
        cbBw.TextChanged += delegate { RefreshCommand(); };
        Label lB = OptLabel(L.T("VELOCIDAD MÁX."), 18);
        r1.Controls.Add(lB);
        r1.Controls.Add(cbBw);
        nuRetries = new NumericUpDown();
        nuRetries.Width = 50;
        nuRetries.Minimum = 1; nuRetries.Maximum = 20; nuRetries.Value = 3;
        nuRetries.ValueChanged += delegate { RefreshCommand(); };
        Label lR = OptLabel(L.T("REINTENTOS"), 18);
        r1.Controls.Add(lR);
        r1.Controls.Add(nuRetries);
        chkDry = Check(L.T("Simulación (no cambia nada)"), 24);
        chkLog = Check(L.T("Guardar registro"), 14);
        chkLog.Checked = true;
        r1.Controls.Add(chkDry);
        r1.Controls.Add(chkLog);

        FlowLayoutPanel r2 = OptionRow();
        tbInclude = OptText(120); tbExclude = OptText(120); tbExtra = OptText(170);
        Label lI = OptLabel(L.T("SOLO INCLUIR")), lE = OptLabel(L.T("EXCLUIR"), 14), lX = OptLabel(L.T("EXTRA RCLONE"), 14);
        r2.Controls.Add(lI);
        r2.Controls.Add(tbInclude);
        r2.Controls.Add(lE);
        r2.Controls.Add(tbExclude);
        r2.Controls.Add(lX);
        r2.Controls.Add(tbExtra);
        chkChecksum = Check(L.T("Comparar por checksum"), 24);
        chkUpdate = Check(L.T("No pisar más nuevos"), 14);
        chkDownload = Check(L.T("Comparar descargando (FTP)"), 14);
        chkAccess = Check(L.T("Control de acceso (RCLONE_TEST)"), 24);
        r2.Controls.Add(chkChecksum);
        r2.Controls.Add(chkUpdate);
        r2.Controls.Add(chkDownload);
        r2.Controls.Add(chkAccess);
        Tip(L.T("Seguridad extra para Sincronizar: solo arranca si encuentra un archivo\n") +
            L.T("llamado RCLONE_TEST en los dos lados (así no sincroniza contra un disco\nequivocado o desconectado). Primero creá ese archivo en las dos carpetas."), chkAccess);

        Tip(L.T("Cuántos archivos se copian a la vez.\n") +
            L.T("Más = más rápido con muchos archivos chicos.\n") +
            L.T("1 = de a uno, para servidores que aceptan pocas conexiones."), lT, cbTransfers);
        Tip(L.T("Tope de velocidad para no saturar la red.\n") +
            L.T("M = MB por segundo (ej: 10M). Podés escribir otro valor."), lB, cbBw);
        Tip(L.T("Cuántas veces reintenta si algo falla\n(corte de red, servidor ocupado)."), lR, nuRetries);
        Tip(L.T("Muestra en el registro qué copiaría o borraría,\nsin tocar ningún archivo. Ideal antes de Clonar o Mover."), chkDry);
        Tip(L.T("Guarda el registro de la tarea en\nDocumentos\\") + App.Name + L.T("\\registros."), chkLog);
        Tip(L.T("Copia solo los archivos que coincidan.\nSeparados por coma, ej: *.jpg, *.mp4"), lI, tbInclude);
        Tip(L.T("No copia los archivos que coincidan.\nSeparados por coma, ej: *.tmp, Thumbs.db"), lE, tbExclude);
        Tip(L.T("Opciones de rclone tal cual se escriben en consola\n(para usuarios avanzados), ej: --max-age 7d"), lX, tbExtra);
        Tip(L.T("Compara el contenido (checksum) además del tamaño y la fecha.\nMás seguro, pero más lento. No sirve con FTP."), chkChecksum);
        Tip(L.T("Si en el destino hay una versión más nueva\nde un archivo, no la reemplaza."), chkUpdate);
        Tip(L.T("FTP no da checksums: baja cada archivo para comparar\nel contenido byte a byte. Muy lento, pero exacto."), chkDownload);
        card.Controls.Add(r2);
        card.Controls.Add(r1);
        return card;
    }

    static FlowLayoutPanel OptionRow()
    {
        FlowLayoutPanel f = new FlowLayoutPanel();
        f.Dock = DockStyle.Top;
        f.Height = 33;
        f.WrapContents = false;
        f.BackColor = Theme.Card;
        f.Padding = new Padding(0, 2, 0, 0);
        return f;
    }

    static Label OptLabel(string text, int left = 0)
    {
        Label l = new Label();
        l.Text = text;
        l.Font = Theme.Small;
        l.ForeColor = Theme.Muted;
        l.AutoSize = true;
        l.Margin = new Padding(left, 7, 6, 0);
        return l;
    }

    TextBox OptText(int width)
    {
        TextBox t = new TextBox();
        t.Width = width;
        t.Margin = new Padding(0, 3, 0, 0);
        t.TextChanged += delegate { RefreshCommand(); };
        return t;
    }

    CheckBox Check(string text, int left)
    {
        CheckBox c = new CheckBox();
        c.Text = text;
        c.AutoSize = true;
        c.Margin = new Padding(left, 5, 0, 0);
        c.CheckedChanged += delegate { RefreshCommand(); };
        return c;
    }

    // Una sola tarjeta: a dónde va (bien visible), botones, progreso y registro.
    Control BuildExec()
    {
        CardPanel card = new CardPanel();
        card.Dock = DockStyle.Fill;
        card.Margin = new Padding(0);
        card.Padding = new Padding(14, 8, 14, 10);

        TableLayoutPanel t = new TableLayoutPanel();
        t.Dock = DockStyle.Fill;
        t.BackColor = Theme.Card;
        t.ColumnCount = 2;
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 520));
        t.RowCount = 9;
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, 23)); // origen
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, 23)); // destino
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, 18)); // qué va a pasar
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, 18)); // comando
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, 6));
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, 24)); // estado
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, 14)); // barra
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, 22)); // detalle
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // registro

        rowSrc = new PathRow(L.T("ORIGEN"), Theme.Blue);
        rowSrc.Dock = DockStyle.Fill;
        rowSrc.Margin = new Padding(3, 0, 3, 0);
        t.Controls.Add(rowSrc, 0, 0);
        rowDst = new PathRow(L.T("DESTINO"), Theme.Green);
        rowDst.Dock = DockStyle.Fill;
        rowDst.Margin = new Padding(3, 0, 3, 0);
        t.Controls.Add(rowDst, 0, 1);

        lblOpHint = new Label();
        lblOpHint.Dock = DockStyle.Fill;
        lblOpHint.ForeColor = Theme.Muted;
        lblOpHint.AutoEllipsis = true;
        lblOpHint.UseMnemonic = false;
        t.Controls.Add(lblOpHint, 0, 2);

        tbCmd = new TextBox();
        tbCmd.Dock = DockStyle.Fill;
        tbCmd.ReadOnly = true;
        tbCmd.BorderStyle = BorderStyle.None;
        tbCmd.BackColor = Theme.Card;
        tbCmd.ForeColor = Theme.Muted;
        tbCmd.Font = Theme.Mono;
        tbCmd.Margin = new Padding(3, 2, 3, 0);
        t.Controls.Add(tbCmd, 0, 3);

        FlowLayoutPanel buttons = new FlowLayoutPanel();
        buttons.Dock = DockStyle.Fill;
        buttons.FlowDirection = FlowDirection.RightToLeft;
        buttons.WrapContents = false;
        buttons.BackColor = Theme.Card;
        buttons.Padding = new Padding(0, 8, 0, 0);
        btnStart = BigButton(L.T("INICIAR"), Theme.Green, 140);
        btnStart.Click += delegate { Start(false); };
        btnStop = BigButton(L.T("CANCELAR"), Theme.Red, 110);
        btnStop.Enabled = false;
        btnStop.Click += delegate { StopRun(); };
        btnPause = BigButton(L.T("PAUSAR"), Theme.Amber, 116);
        btnPause.Enabled = false;
        btnPause.Click += delegate { TogglePause(); };
        Tip(L.T("Congela la copia y la sigue desde el mismo punto.\nSi la pausa es larga, un FTP puede cortar: al seguir, reintenta solo."), btnPause);

        // los dos secundarios, chicos y apilados
        TableLayoutPanel small = new TableLayoutPanel();
        small.Size = new Size(118, 50);
        small.Margin = new Padding(0);
        small.RowCount = 2;
        small.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        small.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        small.BackColor = Theme.Card;
        btnCopyCmd = PlainButton(L.T("Copiar comando"));
        btnCopyCmd.Click += delegate { try { Clipboard.SetText(tbCmd.Text); } catch { } };
        btnBat = PlainButton(L.T("Guardar .bat"));
        btnBat.Click += delegate { SaveBat(); };
        small.Controls.Add(btnCopyCmd, 0, 0);
        small.Controls.Add(btnBat, 0, 1);

        buttons.Controls.Add(btnStart);
        buttons.Controls.Add(btnStop);
        buttons.Controls.Add(btnPause);
        buttons.Controls.Add(small);
        Tip(L.T("Empieza la operación elegida.\nAntes de borrar algo, pide confirmación."), btnStart);
        Tip(L.T("Corta la operación. Lo ya copiado queda en el destino;\nsi la volvés a iniciar, sigue desde donde quedó."), btnStop);
        Tip(L.T("Guarda esta tarea como .bat en la carpeta del programa,\npara repetirla con doble clic (también en otra PC)."), btnBat);
        Tip(L.T("Copia el comando de rclone al portapapeles,\npara usarlo en CMD o PowerShell."), btnCopyCmd);
        Tip(L.T("El comando de rclone que se va a ejecutar."), tbCmd);
        Tip(L.T("De dónde salen los archivos."), rowSrc);
        Tip(L.T("A dónde van los archivos."), rowDst);
        t.Controls.Add(buttons, 1, 0);
        t.SetRowSpan(buttons, 4);

        lblState = new Label();
        lblState.Font = Theme.Big;
        lblState.Dock = DockStyle.Fill;
        lblState.Text = L.T("Listo para empezar");
        lblState.ForeColor = Theme.Text;
        lblState.AutoEllipsis = true;
        lblState.UseMnemonic = false;
        t.Controls.Add(lblState, 0, 5);

        lblPct = new Label();
        lblPct.Font = Theme.Big;
        lblPct.Dock = DockStyle.Fill;
        lblPct.TextAlign = ContentAlignment.MiddleRight;
        lblPct.ForeColor = Theme.Text;
        t.Controls.Add(lblPct, 1, 5);

        bar = new ProgressBar();
        bar.Dock = DockStyle.Fill;
        bar.Maximum = 1000;
        bar.Margin = new Padding(3, 1, 3, 1);
        t.Controls.Add(bar, 0, 6);
        t.SetColumnSpan(bar, 2);

        lblDetail = new Label();
        lblDetail.Dock = DockStyle.Fill;
        lblDetail.ForeColor = Theme.Muted;
        lblDetail.TextAlign = ContentAlignment.MiddleLeft;
        lblDetail.AutoEllipsis = true;
        t.Controls.Add(lblDetail, 0, 7);

        lnkReport = new LinkLabel();
        lnkReport.Dock = DockStyle.Fill;
        lnkReport.TextAlign = ContentAlignment.MiddleRight;
        lnkReport.Visible = false;
        lnkReport.LinkClicked += delegate { if (lnkReport.Tag != null) OpenFile((string)lnkReport.Tag); };
        t.Controls.Add(lnkReport, 1, 7);

        log = new RichTextBox();
        log.Dock = DockStyle.Fill;
        log.ReadOnly = true;
        log.BackColor = Theme.LogBack;
        log.ForeColor = Theme.LogText;
        log.Font = Theme.Mono;
        log.BorderStyle = BorderStyle.None;
        log.WordWrap = false;
        log.Margin = new Padding(3, 2, 3, 0);
        Tip(L.T("Registro: cada archivo copiado, borrado o con error.\nVerde = copiado · Naranja = borrado · Rojo = error."), log);
        Tip(L.T("Abre el registro guardado o la lista de diferencias."), lnkReport);
        Tip(L.T("Avance: velocidad, tiempo restante, archivos y errores."), bar, lblDetail, lblPct);
        t.Controls.Add(log, 0, 8);
        t.SetColumnSpan(log, 2);

        card.Controls.Add(t);
        return card;
    }

    static Button BigButton(string text, Color c, int width)
    {
        Button b = new Button();
        b.Text = text;
        b.Font = new Font("Segoe UI Semibold", 10.5F);
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.BackColor = c;
        b.ForeColor = Color.White;
        b.Size = new Size(width, 50);
        b.Margin = new Padding(8, 0, 0, 0);
        b.EnabledChanged += delegate { b.BackColor = b.Enabled ? c : Color.FromArgb(203, 213, 225); };
        return b;
    }

    static Button PlainButton(string text)
    {
        Button b = new Button();
        b.Text = text;
        b.Dock = DockStyle.Fill;
        b.Margin = new Padding(0, 0, 0, 2);
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderColor = Theme.Border;
        b.BackColor = Theme.Card;
        return b;
    }

    // ------------------------------------------------------------------ retomar la última tarea

    // No hace falta guardar avance: al repetir la misma copia rclone saltea lo que ya está completo.
    // Lo que se guarda es QUÉ se estaba haciendo, para no tener que acordarse de origen, destino y opciones.
    Panel resumeBar;
    Label lblResume;
    Dictionary<string, object> lastJob;

    // Documentos\CopyLightRay\ultima-tarea.json (en pruebas, una carpeta temporal: no pisa la real)
    static string JobFile { get { return Path.Combine(App.DataRoot, "ultima-tarea.json"); } }

    Control BuildResumeBar()
    {
        resumeBar = new Panel();
        resumeBar.Dock = DockStyle.Top;
        resumeBar.Height = 42;
        resumeBar.BackColor = Color.FromArgb(254, 243, 199);
        resumeBar.Padding = new Padding(16, 7, 16, 7);
        resumeBar.Visible = false;

        lblResume = new Label();
        lblResume.Dock = DockStyle.Fill;
        lblResume.TextAlign = ContentAlignment.MiddleLeft;
        lblResume.ForeColor = Color.FromArgb(120, 53, 15);
        lblResume.AutoEllipsis = true;
        lblResume.UseMnemonic = false;

        Button resume = new Button();
        resume.Text = L.T("Retomar");
        resume.Dock = DockStyle.Right;
        resume.Width = 110;
        resume.FlatStyle = FlatStyle.Flat;
        resume.FlatAppearance.BorderSize = 0;
        resume.BackColor = Theme.Amber;
        resume.ForeColor = Color.White;
        resume.Font = Theme.Bold;
        resume.Click += delegate { if (ApplyJob(lastJob)) resumeBar.Visible = false; };
        Panel gap = new Panel(); gap.Dock = DockStyle.Right; gap.Width = 8;
        Button discard = new Button();
        discard.Text = L.T("Descartar");
        discard.Dock = DockStyle.Right;
        discard.Width = 100;
        discard.FlatStyle = FlatStyle.Flat;
        discard.FlatAppearance.BorderColor = Theme.Amber;
        discard.Click += delegate { resumeBar.Visible = false; SaveJob("descartada"); };

        Tip(L.T("Carga origen, destino y opciones de esa tarea.\nAl iniciar, lo ya copiado no se vuelve a copiar."), resume);
        Tip(L.T("Oculta este aviso."), discard);
        resumeBar.Controls.Add(lblResume);
        resumeBar.Controls.Add(discard);
        resumeBar.Controls.Add(gap);
        resumeBar.Controls.Add(resume);
        return resumeBar;
    }

    void SaveJob(string status)
    {
        try
        {
            Dictionary<string, object> j = lastJob != null && status == "descartada" ? lastJob : CurrentJob();
            if (status != "descartada") j["startedAt"] = startedAt.ToString("yyyy-MM-dd HH:mm");
            j["status"] = status;
            j["updatedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            lastJob = j;
            File.WriteAllText(JobFile, Util.ToJson(j), Encoding.UTF8);
        }
        catch { } // no poder guardarla no debe frenar la copia
    }

    // Lo que está elegido ahora (para Retomar, Mis tareas y las recientes).
    Dictionary<string, object> CurrentJob()
    {
        Dictionary<string, object> j = new Dictionary<string, object>();
        j["srcRemote"] = src.RemoteName; j["srcPath"] = src.PathText;
        j["dstRemote"] = dst.RemoteName; j["dstPath"] = dst.PathText; j["subfolder"] = dst.UseSubfolder;
        j["op"] = op;
        j["transfers"] = cbTransfers.Text; j["bw"] = cbBw.Text; j["retries"] = (int)nuRetries.Value;
        j["checksum"] = chkChecksum.Checked; j["update"] = chkUpdate.Checked; j["log"] = chkLog.Checked;
        j["include"] = tbInclude.Text; j["exclude"] = tbExclude.Text; j["extra"] = tbExtra.Text;
        // otra PC por Discovery: qué PC (su clave) y qué carpeta, para volver a encontrarla
        foreach (string side in new[] { "src", "dst" })
        {
            string r = side == "src" ? src.RemoteName : dst.RemoteName;
            if (!Discovery.IsDiscoveryRemote(r)) continue;
            if (Discovery.KeyOf.ContainsKey(r)) j[side + "Key"] = Discovery.KeyOf[r];
            if (Discovery.FolderOf.ContainsKey(r)) j[side + "Folder"] = Discovery.FolderOf[r];
        }
        return j;
    }

    // ------------------------------------------------------------------ Mis tareas

    void ShowTasksMenu(Control anchor)
    {
        ContextMenuStrip m = new ContextMenuStrip();
        m.Font = Theme.Normal;
        ToolStripMenuItem save = new ToolStripMenuItem(L.T("💾  Guardar esta tarea..."));
        save.Enabled = !src.IsEmpty && !dst.IsEmpty && running == null;
        save.Click += delegate { SaveCurrentTask(); };
        m.Items.Add(save);
        m.Items.Add(new ToolStripSeparator());

        List<Dictionary<string, object>> saved = MyTasks.Saved();
        m.Items.Add(Caption(L.T("GUARDADAS")));
        if (saved.Count == 0) m.Items.Add(Caption(L.T("   (todavía ninguna: elegí origen y destino y tocá «Guardar esta tarea»)")));
        for (int i = 0; i < saved.Count && i < 15; i++)
        {
            Dictionary<string, object> j = saved[i];
            ToolStripMenuItem it = new ToolStripMenuItem("★  " + Util.Str(j, "name") + "     ·  " + OpName(Util.Str(j, "op")));
            it.ToolTipText = MyTasks.RouteText(j);
            it.Click += delegate { LoadTask(j, Util.Str(j, "name")); };
            m.Items.Add(it);
        }
        List<Dictionary<string, object>> recent = MyTasks.Recent();
        if (recent.Count > 0)
        {
            ToolStripSeparator sep = new ToolStripSeparator();
            ToolStripItem head = Caption(L.T("RECIENTES"));
            m.Items.Add(sep);
            m.Items.Add(head);
            List<ToolStripItem> rows = new List<ToolStripItem>();
            foreach (Dictionary<string, object> j in recent)
            {
                ToolStripItem row = RecentRow(m, j, delegate (ToolStripItem self)
                {
                    // ✕: sale de la lista y el menú sigue abierto
                    rows.Remove(self);
                    m.Items.Remove(self);
                    if (rows.Count == 0) { m.Items.Remove(head); m.Items.Remove(sep); }
                });
                rows.Add(row);
                m.Items.Add(row);
            }
        }
        m.Items.Add(new ToolStripSeparator());
        ToolStripMenuItem manage = new ToolStripMenuItem(L.T("Administrar mis tareas..."));
        manage.Enabled = saved.Count > 0;
        manage.Click += delegate
        {
            using (TasksForm f = new TasksForm(OpName))
                if (f.ShowDialog(this) == DialogResult.OK && f.Chosen != null) LoadTask(f.Chosen, Util.Str(f.Chosen, "name"));
        };
        m.Items.Add(manage);
        m.ShowItemToolTips = true;
        lastTasksMenu = m;
        m.Show(anchor, new Point(anchor.Width - m.PreferredSize.Width, anchor.Height));
    }

    ContextMenuStrip lastTasksMenu;
    Button tasksButton;

    // Una reciente: operación y cuándo; ORIGEN y DESTINO en renglones separados; ✕ a la derecha para quitarla.
    ToolStripItem RecentRow(ContextMenuStrip m, Dictionary<string, object> j, Action<ToolStripItem> removed)
    {
        int w = Util.Px(540), lineH = Util.Px(19);
        Panel p = new Panel();
        p.Size = new Size(w, Util.Px(66));
        p.BackColor = Theme.Card;
        p.Cursor = Cursors.Hand;
        // línea fina abajo: cada reciente queda separada de la siguiente
        p.Paint += delegate (object s, PaintEventArgs e)
        {
            using (Pen pen = new Pen(Theme.Border)) e.Graphics.DrawLine(pen, Util.Px(10), p.Height - 1, p.Width - Util.Px(10), p.Height - 1);
        };
        Label top = new Label();
        top.Text = OpName(Util.Str(j, "op")) + "  ·  " + MyTasks.When(Util.Str(j, "doneAt"));
        top.Font = Theme.Bold;
        top.SetBounds(Util.Px(10), Util.Px(4), w - Util.Px(60), lineH);
        List<Control> parts = new List<Control>();
        parts.AddRange(SideLabels(L.T("ORIGEN"), MyTasks.SideText(j, "src"), Theme.Blue, Util.Px(4) + lineH, w, lineH));
        parts.AddRange(SideLabels(L.T("DESTINO"), MyTasks.SideText(j, "dst"), Theme.Green, Util.Px(4) + 2 * lineH, w, lineH));
        Button x = new Button();
        x.Text = "✕";
        x.FlatStyle = FlatStyle.Flat;
        x.FlatAppearance.BorderSize = 0;
        x.FlatAppearance.MouseOverBackColor = Color.FromArgb(254, 226, 226);
        x.ForeColor = Theme.Muted;
        x.Font = Theme.Section;
        x.TabStop = false;
        x.SetBounds(w - Util.Px(40), Util.Px(16), Util.Px(32), Util.Px(32));
        tips.SetToolTip(x, L.T("Quitar de Recientes (no toca ningún archivo)"));
        p.Controls.Add(top); p.Controls.Add(x);
        foreach (Control c in parts) p.Controls.Add(c);
        parts.Add(p); parts.Add(top);

        ToolStripControlHost host = new ToolStripControlHost(p);
        host.AutoSize = false;
        host.Size = p.Size;
        host.Margin = new Padding(0, 1, 0, 1);
        host.Padding = Padding.Empty;
        EventHandler load = delegate { m.Close(); LoadTask(j, null); };
        EventHandler hover = delegate { p.BackColor = Color.FromArgb(239, 246, 255); };
        EventHandler leave = delegate { if (!p.ClientRectangle.Contains(p.PointToClient(Cursor.Position))) p.BackColor = Theme.Card; };
        foreach (Control c in parts)
        {
            c.Click += load;
            c.MouseEnter += hover;
            c.MouseLeave += leave;
        }
        tips.SetToolTip(p, L.T("Cargar esta tarea"));
        x.Click += delegate { MyTasks.RemoveRecent(j); removed(host); };
        return host;
    }

    // "ORIGEN" en color y la dirección al lado (con … si no entra; completa al pasar el mouse)
    Control[] SideLabels(string side, string where, Color c, int y, int w, int h)
    {
        Label s = new Label();
        s.Text = side;
        s.Font = Theme.Small;
        s.ForeColor = c;
        s.TextAlign = ContentAlignment.MiddleLeft;
        s.SetBounds(Util.Px(22), y, Util.Px(92), h);
        Label l = new Label();
        l.Text = where;
        l.Font = Theme.Normal;
        l.ForeColor = Theme.Text;
        l.AutoEllipsis = true;
        l.UseMnemonic = false;
        l.TextAlign = ContentAlignment.MiddleLeft;
        l.SetBounds(Util.Px(116), y, w - Util.Px(166), h);
        tips.SetToolTip(l, side + ": " + where);
        return new Control[] { s, l };
    }

    static ToolStripItem Caption(string text)
    {
        ToolStripMenuItem c = new ToolStripMenuItem(text);
        c.Enabled = false;
        c.Font = Theme.Small;
        return c;
    }

    void SaveCurrentTask()
    {
        string suggestion = OpName(op) + ": " + (src.IsRemote ? src.RemoteName : Path.GetFileName(src.PathText.TrimEnd('\\'))) + " → " +
            (dst.IsRemote ? dst.RemoteName : Path.GetFileName(dst.PathText.TrimEnd('\\')));
        using (NameDialog d = new NameDialog(L.T("Guardar tarea"), L.T("Nombre de la tarea (por ejemplo «Fotos del celular a Drive»):"), suggestion))
        {
            if (d.ShowDialog(this) != DialogResult.OK || d.Value == "") return;
            if (MyTasks.Exists(d.Value) && MessageBox.Show(this, L.T("Ya hay una tarea «") + d.Value + L.T("». ¿Reemplazarla?"), App.Name,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            MyTasks.Save(d.Value, CurrentJob());
            lblState.ForeColor = Theme.Green;
            lblState.Text = L.T("✓ Tarea guardada: «") + d.Value + L.T("». La encontrás en Mis tareas.");
        }
    }

    // Carga una tarea guardada o reciente (name = null: reciente). Si usa otra PC vinculada, la reconecta antes.
    void LoadTask(Dictionary<string, object> j, string name)
    {
        if (j == null || running != null) return;
        EnsureDiscovery(j, delegate
        {
            ApplyFields(j);
            lblState.ForeColor = Theme.Blue;
            lblState.Text = (name != null ? L.T("Tarea «") + name + L.T("» cargada") : L.T("Tarea reciente cargada")) +
                L.T(". Revisá origen, destino y opciones y tocá INICIAR.");
        });
    }

    // Las conexiones a otra PC (Discovery) no sobreviven al cierre del programa: con una PC vinculada se
    // reconecta sola (sin código); si no, se pide conectar desde Discovery.
    void EnsureDiscovery(Dictionary<string, object> j, Action then)
    {
        List<KnownPc> todo = new List<KnownPc>();
        foreach (string side in new[] { "src", "dst" })
        {
            string r = Util.Str(j, side + "Remote");
            if (!Discovery.IsDiscoveryRemote(r) || Discovery.IsDefined(r)) continue;
            KnownPc k = Linked.ForRemote(r, Util.Str(j, side + "Folder"), Util.Str(j, side + "Key"));
            if (k == null)
            {
                Alert(L.T("Esta tarea usa una carpeta de otra PC (") + r.Substring(4).ToUpperInvariant() +
                    L.T(") que no está vinculada. Conectala desde Discovery ⇄ con el código (dejá tildado «Recordar esta PC» para la próxima) y volvé a cargar la tarea."), MessageBoxIcon.Information);
                OpenDiscovery();
                return;
            }
            if (!todo.Exists(x => x.Remote == k.Remote)) todo.Add(k);
        }
        if (todo.Count == 0) { then(); return; }
        lblState.ForeColor = Theme.Teal;
        lblState.Text = L.T("Buscando ") + todo[0].Pc + L.T(" (PC vinculada) en la red...");
        Task.Factory.StartNew(delegate
        {
            string err = null;
            foreach (KnownPc k in todo) { err = Linked.Reconnect(k, 7000); if (err != null) break; }
            BeginInvoke((Action)delegate
            {
                if (err != null)
                {
                    lblState.ForeColor = Theme.Amber;
                    lblState.Text = err;
                    Alert(err, MessageBoxIcon.Information);
                    return;
                }
                LoadRemotes(delegate { then(); });
            });
        });
    }

    void CheckLastJob()
    {
        try
        {
            if (!File.Exists(JobFile)) return;
            lastJob = Util.ParseObject(File.ReadAllText(JobFile, Encoding.UTF8));
        }
        catch { return; }
        if (lastJob == null) return;
        string status = Util.Str(lastJob, "status");
        string why;
        if (status == "en curso") why = L.T("La última tarea quedó a medias");
        else if (status == "cancelada") why = L.T("La última tarea se canceló");
        else if (status == "con errores") why = L.T("La última tarea terminó con errores");
        else return;
        string from = Where(Util.Str(lastJob, "srcRemote"), Util.Str(lastJob, "srcPath"));
        string to = Where(Util.Str(lastJob, "dstRemote"), Util.Str(lastJob, "dstPath"));
        lblResume.Text = why + ":   " + OpName(Util.Str(lastJob, "op")) + "   " + from + "  ➜  " + to;
        new ToolTip().SetToolTip(lblResume, why + L.T(" (empezó ") + Util.Str(lastJob, "startedAt") + ").\n" +
            (status == "en curso" ? L.T("Puede ser un apagón, un reinicio o que se cerró el programa.\n") : "") +
            L.T("Al retomar, lo que ya se copió no se vuelve a copiar."));
        resumeBar.Visible = true;
    }

    static string Where(string remote, string path)
    {
        return remote == "" ? path : remote + ":" + path;
    }

    bool ApplyJob(Dictionary<string, object> j)
    {
        if (j == null || running != null) return false;
        // una conexión de Discovery no sobrevive al cierre del programa: se reconecta (PC vinculada) o se pide
        EnsureDiscovery(j, delegate
        {
            ApplyFields(j);
            lblState.ForeColor = Theme.Amber;
            lblState.Text = L.T("Tarea cargada. Esperá los chequeos de origen y destino y tocá INICIAR: sigue desde donde quedó.");
        });
        return true;
    }

    void ApplyFields(Dictionary<string, object> j)
    {
        src.SetLocation(Util.Str(j, "srcRemote"), Util.Str(j, "srcPath"));
        dst.SetLocation(Util.Str(j, "dstRemote"), Util.Str(j, "dstPath"));
        // tareas viejas no tienen la casilla: se respetan como eran (contenido suelto en el destino)
        dst.UseSubfolder = Util.Str(j, "subfolder") == "True";
        SelectOp(Util.Str(j, "op") == "" ? "copy" : Util.Str(j, "op"));
        cbTransfers.Text = Util.Str(j, "transfers");
        cbBw.Text = Util.Str(j, "bw");
        int r = (int)Util.Num(j, "retries");
        if (r >= 1 && r <= 20) nuRetries.Value = r;
        chkDry.Checked = false;
        chkChecksum.Checked = Util.Str(j, "checksum") == "True";
        chkUpdate.Checked = Util.Str(j, "update") == "True";
        chkLog.Checked = Util.Str(j, "log") != "False";
        tbInclude.Text = Util.Str(j, "include");
        tbExclude.Text = Util.Str(j, "exclude");
        tbExtra.Text = Util.Str(j, "extra");
        RefreshCommand();
    }

    // ------------------------------------------------------------------ versiones nuevas

    UpdateBar updateBar;

    void CheckUpdates()
    {
        bool automated = Array.IndexOf(testArgs, "--png") >= 0;
#if NOADMIN_TEST
        // --buscar-actualizacion: fuerza la consulta (con COPYLIGHTRAY_ACTUALIZAR apuntando a un manifiesto local)
        if (Array.IndexOf(testArgs, "--buscar-actualizacion") >= 0)
        {
            Updates.Auto = true;
            string err;
            Updates.Info i = Updates.Fetch(out err);
            Append("ACTUALIZACION: " + (err ?? (i != null && Updates.IsNewer(i.Version) ? "nueva " + i.Version : "al día")), Theme.LogText);
            if (i != null && Updates.IsNewer(i.Version)) updateBar.ShowUpdate(i);
            return;
        }
#endif
        if (automated) return;
        // la primera vez se pregunta (después de dejar ver la ventana un momento)
        if (Updates.Auto == null)
        {
            Timer t = new Timer();
            t.Interval = 1500;
            t.Tick += delegate { t.Stop(); Updates.AskOnce(this); Updates.CheckInBackground(this, delegate (Updates.Info i) { updateBar.ShowUpdate(i); }); };
            t.Start();
            return;
        }
        Updates.CheckInBackground(this, delegate (Updates.Info i) { updateBar.ShowUpdate(i); });
    }

    // ------------------------------------------------------------------ Discovery

    DiscoveryForm discovery;

    void OpenDiscovery()
    {
        OpenDiscovery(false);
    }

    void OpenDiscovery(bool minimized)
    {
        if (discovery != null && !discovery.IsDisposed)
        {
            if (minimized) return;
            if (discovery.WindowState == FormWindowState.Minimized) discovery.WindowState = FormWindowState.Normal;
            discovery.Activate();
            return;
        }
        discovery = new DiscoveryForm(UseDiscovered);
        discovery.StartPosition = FormStartPosition.CenterParent;
        if (minimized) discovery.WindowState = FormWindowState.Minimized;
        discovery.Show(this);
    }

    // «Compartir esta carpeta al abrir CopyLightRay» (por ejemplo, la PC donde se guardan los respaldos)
    void StartAutoShare()
    {
        if (Array.IndexOf(testArgs, "--png") >= 0 && Array.IndexOf(testArgs, "--compartir-al-abrir") < 0) return;
        if (!Linked.AutoShare || !Directory.Exists(Linked.LastFolder)) return;
        OpenDiscovery(true);
        discovery.AutoShare();
    }

    Button discButton;

    // el botón de Discovery avisa si esta PC está compartiendo (aunque la ventana esté minimizada)
    void ShowSharingState()
    {
        if (discButton == null) return;
        bool on = discovery != null && !discovery.IsDisposed && discovery.Sharing;
        string t = on ? L.T("Discovery ⇄  ● compartiendo") : L.T("Discovery ⇄");
        if (discButton.Text != t) discButton.Text = t;
    }

    // La carpeta de otra PC (ya conectada) queda elegida como origen o destino.
    void UseDiscovered(string remote, bool asSource, string display)
    {
        LocationPanel p = asSource ? src : dst, other = asSource ? dst : src;
        LoadRemotes(delegate
        {
            p.SetLocation(remote, "");
            // la otra punta no puede ser la misma PC: vuelve a «Esta PC» para elegir la carpeta local
            if (other.RemoteName == remote) other.SetLocation("", "");
            lblState.ForeColor = Theme.Teal;
            lblState.Text = (asSource ? L.T("ORIGEN: carpeta de ") : L.T("DESTINO: carpeta de ")) + display +
                L.T(". Elegí el otro lado y la operación, y tocá INICIAR.");
        });
    }

    // ------------------------------------------------------------------ estado

    void LoadRemotes()
    {
        LoadRemotes(null);
    }

    void LoadRemotes(Action then)
    {
        Task.Factory.StartNew(delegate
        {
            string o, e;
            Util.Run("listremotes --long", out o, out e, null);
            List<LocItem> list = new List<LocItem>();
            foreach (string line in o.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int c = line.IndexOf(':');
                if (c <= 0) continue;
                LocItem it = new LocItem();
                it.Name = line.Substring(0, c);
                it.Type = line.Substring(c + 1).Trim();
                list.Add(it);
            }
            BeginInvoke((Action)delegate { src.SetRemotes(list); dst.SetRemotes(list); if (then != null) then(); });
        });
    }

    // Desde el combo de origen o destino: crear la conexión y dejarla elegida ahí.
    void NewRemoteFor(LocationPanel p)
    {
        using (RemoteEditor ed = new RemoteEditor(null))
        {
            if (ed.ShowDialog(this) != DialogResult.OK || ed.CreatedName == null) return;
            string name = ed.CreatedName;
            LoadRemotes(delegate { p.SetLocation(name, ""); });
        }
    }

    // Google Drive con el asistente simple (navegador, sin consola).
    void NewDriveFor(LocationPanel p)
    {
        using (DriveConnectForm f = new DriveConnectForm())
        {
            f.ShowDialog(this);
            if (f.CreatedName == null) return;
            string name = f.CreatedName, result = f.ResultText;
            LoadRemotes(delegate
            {
                p.SetLocation(name, "");
                if (result != null)
                {
                    lblState.ForeColor = result.StartsWith("✓") ? Theme.Green : Theme.Amber;
                    lblState.Text = result;
                }
            });
        }
    }

    void SelectOp(string o)
    {
        op = o;
        foreach (OpCard c in cards) c.Selected = c.Op == o;
        bool check = o == "check", bi = o == "bisync";
        chkDownload.Visible = check;
        chkUpdate.Visible = !check && !bi;
        chkChecksum.Visible = !check && !bi;
        chkAccess.Visible = bi;
        chkDry.Enabled = !check;
        RefreshCommand();
    }

    string OpName(string o)
    {
        switch (o)
        {
            case "backup": return L.T("Backup con historial");
            case "clone": return L.T("Clonar");
            case "bisync": return L.T("Sincronizar (bidireccional)");
            case "move": return L.T("Mover");
            case "check": return L.T("Verificar");
            default: return L.T("Copiar");
        }
    }

    int Transfers
    {
        get
        {
            string s = cbTransfers.Text.Trim();
            int i = 0;
            while (i < s.Length && char.IsDigit(s[i])) i++;
            int n;
            if (!int.TryParse(s.Substring(0, i), out n) || n < 1) n = 4;
            return Math.Min(n, 256);
        }
    }

    // Nombre de la carpeta de origen (ej: "rclone-menu"); null si es un archivo o una raíz (D:\, celular:).
    string SourceFolderName
    {
        get
        {
            if (src.IsEmpty || src.IsFile) return null;
            string p = src.PathText.TrimEnd('\\', '/');
            int i = Math.Max(p.LastIndexOf('\\'), p.LastIndexOf('/'));
            string n = i >= 0 ? p.Substring(i + 1) : (src.IsRemote ? p : "");
            // la raíz de una carpeta compartida por Discovery se llama como esa carpeta en la otra PC
            if (n == "" && Discovery.FolderOf.ContainsKey(src.RemoteName)) n = Discovery.FolderOf[src.RemoteName];
            return n == "" || n.EndsWith(":") ? null : n;
        }
    }

    // rclone copia el CONTENIDO del origen. Con la casilla del destino, va adentro de una carpeta con su nombre.
    string DestPath
    {
        get
        {
            string d = dst.RclonePath, name = SourceFolderName;
            if (dst.IsEmpty || !dst.UseSubfolder || name == null) return d;
            string last = d.TrimEnd('\\', '/');
            int i = Math.Max(last.LastIndexOf('\\'), Math.Max(last.LastIndexOf('/'), last.LastIndexOf(':')));
            if (string.Equals(last.Substring(i + 1), name, StringComparison.OrdinalIgnoreCase)) return d; // ya termina en esa carpeta
            if (!dst.IsRemote) return Path.Combine(d, name);
            return d.EndsWith(":") ? d + name : d.TrimEnd('/') + "/" + name;
        }
    }

    string DestDisplay { get { return dst.IsEmpty ? dst.Display : DestPath == dst.RclonePath ? dst.Display : DestPath; } }

    string VersionsDir(string d)
    {
        if (!dst.IsRemote) return Path.Combine(d, "_versiones", stamp);
        return d.EndsWith(":") ? d + "_versiones/" + stamp : d.TrimEnd('/') + "/_versiones/" + stamp;
    }

    static void AddPatterns(List<string> a, string flag, string text)
    {
        foreach (string p in text.Split(','))
            if (p.Trim() != "") { a.Add(flag); a.Add(p.Trim()); }
    }

    List<string> BuildArgs(bool forBat)
    {
        List<string> a = new List<string>();
        a.Add(op == "backup" || op == "clone" ? "sync" : op);
        a.Add(src.RclonePath);
        a.Add(DestPath);
        if (op == "backup") { a.Add("--backup-dir"); a.Add(VersionsDir(DestPath)); }
        if (op == "bisync")
        {
            // valores seguros: si se corta, la próxima vez se recupera solo; si un archivo cambió en los dos lados
            // gana el más nuevo y el otro queda como archivo.conflict1; nunca borra más de la mitad de golpe
            a.Add("--workdir"); a.Add(Bisync.WorkDir);
            a.Add("--resilient"); a.Add("--recover");
            a.Add("--conflict-resolve"); a.Add("newer");
            a.Add("--conflict-loser"); a.Add("num");
            a.Add("--max-delete"); a.Add("50");
            a.Add("--create-empty-src-dirs");
            a.Add("--max-lock"); a.Add("2m"); // si algo corta la sincronización, el bloqueo vence solo
            if (chkAccess.Checked) a.Add("--check-access");
            if (!forBat && resyncMode != null) { a.Add("--resync"); a.Add("--resync-mode"); a.Add(resyncMode); }
        }
        // el historial de backups nunca se compara ni se borra
        if (op == "backup" || op == "clone" || op == "check" || op == "bisync")
        {
            a.Add("--exclude"); a.Add("/_versiones/**");
            // temporales de una copia cortada (apagón): rclone los reutiliza, no son archivos "de más"
            a.Add("--exclude"); a.Add("*.{{[0-9a-f]{8}}}.partial");
        }
        // Google Docs/Sheets no son archivos de verdad (no tienen tamaño ni checksum): al comparar o sincronizar
        // en los dos sentidos se saltean; al copiar desde Drive se bajan convertidos a Word/Excel.
        if ((op == "bisync" || op == "check") && (DriveSetup.IsDrive(src.RemoteType) || DriveSetup.IsDrive(dst.RemoteType)))
            a.Add("--drive-skip-gdocs");
        int n = Transfers;
        if (op == "check") { a.Add("--checkers"); a.Add(n.ToString()); }
        else
        {
            a.Add("--transfers"); a.Add(n.ToString());
            // "de a uno" de verdad, sin conexiones extra
            if (n <= 2 && !IsFtp) { a.Add("--checkers"); a.Add(n.ToString()); }
        }
        if (IsFtp)
        {
            // En FTP cada checker y cada transferencia es otra sesión en el servidor, y un celular corta
            // con "Maximum anonymous login limit". Primero se recorre todo y después se copia, con un tope
            // total de sesiones: así nunca pasa de simultáneos + 1 (lo que rclone pide para no trabarse).
            if (op != "check") { a.Add("--checkers"); a.Add(n.ToString()); }
            if (op == "bisync")
            {
                // bisync no usa --check-first: rclone pide transferencias + checkers + 1 para no trabarse
                a.Add("--ftp-concurrency"); a.Add((2 * n + 1).ToString());
            }
            else
            {
                a.Add("--check-first");
                a.Add("--ftp-concurrency"); a.Add((n + 1).ToString());
            }
        }
        string bw = cbBw.Text.Trim();
        if (bw != "" && !bw.StartsWith(L.T("Sin"))) { a.Add("--bwlimit"); a.Add(bw); }
        if (nuRetries.Value != 3) { a.Add("--retries"); a.Add(nuRetries.Value.ToString()); }
        if (op == "check")
        {
            if (chkDownload.Checked) a.Add("--download");
            if (!forBat && combinedFile != null) { a.Add("--combined"); a.Add(combinedFile); }
        }
        else
        {
            if (chkDry.Checked) a.Add("--dry-run");
            if (chkChecksum.Checked) a.Add("--checksum");
            if (chkUpdate.Checked) a.Add("--update");
        }
        AddPatterns(a, "--include", tbInclude.Text);
        AddPatterns(a, "--exclude", tbExclude.Text);
        a.AddRange(ConsoleMenu.SplitArgs(tbExtra.Text));
        if (forBat) a.Add("-P");
        return a;
    }

    void RefreshCommand()
    {
        if (tbCmd == null || src == null || dst == null) return;
        if (running == null) stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmm");
        bool file = src.IsFile;
        foreach (OpCard c in cards)
            c.Enabled = !(file && (c.Op == "backup" || c.Op == "clone" || c.Op == "bisync"));
        if (file && (op == "backup" || op == "clone" || op == "bisync")) { SelectOp("copy"); return; }

        dst.SetSubfolder(SourceFolderName);
        rowSrc.Text = src.Display;
        rowDst.Text = DestDisplay;
        string hint;
        switch (op)
        {
            case "backup": hint = L.T("Lo que se borre o reemplace en el destino queda en ") + VersionsDir(dst.IsEmpty ? L.T("DESTINO") : DestPath); break;
            case "clone": hint = L.T("Atención: todo lo que esté en el destino y no en el origen se va a BORRAR."); break;
            case "move": hint = L.T("Los archivos se borran del origen cuando terminan de copiarse."); break;
            case "check": hint = L.T("Solo compara: no copia ni borra nada."); break;
            case "bisync": hint = L.T("Los cambios y los BORRADOS de cada lado pasan al otro."); break;
            default: hint = L.T("No se borra nada en el destino."); break;
        }
        if (chkDry.Checked && op != "check") hint = L.T("SIMULACIÓN: muestra lo que haría, sin cambiar nada.   ") + hint;
        if (IsFtp) hint += L.T("   FTP: con muchos archivos chicos rinde más 8 simultáneos; si el servidor dice 'límite de conexiones', bajá a 4.");
        lblOpHint.Text = OpName(op).ToUpperInvariant() + "   ·   " + hint;
        lblOpHint.ForeColor = op == "clone" && !chkDry.Checked ? Theme.Amber : Theme.Muted;
        tbCmd.Text = src.IsEmpty || dst.IsEmpty ? L.T("Elegí el origen y el destino para ver el comando de rclone.") : "rclone " + ConsoleMenu.JoinArgs(BuildArgs(true));
        if (running == null)
            btnStart.Enabled = !src.IsEmpty && !dst.IsEmpty && src.Worst != Kind.Error && dst.Worst != Kind.Error;
    }

    void SetInputsEnabled(bool on)
    {
        src.Enabled = on;
        dst.Enabled = on;
        foreach (OpCard c in cards) c.Cursor = on ? Cursors.Hand : Cursors.Default;
        foreach (Control c in new Control[] { cbTransfers, cbBw, nuRetries, chkDry, chkLog, chkChecksum, chkUpdate, chkDownload, chkAccess, tbInclude, tbExclude, tbExtra })
            c.Enabled = on && (c != chkDry || op != "check");
        btnStart.Enabled = on;
        btnStop.Enabled = !on;
        btnPause.Enabled = !on;
        if (on) { paused = false; btnPause.Text = L.T("PAUSAR"); btnPause.BackColor = Color.FromArgb(203, 213, 225); }
    }

    // ------------------------------------------------------------------ ejecutar

    bool quiet; // pruebas: sin carteles

    void Start(bool skipConfirm)
    {
        if (running != null) return;
        string problem = CheckRoute();
        if (problem != null) { Alert(problem, MessageBoxIcon.Warning); return; }

        // Sincronizar: la primera vez con un par de carpetas hay que juntar los dos lados (resync)
        resyncMode = null;
        bool firstPass = false;
        if (op == "bisync")
        {
            if (Bisync.TooLong(src.RclonePath, DestPath))
            {
                Alert(L.T("Las rutas son demasiado largas para Sincronizar en los dos sentidos.\n\n") +
                    L.T("rclone guarda un archivo de control cuyo nombre lleva las dos rutas completas, y Windows ") +
                    L.T("no admite nombres de más de 255 caracteres. Usá carpetas con rutas más cortas."), MessageBoxIcon.Warning);
                return;
            }
            firstPass = bisyncNeedsResync || !Bisync.Known(src.RclonePath, DestPath);
            if (firstPass)
            {
                if (quiet) resyncMode = Arg("--resync-mode") ?? "newer";
                else
                    using (ResyncDialog d = new ResyncDialog(src.Display, DestDisplay, chkDry.Checked, bisyncNeedsResync))
                    {
                        if (d.ShowDialog(this) != DialogResult.OK) return;
                        resyncMode = d.Mode;
                    }
            }
        }

        if (!skipConfirm && !firstPass)
        {
            List<string> warns = new List<string>();
            if (src.Worst == Kind.Busy || dst.Worst == Kind.Busy) warns.Add(L.T("Todavía se están revisando el origen o el destino."));
            if (src.Worst == Kind.Warn) warns.Add(src.FirstProblem);
            if (dst.Worst == Kind.Warn) warns.Add(dst.FirstProblem);
            bool dangerous = !chkDry.Checked && (op == "clone" || op == "move" || op == "backup" || op == "bisync");
            if (warns.Count > 0 || dangerous)
            {
                StringBuilder m = new StringBuilder();
                m.AppendLine(L.T("ORIGEN:     ") + src.Display);
                m.AppendLine(L.T("DESTINO:    ") + DestDisplay);
                m.AppendLine(L.T("OPERACIÓN:  ") + OpName(op));
                m.AppendLine();
                if (op == "clone" && !chkDry.Checked) m.AppendLine(L.T("Se va a BORRAR del destino todo lo que no esté en el origen.\n"));
                if (op == "move" && !chkDry.Checked) m.AppendLine(L.T("Los archivos se van a BORRAR del origen después de copiarlos.\n"));
                if (op == "backup" && !chkDry.Checked) m.AppendLine(L.T("Lo que sobre o se reemplace en el destino se mueve a _versiones (no se pierde).\n"));
                if (op == "bisync" && !chkDry.Checked) m.AppendLine(L.T("Los cambios y los BORRADOS de cada lado pasan al otro.\n") +
                    L.T("Si un archivo cambió en los dos lados, gana el más nuevo y el otro queda como archivo.conflict1.\n"));
                foreach (string w in warns) m.AppendLine(L.T("Aviso: ") + w);
                if (dangerous) m.AppendLine(L.T("\nConsejo: tildá 'Simulación' primero para ver qué va a pasar."));
                m.AppendLine(L.T("\n¿Iniciar?"));
                if (MessageBox.Show(this, m.ToString(), L.T("Confirmar ") + OpName(op), MessageBoxButtons.YesNo,
                    dangerous ? MessageBoxIcon.Warning : MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            }
        }

        stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmm");
        combinedFile = op == "check" ? Path.Combine(Path.GetTempPath(), "rclonemenu-check-" + Guid.NewGuid().ToString("N") + ".txt") : null;
        // bisync: un bloqueo que dejó una sincronización cortada (apagón, Cancelar) se quita si su proceso ya no existe
        bool unlocked = op == "bisync" && Bisync.RemoveStaleLock(src.RclonePath, DestPath);
        // bisync necesita que las dos carpetas existan
        if (op == "bisync" && !chkDry.Checked)
        {
            string mo, me;
            Util.Run("mkdir " + ConsoleMenu.Quote(DestPath) + Util.Timeouts, out mo, out me, null);
        }
        List<string> a = BuildArgs(false);
        a.Add("--use-json-log");
        a.Add("--color"); a.Add("NEVER"); // sin códigos de color dentro del registro
        a.Add("--stats"); a.Add("1s");
        a.Add("--stats-log-level"); a.Add("NOTICE");
        a.Add("-v");

        log.Clear();
        lock (pending) pending.Clear();
        lnkReport.Visible = false;
        bar.Value = 0;
        lblPct.Text = "0%";
        lblDetail.Text = L.T("Preparando...");
        lblState.ForeColor = Theme.Blue;
        lblState.Text = (chkDry.Checked && op != "check" ? L.T("Simulando: ") : L.T("En curso: ")) + OpName(op) + "   " + src.Display + "  ➜  " + DestDisplay;
        lastStatsText = "";
        Append("rclone " + ConsoleMenu.JoinArgs(BuildArgs(true)), Theme.HeaderMuted);
        if (unlocked) Append(L.T("Se quitó el bloqueo que había dejado una sincronización cortada."), Color.FromArgb(147, 197, 253));
        Append("", Theme.LogText);

        ProcessStartInfo psi = new ProcessStartInfo(ConsoleMenu.rclone, ConsoleMenu.JoinArgs(a));
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardError = true;
        psi.RedirectStandardOutput = true;
        psi.StandardErrorEncoding = Encoding.UTF8;
        psi.StandardOutputEncoding = Encoding.UTF8;
        Process p = new Process();
        p.StartInfo = psi;
        p.EnableRaisingEvents = true;
        p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) HandleLine(e.Data); };
        p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) Append(e.Data, Theme.LogText); };
        p.Exited += delegate
        {
            // esperar a que lleguen las últimas líneas
            try { p.WaitForExit(); } catch { }
            BeginInvoke((Action)delegate { Finish(p.ExitCode); });
        };
        stopRequested = false;
        pausedTotal = TimeSpan.Zero;
        startedAt = DateTime.Now;
        running = p;
        gotStats = false;
        lastChecks = 0; copiedNew = 0; copiedReplaced = 0; lock (conflictFiles) conflictFiles.Clear();
        lock (shownHints) shownHints.Clear();
        bisyncNeedsResync = false;
        bisyncSafetyAbort = false;
        // que nada en segundo plano compita con la copia por conexiones al servidor
        src.CancelChecks();
        dst.CancelChecks();
        if (!(chkDry.Checked && op != "check") && op != "check") SaveJob("en curso");
        resumeBar.Visible = false;
        SetInputsEnabled(false);
        try
        {
            p.Start();
            p.BeginErrorReadLine();
            p.BeginOutputReadLine();
        }
        catch (Exception ex)
        {
            running = null;
            SetInputsEnabled(true);
            Alert(L.T("No se pudo iniciar rclone: ") + ex.Message, MessageBoxIcon.Error);
        }
    }

    string CheckRoute()
    {
        if (src.IsEmpty) return L.T("Falta elegir el ORIGEN.");
        if (dst.IsEmpty) return L.T("Falta elegir el DESTINO.");
        if (src.Worst == Kind.Error) return L.T("Hay un problema con el ORIGEN:\n\n") + src.FirstProblem;
        if (dst.Worst == Kind.Error) return L.T("Hay un problema con el DESTINO:\n\n") + dst.FirstProblem;
        if (!src.IsRemote && !dst.IsRemote)
        {
            string a = Norm(src.PathText), b = Norm(DestPath);
            if (a == b) return L.T("El origen y el destino son la misma carpeta.");
            if (op != "check" && b.StartsWith(a + "\\")) return L.T("El destino no puede estar adentro del origen.");
        }
        else if (src.IsRemote && dst.IsRemote && src.RemoteName == dst.RemoteName)
        {
            // Discovery: las dos puntas en la misma PC de la red no pasan nada entre las dos PCs (era un error fácil:
            // tocar «Usar como ORIGEN» y después «Usar como DESTINO» copiaba la carpeta dentro de sí misma)
            if (Discovery.IsDiscoveryRemote(src.RemoteName))
                return L.T("El origen y el destino son la misma PC (") + src.RemoteName +
                    L.T("). Para pasar archivos entre las dos PCs, elegí «Esta PC» del otro lado.");
            string a = src.PathText.Trim('/'), b = DestPath.Substring(dst.RemoteName.Length + 1).Trim('/');
            if (a == b) return L.T("El origen y el destino son la misma carpeta.");
            if (op != "check" && (a == "" || b.StartsWith(a + "/"))) return L.T("El destino no puede estar adentro del origen.");
        }
        return null;
    }

    static string Norm(string p)
    {
        try { return Path.GetFullPath(p).TrimEnd('\\').ToLowerInvariant(); } catch { return p.ToLowerInvariant(); }
    }

    void StopRun()
    {
        if (running == null) return;
        if (!quiet && MessageBox.Show(this, L.T("¿Cancelar la operación?\n\nLo que ya se copió queda en el destino; ") +
            L.T("si la volvés a iniciar, sigue desde donde quedó."), L.T("Cancelar"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        stopRequested = true;
        try { running.Kill(); } catch { } // matar funciona aunque esté en pausa
    }

    [System.Runtime.InteropServices.DllImport("ntdll.dll")]
    static extern int NtSuspendProcess(IntPtr process);
    [System.Runtime.InteropServices.DllImport("ntdll.dll")]
    static extern int NtResumeProcess(IntPtr process);

    // Pausa de verdad: congela rclone y al continuar sigue donde estaba (no recopia nada).
    void TogglePause()
    {
        if (running == null) return;
        try
        {
            if (!paused)
            {
                NtSuspendProcess(running.Handle);
                paused = true;
                pausedAt = DateTime.Now;
                btnPause.Text = L.T("CONTINUAR");
                btnPause.BackColor = Theme.Blue;
                lblState.ForeColor = Theme.Amber;
                lblState.Text = L.T("EN PAUSA   ·   ") + OpName(op) + "   " + src.Display + "  ➜  " + DestDisplay;
                Append(DateTime.Now.ToString("HH:mm:ss") + L.T("  En pausa"), Color.FromArgb(251, 191, 36));
            }
            else
            {
                NtResumeProcess(running.Handle);
                paused = false;
                pausedTotal += DateTime.Now - pausedAt;
                btnPause.Text = L.T("PAUSAR");
                btnPause.BackColor = Theme.Amber;
                lblState.ForeColor = Theme.Blue;
                lblState.Text = (chkDry.Checked && op != "check" ? L.T("Simulando: ") : L.T("En curso: ")) + OpName(op) + "   " + src.Display + "  ➜  " + DestDisplay;
                Append(DateTime.Now.ToString("HH:mm:ss") + L.T("  Continúa (estuvo en pausa ") + Util.Duration((DateTime.Now - pausedAt).TotalSeconds) + ")", Color.FromArgb(147, 197, 253));
            }
        }
        catch (Exception ex) { Append(L.T("No se pudo pausar: ") + ex.Message, Theme.Amber); }
    }

    void HandleLine(string line)
    {
        if (!line.StartsWith("{")) { Append(line, Theme.LogText); return; }
        Dictionary<string, object> d = Util.ParseObject(line);
        if (d == null) { Append(line, Theme.LogText); return; }
        object st;
        if (d.TryGetValue("stats", out st) && st is Dictionary<string, object>)
        {
            Dictionary<string, object> s = (Dictionary<string, object>)st;
            try { BeginInvoke((Action)delegate { ShowStats(s); }); } catch (InvalidOperationException) { }
            return;
        }
        string level = Util.Str(d, "level");
        // por si algún mensaje trae códigos de color de terminal
        string msg = System.Text.RegularExpressions.Regex.Replace(Util.Str(d, "msg"), "\x1b\\[[0-9;]*m", "");
        string obj = Util.Str(d, "object");
        if (op == "bisync")
        {
            // "cambió en los dos lados" solo es conflicto si después rclone no dice que quedaron iguales
            if (msg.Contains("New or changed in both paths") && msg.Contains(" - "))
                lock (conflictFiles) conflictFiles.Add(msg.Substring(msg.LastIndexOf(" - ") + 3).Trim());
            if (msg.StartsWith("Files are equal! Skipping:"))
                lock (conflictFiles) conflictFiles.Remove(msg.Substring(26).Trim());
            if (msg.Contains("Must run --resync")) bisyncNeedsResync = true;
            if (msg.Contains("too many deletes") || msg.Contains("Safety abort")) bisyncSafetyAbort = true;
        }
        if (obj.StartsWith("Local file system at ")) obj = "";
        string time = "";
        DateTime t;
        if (DateTime.TryParse(Util.Str(d, "time"), out t)) time = t.ToString("HH:mm:ss") + "  ";
        if (msg == "Copied (new)") System.Threading.Interlocked.Increment(ref copiedNew);
        if (msg == "Copied (replaced existing)") System.Threading.Interlocked.Increment(ref copiedReplaced);
        string friendly = Translate(msg);
        if (friendly == null) return;
        Color c = Theme.LogText;
        if (friendly.StartsWith(L.T("Nota:")) || friendly.StartsWith(L.T("ORIGEN")) || friendly.StartsWith(L.T("DESTINO")) || friendly.EndsWith("..."))
            c = Color.FromArgb(147, 197, 253);
        else if (friendly.StartsWith(L.T("DIFERENCIA")) || friendly.StartsWith(L.T("CONFLICTO")) || friendly.StartsWith(L.T("Se frenó"))) c = Color.FromArgb(251, 191, 36);
        else if (friendly.StartsWith(L.T("Sincronización completa")) || friendly.StartsWith(L.T("No hay cambios"))) c = Color.FromArgb(134, 239, 172);
        else if (level == "error" || level == "critical") { c = Color.FromArgb(248, 113, 113); friendly = "ERROR  " + friendly; }
        else if (level == "warning") c = Color.FromArgb(251, 191, 36);
        else if (friendly.StartsWith(L.T("Borrado")) || friendly.StartsWith(L.T("Se borraría"))) c = Color.FromArgb(251, 146, 60);
        else if (friendly.StartsWith(L.T("Copiado")) || friendly.StartsWith(L.T("Movido")) || friendly.StartsWith(L.T("Guardado"))) c = Color.FromArgb(134, 239, 172);
        else if (friendly.StartsWith(L.T("Se "))) c = Color.FromArgb(147, 197, 253);
        Append(time + (obj != "" ? obj + "   " : "") + friendly, c);
        // errores propios de Google Drive: la explicación una sola vez por tipo
        if (level == "error" || level == "critical" || level == "warning")
        {
            string why = DriveSetup.Explain(msg);
            if (why != null) lock (shownHints) if (!shownHints.Add(why)) why = null;
            if (why != null) Append("      ↳ " + why, Color.FromArgb(251, 191, 36));
        }
    }

    readonly HashSet<string> shownHints = new HashSet<string>();

    // Mensajes de rclone en castellano; null = ruido que no se muestra.
    string Translate(string msg)
    {
        string m = msg.Trim();
        if (op == "bisync")
        {
            string b;
            if (TranslateBisync(m, out b)) return b;
        }
        if (m.StartsWith("Set directory modification time") || m.StartsWith("Starting bandwidth limiter") ||
            m.StartsWith("Updated modification time") || m.StartsWith("There was nothing to transfer") ||
            m.StartsWith("Making map for") || m.StartsWith("Waiting for"))
            return null;
        if (m == "Moved into backup dir" && op == "backup") return null; // ya se mostró como "Moved (server-side)"
        if (m.StartsWith("Skipped ") && m.Contains("--dry-run"))
        {
            if (m.StartsWith("Skipped copy")) return L.T("Se copiaría");
            if (m.StartsWith("Skipped delete")) return L.T("Se borraría del destino");
            if (m.StartsWith("Skipped move")) return op == "backup" ? L.T("Se guardaría en _versiones") : L.T("Se movería");
            if (m.StartsWith("Skipped remove directory")) return L.T("Se borraría la carpeta");
            return null;
        }
        switch (m)
        {
            case "Copied (new)": return L.T("Copiado (nuevo)");
            case "Copied (replaced existing)": return L.T("Copiado (reemplazó al anterior)");
            case "Copied (server-side copy)": return L.T("Copiado (dentro del servidor)");
            case "Deleted": return L.T("Borrado del destino");
            case "Moved into backup dir": return L.T("Guardado en _versiones");
            case "Moved (server-side)": return op == "backup" ? L.T("Guardado en _versiones (versión anterior)") : L.T("Movido");
            case "Making directory": return L.T("Carpeta creada");
            case "Removing directory": return L.T("Carpeta borrada");
        }
        if (op == "check")
        {
            if (m.StartsWith("Using ") && m.Contains("hash")) return L.T("Comparando con ") + m.Split(' ')[1];
            // rclone lo marca como ERROR, pero solo avisa que uno de los lados (ej: FTP) no tiene checksums
            if (m.StartsWith("No common hash found"))
                return L.T("Nota: ") + (IsFtp ? L.T("FTP no tiene checksums") : L.T("origen y destino no tienen un checksum en común")) +
                    L.T(", así que se compara por tamaño. Para comparar el contenido tildá 'Comparar descargando'.");
            if (m.EndsWith("hashes could not be checked"))
                return L.T("Nota: ") + m.Split(' ')[0] + L.T(" archivos comparados solo por tamaño (sin checksum)");
            if (m.EndsWith("errors while checking") || m.StartsWith("Failed to check") || m.EndsWith("files missing")) return null;
            if (m.StartsWith("file not in")) return L.T("DIFERENCIA  falta en ") + (m.ToLowerInvariant().TrimEnd('/').EndsWith(SideHint(src)) ? L.T("el ORIGEN (sobra en el destino)") : L.T("el DESTINO"));
            if (m.Contains("differ") && !m.Contains("differences")) return L.T("DIFERENCIA  distinto (") + (m.StartsWith("sizes") ? L.T("tamaño") : L.T("contenido")) + ")";
        }
        if (m.EndsWith("matching files")) return m.Replace("matching files", L.T("archivos iguales"));
        if (m.EndsWith("differences found")) return m.Replace("Failed to check:", "").Replace("differences found", L.T("diferencias encontradas")).Trim();
        if (m.EndsWith("files missing")) return m.Replace("files missing", L.T("archivos faltan del otro lado"));
        if (m.Contains("not in")) return m;
        return m;
    }

    // Cómo aparece esa ubicación al final de los mensajes de rclone ("file not in ... /carpeta").
    static string SideHint(LocationPanel p)
    {
        string s = p.IsRemote ? p.PathText : p.PathText.Replace('\\', '/');
        return s.TrimEnd('/').ToLowerInvariant();
    }

    // bisync habla de "Path1" y "Path2" y arma frases propias: se pasan a castellano y a ORIGEN / DESTINO.
    // Devuelve true si el mensaje es de bisync (text = null para no mostrarlo).
    static readonly System.Text.RegularExpressions.Regex reSide =
        new System.Text.RegularExpressions.Regex(@"^- (Path1|Path2) (.+?) - (.+)$");
    static readonly System.Text.RegularExpressions.Regex reChanges =
        new System.Text.RegularExpressions.Regex(@"^(Path1|Path2): +(\d+) changes: +(\d+) new, +(\d+) modified, +(\d+) deleted");

    static string Side(string p) { return p == "Path1" ? L.T("ORIGEN") : L.T("DESTINO"); }

    static bool TranslateBisync(string m, out string text)
    {
        text = null;
        string name = m.Contains(" - ") ? System.IO.Path.GetFileName(m.Substring(m.LastIndexOf(" - ") + 3).TrimEnd('\\', '/')) : "";
        if (m.StartsWith("- WARNING New or changed in both paths"))
        { text = L.T("CONFLICTO   ") + name + L.T(" cambió en los dos lados"); return true; }
        if (m.StartsWith("Empty current Path1 listing") || m.StartsWith("Empty current Path2 listing"))
        {
            text = L.T("Se frenó por seguridad: el ") + Side(m.Contains("Path1") ? "Path1" : "Path2") +
                L.T(" está vacío (¿se desconectó, se borró o no se montó?). Sincronizar así borraría todo del otro lado. No se cambió nada.");
            return true;
        }
        System.Text.RegularExpressions.Match x = reSide.Match(m);
        if (x.Success)
        {
            string what = x.Groups[2].Value, side = Side(x.Groups[1].Value);
            if (what.StartsWith("File is new")) text = side + L.T("   nuevo:  ") + name;
            else if (what.StartsWith("File changed")) text = side + L.T("   cambió:  ") + name;
            else if (what.StartsWith("File was deleted")) text = side + L.T("   borrado:  ") + name;
            else if (what.StartsWith("Renaming")) text = L.T("      la versión del ") + side + L.T(" se guarda como copia (.conflict)");
            return true; // las colas internas ("Queue copy", "Do queued copies"...) no se muestran
        }
        x = reChanges.Match(m);
        if (x.Success)
        {
            text = Side(x.Groups[1].Value) + ": " + x.Groups[2].Value + L.T(" cambios  (") + x.Groups[3].Value + L.T(" nuevos, ") +
                x.Groups[4].Value + L.T(" modificados, ") + x.Groups[5].Value + L.T(" borrados)");
            return true;
        }
        if (m.StartsWith("The winner is:")) { text = L.T("      gana el del ") + Side(m.Substring(14).Trim()); return true; }
        if (m.StartsWith("Moved (server-side) to:")) { text = L.T("renombrado a ") + m.Substring(23).Trim(); return true; }
        if (m == "Bisync successful") { text = L.T("Sincronización completa ✔"); return true; }
        if (m.StartsWith("No changes found")) { text = L.T("No hay cambios: las dos carpetas ya estaban iguales"); return true; }
        if (m.StartsWith("Building Path1 and Path2 listings")) { text = L.T("Leyendo los dos lados..."); return true; }
        if (m.StartsWith("Path1 checking for diffs") || m.StartsWith("Path2 checking for diffs"))
        { text = L.T("Buscando cambios en el ") + Side(m.Substring(0, 5)) + "..."; return true; }
        if (m.StartsWith("Applying changes")) { text = L.T("Aplicando cambios..."); return true; }
        if (m.StartsWith("Copying Path2 files to Path1")) { text = L.T("Primera pasada: lo que solo está en el DESTINO va al ORIGEN..."); return true; }
        if (m.StartsWith("Resynching Path1 to Path2")) { text = L.T("Primera pasada: lo del ORIGEN va al DESTINO..."); return true; }
        if (m.Contains("Must run --resync"))
        { text = L.T("Se frenó: hace falta repetir la primera pasada. Al volver a INICIAR se va a ofrecer."); return true; }
        if (m.Contains("too many deletes") || m.Contains("Safety abort"))
        { text = L.T("Se frenó por seguridad: iba a borrar más de la mitad de los archivos de un lado. Revisá las carpetas; si es correcto, agregá --force en Extra."); return true; }
        if (m.StartsWith("Bisync aborted") || m.StartsWith("Bisync critical error"))
        { text = L.T("Se frenó la sincronización: ") + m; return true; }
        if (m.StartsWith("Files are equal! Skipping")) { text = L.T("      los dos lados ya eran iguales: no es un conflicto"); return true; }
        if (m.StartsWith("Checking potential conflicts") || m.StartsWith("Finished checking the potential conflicts") ||
            m.EndsWith("differences found") || m.EndsWith("identical files") || m.EndsWith("matching files")) return true;
        if (m.StartsWith("Synching Path1") || m.StartsWith("Setting --ignore-listing-checksum") || m.StartsWith("Bisyncing with") ||
            m.StartsWith("Updating listings") || m.StartsWith("Validating listings") || m.StartsWith("(Modified:") ||
            m.Contains("is newer. Path1:") || m.Contains("is older. Path1:") || m.StartsWith("Resync updating listings") ||
            m.StartsWith("Do queued copies") || m.StartsWith("Bisync is EXPERIMENTAL"))
            return true;
        return false;
    }

    // rclone no informa nada hasta conectarse con los dos lados: que se vea que está esperando.
    bool gotStats;
    int lastChecks, copiedNew, copiedReplaced; // para el resumen final
    void ShowConnecting()
    {
        if (running == null || gotStats || paused) return;
        int secs = (int)(DateTime.Now - startedAt - pausedTotal).TotalSeconds;
        string who = src.IsRemote ? src.RemoteName + ":" : dst.IsRemote ? dst.RemoteName + ":" : L.T("las carpetas");
        lblDetail.Text = L.T("Conectando con ") + who + "...  " + secs + " s" +
            (secs >= 20 ? L.T("      ¿Tarda? Revisá que el servidor esté prendido y en la misma red (un celular puede apagar el FTP al bloquear la pantalla).") : "");
    }

    bool IsFtp { get { return src.RemoteType == "ftp" || dst.RemoteType == "ftp"; } }

    void ShowStats(Dictionary<string, object> s)
    {
        if (running == null) return;
        gotStats = true;
        double bytes = Util.Num(s, "bytes"), total = Util.Num(s, "totalBytes");
        double speed = Util.Num(s, "speed"), eta = Util.Num(s, "eta");
        double tr = Util.Num(s, "transfers"), ttr = Util.Num(s, "totalTransfers");
        double ch = Util.Num(s, "checks"), tch = Util.Num(s, "totalChecks");
        lastChecks = (int)ch;
        double errors = Util.Num(s, "errors"), deletes = Util.Num(s, "deletes"), elapsed = Util.Num(s, "elapsedTime");
        double frac;
        if (op == "check") frac = tch > 0 ? ch / tch : 0;
        else if (total > 0) frac = bytes / total;
        else if (ttr > 0) frac = tr / ttr;
        else frac = tch > 0 ? ch / tch : 0;
        frac = Math.Max(0, Math.Min(1, frac));
        bar.Value = (int)(frac * 1000);
        lblPct.Text = (frac * 100).ToString("0") + "%";
        StringBuilder sb = new StringBuilder();
        if (op == "check")
            sb.Append(L.T("Comparados ") + ch.ToString("N0") + L.T(" de ") + tch.ToString("N0"));
        else
        {
            sb.Append(Util.Bytes(speed) + "/s");
            sb.Append(L.T("   ·   Restan ") + (eta >= 0 ? Util.Duration(eta) : "-"));
            sb.Append(L.T("   ·   Archivos ") + tr.ToString("N0") + L.T(" de ") + ttr.ToString("N0"));
            // con miles de archivos chicos importa más esto que los MB/s
            if (elapsed > 5 && tr > 0) sb.Append(" (" + (tr / elapsed).ToString(tr / elapsed < 10 ? "0.0" : "0") + "/s)");
            sb.Append("   ·   " + Util.Bytes(bytes) + L.T(" de ") + Util.Bytes(total));
            if (ch > 0) sb.Append(L.T("   ·   Revisados ") + ch.ToString("N0"));
            if (deletes > 0) sb.Append((chkDry.Checked ? L.T("   ·   Se borrarían ") : L.T("   ·   Borrados ")) + deletes.ToString("N0"));
        }
        sb.Append(L.T("   ·   Errores ") + errors.ToString("N0"));
        sb.Append(L.T("   ·   Tiempo ") + Util.Duration(elapsed));
        lblDetail.Text = sb.ToString();
        lastStatsText = sb.ToString();
    }

    void Finish(int code)
    {
        if (running == null) return;
        running = null;
        FlushLog();
        TimeSpan took = DateTime.Now - startedAt - pausedTotal;
        SetInputsEnabled(true);
        RefreshCommand();

        Color color; string text;
        if (stopRequested) { color = Theme.Amber; text = L.T("Cancelado. Si lo volvés a iniciar, sigue desde donde quedó."); }
        else if (code == 0)
        {
            color = Theme.Green;
            bar.Value = 1000; lblPct.Text = "100%";
            text = (chkDry.Checked && op != "check" ? L.T("Simulación terminada") : op == "check" ? L.T("Verificación OK: origen y destino coinciden") :
                op == "bisync" ? (resyncMode != null ? L.T("Primera sincronización completa") : L.T("Sincronización completa")) : L.T("Terminado")) +
                L.T("  en ") + Util.Duration(took.TotalSeconds);
            if (op == "bisync")
            {
                text += L.T("   ·   Copiados ") + (copiedNew + copiedReplaced).ToString("N0");
                if (conflicts > 0)
                {
                    color = Theme.Amber;
                    text += L.T("   ·   Conflictos ") + conflicts + L.T(" (quedaron las dos versiones: revisá los archivos .conflict)");
                }
                // ya hubo primera pasada para este par: la próxima vez es una sincronización normal
                if (resyncMode != null && !chkDry.Checked) Bisync.Remember(src.RclonePath, DestPath);
            }
            else if (op == "move" && copiedNew + copiedReplaced == 0) { } // movió carpetas enteras de un golpe: no hay archivo por archivo
        else if (op != "check" && !chkDry.Checked)
            {
                // rclone no anota los archivos que ya estaban iguales: se dice cuántos fueron
                int same = Math.Max(0, lastChecks - copiedReplaced);
                text += L.T("   ·   Copiados ") + (copiedNew + copiedReplaced).ToString("N0") + L.T("   ·   Ya estaban iguales ") + same.ToString("N0");
                if (copiedNew + copiedReplaced == 0 && same > 0) text += L.T(" (no hacía falta copiar nada)");
            }
        }
        else if (op == "check" && code == 1) { color = Theme.Amber; text = L.T("Verificación terminada: HAY DIFERENCIAS"); }
        else if (op == "bisync" && bisyncNeedsResync)
        {
            color = Theme.Amber;
            text = L.T("Sincronización frenada: hace falta repetir la primera pasada. Tocá INICIAR y se va a ofrecer.");
            Bisync.Forget(src.RclonePath, DestPath);
        }
        else if (op == "bisync" && bisyncSafetyAbort)
        {
            color = Theme.Amber;
            text = L.T("Se frenó por seguridad: iba a borrar más de la mitad de los archivos de un lado. No se borró nada. Revisá las dos carpetas; si está bien, agregá --force en Extra rclone.");
        }
        else { color = Theme.Red; text = L.T("Terminó con errores (código ") + code + L.T("). Revisá el registro."); }
        lblState.ForeColor = color;
        lblState.Text = text;
        Append("", Theme.LogText);
        Append(text, color == Theme.Red ? Color.FromArgb(248, 113, 113) : color == Theme.Amber ? Color.FromArgb(251, 191, 36) : Color.FromArgb(134, 239, 172));

        if (stopRequested && op != "check" && !chkDry.Checked) CleanPartials(DestPath);
        if (op == "check" && combinedFile != null && File.Exists(combinedFile)) ShowCheckReport();
        if (!(chkDry.Checked && op != "check") && op != "check")
            SaveJob(stopRequested ? "cancelada" : code == 0 ? "terminada" : "con errores");
        // queda en Mis tareas › Recientes (las simulaciones no)
        if (!(chkDry.Checked && op != "check") && !stopRequested) MyTasks.AddRecent(CurrentJob());
        if (chkLog.Checked) SaveLog();
        FlushLog();
        if (testArgs != null && Array.IndexOf(testArgs, "--png") >= 0) TestCapture();
    }

    // Al cancelar, rclone no llega a borrar sus temporales "archivo.1a2b3c4d.partial": se borran acá.
    // El filtro solo toca ese formato exacto, nunca archivos del usuario.
    void CleanPartials(string target)
    {
        Append(L.T("Limpiando archivos a medio copiar..."), Theme.HeaderMuted);
        btnStart.Enabled = false;
        Task.Factory.StartNew(delegate
        {
            string o, e;
            int code = Util.Run("delete " + ConsoleMenu.Quote(target) + " --include \"*.{{[0-9a-f]{8}}}.partial\" -v" + Util.Timeouts, out o, out e, null);
            int n = 0;
            foreach (string l in e.Split('\n')) if (l.Contains("Deleted")) n++;
            try
            {
                BeginInvoke((Action)delegate
                {
                    Append(code == 0 ? (n == 0 ? L.T("No quedaron archivos a medio copiar.") : L.T("Listo: se borraron ") + n + L.T(" archivos a medio copiar."))
                        : L.T("No se pudieron limpiar los temporales: ") + ConsoleMenu.ExplainError(e, dst.RemoteName), Theme.HeaderMuted);
                    FlushLog();
                    RefreshCommand();
                });
            }
            catch (InvalidOperationException) { }
        });
    }

    // Resumen de --combined: "= iguales, - solo en origen, + solo en destino, * distintos, ! error".
    void ShowCheckReport()
    {
        int eq = 0, onlySrc = 0, onlyDst = 0, diff = 0, err = 0;
        StringBuilder r = new StringBuilder();
        r.AppendLine(L.T("Verificación  ") + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        r.AppendLine(L.T("ORIGEN:   ") + src.Display);
        r.AppendLine(L.T("DESTINO:  ") + DestDisplay);
        r.AppendLine();
        r.AppendLine(L.T("=  igual en los dos      +  falta en el destino      -  sobra en el destino (no está en el origen)      *  distinto      !  error"));
        r.AppendLine();
        foreach (string line in File.ReadAllLines(combinedFile, Encoding.UTF8))
        {
            if (line.Length < 2) continue;
            switch (line[0])
            {
                case '=': eq++; continue; // los iguales no van al informe
                case '+': onlySrc++; break; // falta en el destino
                case '-': onlyDst++; break; // falta en el origen
                case '*': diff++; break;
                case '!': err++; break;
            }
            r.AppendLine(line);
        }
        try { File.Delete(combinedFile); } catch { }
        string summary = L.T("Iguales ") + eq.ToString("N0") + L.T("   ·   Faltan en destino ") + onlySrc.ToString("N0") +
            L.T("   ·   Sobran en destino ") + onlyDst.ToString("N0") + L.T("   ·   Distintos ") + diff.ToString("N0") + L.T("   ·   Errores ") + err.ToString("N0");
        lblDetail.Text = summary;
        Append(summary, Theme.HeaderText);
        if (onlySrc + onlyDst + diff + err > 0)
        {
            string file = Path.Combine(DataDir("informes"), "verificacion-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
            File.WriteAllText(file, r.ToString(), Encoding.UTF8);
            lnkReport.Text = L.T("Ver lista de diferencias");
            lnkReport.Tag = file;
            lnkReport.Visible = true;
        }
    }

    void SaveLog()
    {
        try
        {
            string file = Path.Combine(DataDir("registros"), op + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(L.T("ORIGEN:    ") + src.Display);
            sb.AppendLine(L.T("DESTINO:   ") + DestDisplay);
            sb.AppendLine(L.T("OPERACIÓN: ") + OpName(op));
            sb.AppendLine(lastStatsText);
            sb.AppendLine();
            sb.Append(log.Text);
            File.WriteAllText(file, sb.ToString(), Encoding.UTF8);
            if (!lnkReport.Visible)
            {
                lnkReport.Text = L.T("Abrir registro");
                lnkReport.Tag = file;
                lnkReport.Visible = true;
            }
        }
        catch (Exception ex) { Append(L.T("No se pudo guardar el registro: ") + ex.Message, Theme.Amber); }
    }

    static string DataDir(string sub)
    {
        return App.DataDir(sub);
    }

    static void OpenFile(string f)
    {
        try { Process.Start(new ProcessStartInfo(f) { UseShellExecute = true }); } catch { }
    }

    void Append(string text, Color c)
    {
        lock (pending) pending.Add(new KeyValuePair<string, Color>(text, c));
    }

    void FlushLog()
    {
        List<KeyValuePair<string, Color>> items;
        lock (pending)
        {
            if (pending.Count == 0) return;
            items = new List<KeyValuePair<string, Color>>(pending);
            pending.Clear();
        }
        // demasiadas líneas ponen lenta la ventana: se conservan las últimas 4000
        if (log.Lines.Length > 4000)
        {
            log.Select(0, log.GetFirstCharIndexFromLine(1000));
            log.SelectedText = "";
        }
        foreach (KeyValuePair<string, Color> it in items)
        {
            log.SelectionStart = log.TextLength;
            log.SelectionLength = 0;
            log.SelectionColor = it.Value;
            log.AppendText(it.Key + "\n");
        }
        log.SelectionStart = log.TextLength;
        log.ScrollToCaret();
    }

    // ------------------------------------------------------------------ otras acciones

    void SaveBat()
    {
        if (src.IsEmpty || dst.IsEmpty) { Alert(L.T("Elegí origen y destino primero."), MessageBoxIcon.Information); return; }
        if (Discovery.IsDiscoveryRemote(src.RemoteName) || Discovery.IsDiscoveryRemote(dst.RemoteName))
        {
            Alert(L.T("Una conexión de Discovery dura solo mientras la otra PC comparte, y el código cambia cada vez: no se puede guardar en un .bat.\nPara repetir la tarea, volvé a conectar desde Discovery."), MessageBoxIcon.Information);
            return;
        }
        List<string> a = BuildArgs(true);
        string pre = null;
        if (op == "backup")
        {
            // en el .bat la carpeta de versiones toma la fecha del momento en que se ejecuta
            int i = a.IndexOf("--backup-dir");
            a[i + 1] = a[i + 1].Replace(stamp, "__FECHA__");
            pre = "for /f %%i in ('powershell -NoProfile -Command \"Get-Date -Format yyyy-MM-dd_HHmm\"') do set FECHA=%%i";
        }
        string argsLine = ConsoleMenu.JoinArgs(a).Replace("%", "%%").Replace("__FECHA__", "%FECHA%");
        string from = src.PathText.TrimEnd('\\', '/');
        int cut = Math.Max(from.LastIndexOf('\\'), from.LastIndexOf('/'));
        string label = (cut >= 0 ? from.Substring(cut + 1) : from).Replace(":", "");
        if (label == "") label = src.IsRemote ? src.RemoteName : "raiz";
        string path = ConsoleMenu.WriteBat(App.Name + "-" + op + "-" + label + "-" + DateTime.Now.ToString("yyyyMMdd-HHmm"),
            OpName(op) + ": " + src.Display + "  ->  " + DestDisplay, argsLine, pre);
        if (quiet) { Append(L.T("Tarea guardada en ") + path, Theme.HeaderMuted); return; }
        if (MessageBox.Show(this, L.T("Tarea guardada en la carpeta del programa:\n\n") + path +
            L.T("\n\nCon doble clic se repite. Si llevás la carpeta a otra PC, el .bat busca rclone.exe al lado suyo ") +
            L.T("o donde ") + App.Name + L.T(" lo prepara en esa PC.\n\n¿Abrir la carpeta?"), L.T("Guardar .bat"),
            MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
            Process.Start("explorer.exe", "/select,\"" + path + "\"");
    }

    void OpenConsoleMenu()
    {
        ProcessStartInfo psi = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--consola");
        psi.UseShellExecute = true;
        try
        {
            Process p = Process.Start(psi);
            p.EnableRaisingEvents = true;
            p.Exited += delegate { try { BeginInvoke((Action)delegate { LoadRemotes(); }); } catch { } };
        }
        catch (Exception ex) { Alert(L.T("No se pudo abrir el menú de conexiones: ") + ex.Message, MessageBoxIcon.Error); }
    }

    void OnClosing(object sender, FormClosingEventArgs e)
    {
        if (running == null) return;
        if (!quiet && MessageBox.Show(this, L.T("Hay una operación en curso. ¿Detenerla y salir?"), L.T("Salir"),
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) { e.Cancel = true; return; }
        try { running.Kill(); } catch { }
    }

    void Alert(string text, MessageBoxIcon icon)
    {
        if (quiet) { Append(L.T("AVISO: ") + text, Theme.Amber); return; }
        MessageBox.Show(this, text, App.Name, MessageBoxButtons.OK, icon);
    }

    // ------------------------------------------------------------------ pruebas automáticas (solo -Test)

    void RunTestHooks()
    {
#if NOADMIN_TEST
        // --src [remoto|]ruta --dst [remoto|]ruta --op copy --sim 1 --dry --png salida.png [--auto]
        string sSrc = Arg("--src"), sDst = Arg("--dst"), sOp = Arg("--op"), sSim = Arg("--sim");
        if (Arg("--png") == null) return;
        if (Arg("--editor") != null) { TestEditor(); return; }
        if (Arg("--ventana") != null) { TestWindow(Arg("--ventana")); return; }
        if (Arg("--discovery-compartir") != null) { TestDiscoveryShare(); return; }
        if (Array.IndexOf(testArgs, "--menu-tareas") >= 0) { TestTasksMenu(); return; }
        quiet = true;
        Location = new Point(-20000, -20000); // fuera de la pantalla para no molestar
        WindowState = FormWindowState.Normal;
        Size = new Size(Arg("--ancho") != null ? int.Parse(Arg("--ancho")) : 1536, 816);
        if (Arg("--discovery-conectar") != null) TestDiscoveryConnect(delegate { TestFlow(sSrc, sDst, sOp, sSim); });
        else TestFlow(sSrc, sDst, sOp, sSim);
#endif
    }

#if NOADMIN_TEST
    // --menu-tareas --png salida.png [--quitar-reciente]: abre «Mis tareas», lo captura; con --quitar-reciente toca
    // la ✕ de la primera reciente y vuelve a capturar (salida.png.despues.png). En salida.png.txt, las recientes.
    void TestTasksMenu()
    {
        int ticks = 0;
        Timer t = new Timer();
        t.Interval = 700;
        t.Tick += delegate
        {
            ticks++;
            if (ticks == 2) ShowTasksMenu(tasksButton);
            if (ticks == 3) SnapControl(lastTasksMenu, Arg("--png"));
            if (ticks == 4 && Array.IndexOf(testArgs, "--quitar-reciente") >= 0)
                foreach (ToolStripItem it in lastTasksMenu.Items)
                {
                    ToolStripControlHost h = it as ToolStripControlHost;
                    if (h == null) continue;
                    foreach (Control c in h.Control.Controls) { Button b = c as Button; if (b != null) { b.PerformClick(); break; } }
                    break;
                }
            if (ticks == 5)
            {
                if (Array.IndexOf(testArgs, "--quitar-reciente") >= 0) SnapControl(lastTasksMenu, Arg("--png") + ".despues.png");
                StringBuilder sb = new StringBuilder("ABIERTO=" + lastTasksMenu.Visible + "\n");
                foreach (Dictionary<string, object> j in MyTasks.Recent()) sb.AppendLine(MyTasks.RouteText(j));
                File.WriteAllText(Arg("--png") + ".txt", sb.ToString(), Encoding.UTF8);
                t.Stop();
                lastTasksMenu.Close();
                Close();
            }
        };
        t.Start();
    }

    static void SnapControl(Control c, string png)
    {
        using (Bitmap b = new Bitmap(c.Width, c.Height))
        {
            using (Graphics g = Graphics.FromImage(b))
            {
                IntPtr dc = g.GetHdc();
                PrintWindow(c.Handle, dc, 2);
                g.ReleaseHdc(dc);
            }
            b.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    // --discovery-compartir carpeta [--rw] [--segundos 60] --png salida.png: comparte, captura a los 4 s y sigue
    // compartiendo hasta que pasan los segundos; al final deja el registro de actividad en salida.png.txt.
    void TestDiscoveryShare()
    {
        Hide();
        DiscoveryForm d = new DiscoveryForm(UseDiscovered);
        d.StartPosition = FormStartPosition.Manual;
        d.Location = new Point(-20000, -20000);
        d.Show();
        // --como-usuario: con el botón «Empezar a compartir» (pasa por la confirmación de red pública)
        if (Array.IndexOf(testArgs, "--como-usuario") >= 0) d.TestShareUi(Arg("--discovery-compartir"));
        else d.TestShare(Arg("--discovery-compartir"), Array.IndexOf(testArgs, "--rw") >= 0);
        int seconds = Arg("--segundos") != null ? int.Parse(Arg("--segundos")) : 60, ticks = 0;
        Timer t = new Timer();
        t.Interval = 1000;
        t.Tick += delegate
        {
            ticks++;
            if (ticks == 4) Snap(d, Arg("--png"));
            if (ticks < seconds && !File.Exists(Arg("--png") + ".fin")) return;
            t.Stop();
            Snap(d, Arg("--png") + ".final.png");
            File.WriteAllText(Arg("--png") + ".txt", d.TestStatus, Encoding.UTF8);
            d.TestStopSharing();
            d.Close();
            Close();
        };
        t.Start();
    }

    // --discovery-conectar CODIGO [--como origen|destino] [--png-discovery captura.png]: espera la otra PC, conecta,
    // la elige como origen o destino y sigue con la prueba normal (--src o --dst para el otro lado, --op, --auto...).
    void TestDiscoveryConnect(Action then)
    {
        DiscoveryForm d = new DiscoveryForm(UseDiscovered);
        d.StartPosition = FormStartPosition.Manual;
        d.Location = new Point(-20000, -20000);
        d.Show(this);
        d.TestConnect(Arg("--discovery-conectar"), Arg("--discovery-ip"), delegate (string state)
        {
            if (Arg("--png-discovery") != null)
            {
                Snap(d, Arg("--png-discovery"));
                File.WriteAllText(Arg("--png-discovery") + ".txt", d.TestStatus, Encoding.UTF8);
            }
            if (d.TestRemote == null) { File.WriteAllText(Arg("--png") + ".txt", "DISCOVERY FALLÓ: " + state, Encoding.UTF8); d.Close(); Close(); return; }
            d.TestUse(Arg("--como") != "destino");
            // --usar-dos-veces: como el usuario que toca «Usar como ORIGEN» y después «Usar como DESTINO»
            if (Array.IndexOf(testArgs, "--usar-dos-veces") >= 0) UseDiscovered(d.TestRemote, Arg("--como") == "destino", "x");
            then();
        });
    }
#endif

    void TestFlow(string sSrc, string sDst, string sOp, string sSim)
    {
#if NOADMIN_TEST
        Timer t = new Timer();
        t.Interval = 1500;
        int step = 0;
        t.Tick += delegate
        {
            step++;
            if (step == 1)
            {
                if (sSrc != null) SetLoc(src, sSrc);
                if (sDst != null) SetLoc(dst, sDst);
                if (sOp != null) SelectOp(sOp);
                if (sSim != null) cbTransfers.Text = sSim;
                if (Arg("--bw") != null) cbBw.Text = Arg("--bw");
                if (Array.IndexOf(testArgs, "--retomar") >= 0 && resumeBar.Visible) { ApplyJob(lastJob); resumeBar.Visible = false; }
                // --cargar-reciente / --cargar-tarea nombre: como elegirla en Mis tareas (reconecta PCs vinculadas)
                if (Array.IndexOf(testArgs, "--cargar-reciente") >= 0) { List<Dictionary<string, object>> r = MyTasks.Recent(); if (r.Count > 0) LoadTask(r[0], null); }
                if (Arg("--cargar-tarea") != null)
                    foreach (Dictionary<string, object> s in MyTasks.Saved()) if (Util.Str(s, "name") == Arg("--cargar-tarea")) LoadTask(s, Arg("--cargar-tarea"));
                if (Arg("--guardar-tarea") != null) { MyTasks.Save(Arg("--guardar-tarea"), CurrentJob()); }
                if (Array.IndexOf(testArgs, "--dry") >= 0) chkDry.Checked = true;
                return;
            }
            int wait = 8; // chequeos
            if (step < wait) return;
            t.Stop();
            if (Array.IndexOf(testArgs, "--bat") >= 0) SaveBat();
            if (Array.IndexOf(testArgs, "--auto") >= 0)
            {
                Start(true);
                if (running == null) { TestCapture(); return; } // no arrancó (por ejemplo, un aviso): igual se captura y se cierra
                TestPauseCancel();
                // --foto-en-curso N: captura a los N segundos con la operación corriendo
                if (Arg("--foto-en-curso") != null)
                {
                    Timer f = new Timer();
                    f.Interval = int.Parse(Arg("--foto-en-curso")) * 1000;
                    f.Tick += delegate { f.Stop(); if (running != null) { FlushLog(); TestCapture(); } };
                    f.Start();
                }
            }
            else TestCapture();
        };
        t.Start();
#endif
    }

    // --editor ftp [--avanzadas] [--proveedor Minio] [--campos "name=x;host=y"] [--editar nombre] --png salida.png
    void TestEditor()
    {
        Hide();
        RemoteEditor ed = new RemoteEditor(Arg("--editar"));
        ed.StartPosition = FormStartPosition.Manual;
        ed.Location = new Point(-20000, -20000);
        ed.Show();
        if (Arg("--editar") == null) ed.TestSetup(Arg("--editor"), Array.IndexOf(testArgs, "--avanzadas") >= 0, Arg("--proveedor"));
        int ticks = 0;
        Timer t = new Timer();
        t.Interval = 500;
        t.Tick += delegate
        {
            ticks++;
            if (ticks == 2 && Arg("--campos") != null) { ed.TestFill(Arg("--campos")); ed.TestSave(); }
            if (ticks < (Arg("--campos") != null ? 14 : 3)) return;
            t.Stop();
            string png = Arg("--png");
            Snap(ed, png);
            File.WriteAllText(png + ".txt", "ESTADO: " + ed.StatusText, Encoding.UTF8);
            ed.Close();
            Close();
        };
        t.Start();
    }

    // --pausa: pausa a los 2 s, anota el avance, continúa a los 5 s.  --cancelar: cancela a los 3 s.
    void TestPauseCancel()
    {
        bool pause = Array.IndexOf(testArgs, "--pausa") >= 0, cancel = Array.IndexOf(testArgs, "--cancelar") >= 0;
        if (!pause && !cancel) return;
        int ticks = 0;
        Timer t = new Timer();
        t.Interval = 500;
        t.Tick += delegate
        {
            ticks++;
            if (running == null) { t.Stop(); return; }
            if (pause && ticks == 4) { TogglePause(); Append("PRUEBA al pausar:  " + lblDetail.Text, Color.White); }
            if (pause && ticks == 10 && Array.IndexOf(testArgs, "--foto-pausa") < 0) { Append("PRUEBA antes de seguir:  " + lblDetail.Text, Color.White); TogglePause(); t.Stop(); }
            if (cancel && ticks == 6) { StopRun(); t.Stop(); }
            if (pause && ticks == 7 && Array.IndexOf(testArgs, "--foto-pausa") >= 0) { t.Stop(); TestCapture(); }
        };
        t.Start();
    }

    string Arg(string name)
    {
        int i = Array.IndexOf(testArgs, name);
        return i >= 0 && i + 1 < testArgs.Length ? testArgs[i + 1] : null;
    }

    static void SetLoc(LocationPanel p, string spec)
    {
        int bar = spec.IndexOf('|');
        if (bar < 0) p.SetLocation("", spec);
        else p.SetLocation(spec.Substring(0, bar), spec.Substring(bar + 1));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    // Captura de una ventana tal como se ve. PrintWindow (a diferencia de DrawToBitmap) dibuja también el registro.
    internal static void Snap(Form f, string png)
    {
        using (Bitmap b = new Bitmap(f.Width, f.Height))
        {
            bool ok;
            using (Graphics g = Graphics.FromImage(b))
            {
                IntPtr hdc = g.GetHdc();
                ok = PrintWindow(f.Handle, hdc, 2); // 2 = PW_RENDERFULLCONTENT
                g.ReleaseHdc(hdc);
            }
            if (!ok) f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height));
            b.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    // --ventana apoyar|acerca: abre esa ventana fuera de la pantalla, la captura y sale
    void TestWindow(string which)
    {
        Hide();
        Form w = which == "apoyar" ? (Form)new SupportForm() : which == "legal" ? (Form)new LegalForm()
            : which == "drive" ? (Form)new DriveConnectForm() : which == "tailscale" ? (Form)new TailscaleSetupForm()
            : which == "vinculadas" ? (Form)new LinkedForm() : which == "tareas" ? (Form)new TasksForm(OpName)
            : which == "nombre" ? (Form)new NameDialog(L.T("Guardar tarea"), L.T("Nombre de la tarea (por ejemplo «Fotos del celular a Drive»):"), "Copiar: Fotos → gdrive")
            : new AboutForm();
        w.StartPosition = FormStartPosition.Manual;
        w.Location = new Point(-20000, -20000);
        w.Show();
        Timer t = new Timer();
        t.Interval = 1200;
        t.Tick += delegate { t.Stop(); Snap(w, Arg("--png")); w.Close(); Close(); };
        t.Start();
    }

    void TestCapture()
    {
        string png = Arg("--png");
        if (png == null) return;
        FlushLog();
        Timer t = new Timer();
        t.Interval = 800;
        t.Tick += delegate
        {
            t.Stop();
            Snap(this, png);
            File.WriteAllText(png + ".txt", "ESCALA: " + CurrentAutoScaleDimensions + " boton=" + btnCopyCmd.Size + " log=" + log.Size + " form=" + Size + "\n" +
                "TIPS: " + string.Join(" | ", new[] { tips.GetToolTip(cbTransfers), tips.GetToolTip(chkDry), tips.GetToolTip(chkUpdate), tips.GetToolTip(btnBat), tips.GetToolTip(btnStart) }).Replace("\n", " ") + "\n" +
                "ESTADO: " + lblState.Text + "\nDETALLE: " + lblDetail.Text + "\nCMD: " + tbCmd.Text + "\n\n" + log.Text, Encoding.UTF8);
            Close();
        };
        t.Start();
    }
}
