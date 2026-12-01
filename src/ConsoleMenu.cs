// CopyLightRay - menú de consola (el mismo motor que la ventana), sobre rclone.
// Compilar con build.ps1 (usa el csc.exe de .NET Framework 4, sin instalar nada).
// Sintaxis C# 5: nada de $"..." ni ?. porque csc v4 no lo soporta.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

[assembly: AssemblyTitle("CopyLightRay")]
[assembly: AssemblyProduct("CopyLightRay")]
[assembly: AssemblyDescription("Menu guiado para rclone (copiar, sincronizar, FTP, SFTP, S3...)")]
[assembly: AssemblyVersion("2.34.0.0")]
[assembly: AssemblyFileVersion("2.34.0.0")]

static class ConsoleMenu
{
    internal const string RcloneVersion = "1.75.2";
    internal static string rclone;
    static bool childRunning;

    internal static int Run(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.Title = App.Name + " " + App.Version;
        // Mientras corre rclone, Ctrl+C lo corta a él pero no al menú.
        Console.CancelKeyPress += delegate(object s, ConsoleCancelEventArgs e) { if (childRunning) e.Cancel = true; };

#if !NOADMIN_TEST
        if (!IsAdmin())
        {
            // El manifiesto ya pide UAC; esto cubre el caso en que se lance sin él.
            Warn(L.T("Este programa necesita ejecutarse como ADMINISTRADOR."));
            Console.WriteLine(L.T("  Windows te va a pedir permiso..."));
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location);
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                Process.Start(psi);
                return 0;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                Error(L.T("Permiso denegado. Hacé clic derecho > 'Ejecutar como administrador'."));
                Pause();
                return 1;
            }
        }
#endif

        try { rclone = LocateRclone(); }
        catch (Exception ex)
        {
            Error(L.T("No se pudo preparar rclone: ") + ex.Message);
            Pause();
            return 1;
        }

        // Si hay un rclone.conf junto al programa, se usa ese (modo portátil).
        string portable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rclone.conf");
        if (File.Exists(portable)) Environment.SetEnvironmentVariable("RCLONE_CONFIG", portable);

        // Aviso legal: una sola vez (si ya se aceptó en la ventana, no se vuelve a pedir)
        if (!Legal.Accepted)
        {
            Header();
            foreach (string line in Legal.Text.Replace("\r", "").Split('\n')) Console.WriteLine("  " + line);
            Console.WriteLine();
            if (!AskYesNo(L.T("¿Leíste el aviso legal y lo aceptás?"), false)) return 0;
            Legal.Accept();
        }
        MainMenu();
        return 0;
    }

    // ------------------------------------------------------------------ menú principal

    static void MainMenu()
    {
        while (true)
        {
            Header();
            Title(L.T("OPERACIONES"));
            Console.WriteLine(L.T("    1) Copiar          origen -> destino (no borra nada)"));
            Console.WriteLine(L.T("    2) Clonar (espejo) el destino queda IGUAL al origen (puede borrar)"));
            Console.WriteLine(L.T("    3) Sincronizar     en los dos sentidos: los cambios de cada lado pasan al otro"));
            Console.WriteLine(L.T("    4) Mover           copia y después borra del origen"));
            Console.WriteLine(L.T("    5) Verificar       compara origen y destino"));
            Console.WriteLine(L.T("    6) Listar contenido"));
            Console.WriteLine(L.T("    7) Ver tamaño"));
            Title(L.T("CONEXIONES"));
            Console.WriteLine(L.T("    8) Crear conexión nueva (FTP, SFTP, SMB, S3, WebDAV...)"));
            Console.WriteLine(L.T("    9) Ver conexiones configuradas"));
            Console.WriteLine(L.T("   10) Probar todas las conexiones (y ver por qué falla cada una)"));
            Console.WriteLine(L.T("   11) Asistente completo de rclone (editar, borrar, otros tipos)"));
            Title(L.T("AVANZADO"));
            Console.WriteLine(L.T("   12) Interfaz web de rclone (en el navegador)"));
            Console.WriteLine(L.T("   13) Comando libre (escribís los argumentos de rclone)"));
            Title(App.Name.ToUpperInvariant());
            Console.WriteLine(L.T("   14) Acerca de y licencias"));
            Console.WriteLine(L.T("   15) Apoyar (opcional)"));
            Console.WriteLine("   16) Language / Idioma: " + (L.Spanish ? "Español -> English" : "English -> Español"));
            Console.WriteLine();
            Console.WriteLine(L.T("    0) Salir"));
            string op = Ask(L.T("Elegí una opción"), null);
            switch (op)
            {
                case "1": RunTransfer("copy", L.T("COPIAR")); break;
                case "2": RunTransfer("sync", L.T("CLONAR (ESPEJO)")); break;
                case "3": RunBisync(); break;
                case "4": RunTransfer("move", L.T("MOVER")); break;
                case "5": RunCheck(); break;
                case "6": RunList(); break;
                case "7": RunSize(); break;
                case "8": CreateRemote(); Pause(); break;
                case "9": ShowRemotes(); break;
                case "10": TestRemotes(); break;
                case "11": RunInteractive("config"); break;
                case "12": RunWebGui(); break;
                case "13": RunFreeCommand(); break;
                case "14": ShowLicenses(); break;
                case "15": ShowSupport(); break;
                case "16": L.Lang = L.Spanish ? "en" : "es"; L.Save(L.Lang); break; // el menú se vuelve a dibujar en el otro idioma
                case "0": case "": return;
                default: Warn(L.T("Opción inválida.")); Pause(); break;
            }
        }
    }

    // ------------------------------------------------------------------ operaciones

    static void RunTransfer(string verb, string titulo)
    {
        Header();
        Title(titulo);
        List<string> flags = new List<string>();
        int mode = ChooseMode();
        if (mode == 0) return;
        if (mode == 1)
        {
            flags.Add("-P");
        }
        else
        {
            if (AskYesNo(L.T("¿Simular primero sin copiar nada? (dry-run)"), false)) flags.Add("--dry-run");
            AddValue(flags, "--transfers", Ask(L.T("Transferencias simultáneas"), "4"), "4");
            AddValue(flags, "--bwlimit", Ask(L.T("Límite de velocidad (ej: 10M = 10 MB/s; Enter = sin límite)"), ""), "");
            AddValue(flags, "--include", Ask(L.T("Solo incluir archivos que coincidan (ej: *.mp4; Enter = todos)"), ""), "");
            AddValue(flags, "--exclude", Ask(L.T("Excluir archivos que coincidan (ej: *.tmp; Enter = ninguno)"), ""), "");
            AddValue(flags, "--max-age", Ask(L.T("Solo modificados en los últimos... (ej: 7d, 12h; Enter = todos)"), ""), "");
            if (AskYesNo(L.T("¿No pisar archivos que en el destino sean más nuevos? (--update)"), false)) flags.Add("--update");
            if (AskYesNo(L.T("¿Comparar por checksum en vez de fecha y tamaño? (más lento)"), false)) flags.Add("--checksum");
            AddValue(flags, "--retries", Ask(L.T("Reintentos si algo falla"), "3"), "3");
            if (AskYesNo(L.T("¿Mostrar el detalle de cada archivo? (-v)"), false)) flags.Add("-v");
            AddLogFile(flags, verb);
            flags.AddRange(SplitArgs(Ask(L.T("Opciones extra de rclone (avanzado; Enter = ninguna)"), "")));
            flags.Add("-P");
        }

        string src = PickLocation(L.T("ORIGEN"));
        if (src == null) return;
        string dst = PickLocation(L.T("DESTINO"));
        if (dst == null) return;

        List<string> a = new List<string>();
        a.Add(verb); a.Add(src); a.Add(dst);
        a.AddRange(flags);
        if (verb == "sync" && !flags.Contains("--dry-run"))
            Warn(L.T("CLONAR borra del destino todo lo que no esté en el origen."));
        if (verb == "move" && !flags.Contains("--dry-run"))
            Warn(L.T("MOVER borra los archivos del origen después de copiarlos."));
        Execute(a, true);
    }

    static void RunCheck()
    {
        Header();
        Title(L.T("VERIFICAR"));
        List<string> flags = new List<string>();
        int mode = ChooseMode();
        if (mode == 0) return;
        if (mode == 2)
        {
            if (AskYesNo(L.T("¿Solo revisar que lo del origen esté en el destino? (--one-way)"), true)) flags.Add("--one-way");
            if (AskYesNo(L.T("¿Comparar el contenido descargándolo? (para FTP, que no tiene checksums)"), false)) flags.Add("--download");
            else if (AskYesNo(L.T("¿Comparar solo por tamaño? (rápido)"), false)) flags.Add("--size-only");
            AddValue(flags, "--include", Ask(L.T("Solo incluir (ej: *.mp4; Enter = todos)"), ""), "");
            AddValue(flags, "--exclude", Ask(L.T("Excluir (ej: *.tmp; Enter = ninguno)"), ""), "");
            AddLogFile(flags, "check");
            flags.AddRange(SplitArgs(Ask(L.T("Opciones extra de rclone (avanzado; Enter = ninguna)"), "")));
        }
        flags.Add("-P");

        string src = PickLocation(L.T("ORIGEN"));
        if (src == null) return;
        string dst = PickLocation(L.T("DESTINO"));
        if (dst == null) return;
        List<string> a = new List<string>();
        a.Add("check"); a.Add(src); a.Add(dst);
        a.AddRange(flags);
        Execute(a, true);
    }

    static void RunList()
    {
        Header();
        Title(L.T("LISTAR CONTENIDO"));
        int mode = ChooseMode();
        if (mode == 0) return;
        List<string> a = new List<string>();
        if (mode == 1)
        {
            a.Add("lsl"); a.Add("--max-depth"); a.Add("1");
        }
        else
        {
            Console.WriteLine(L.T("    1) Archivos con tamaño y fecha"));
            Console.WriteLine(L.T("    2) Solo carpetas"));
            Console.WriteLine(L.T("    3) Árbol"));
            string kind = Ask(L.T("Qué mostrar"), "1");
            if (kind == "2") a.Add("lsd");
            else if (kind == "3") a.Add("tree");
            else a.Add("lsl");
            if (kind != "2" && !AskYesNo(L.T("¿Incluir subcarpetas?"), false)) { a.Add("--max-depth"); a.Add("1"); }
            AddValue(a, "--include", Ask(L.T("Solo incluir (ej: *.mp4; Enter = todos)"), ""), "");
        }
        string src = PickLocation(L.T("QUÉ LISTAR"));
        if (src == null) return;
        a.Insert(1, src);
        Execute(a, false);
    }

    static void RunSize()
    {
        Header();
        Title(L.T("VER TAMAÑO"));
        string src = PickLocation(L.T("QUÉ MEDIR"));
        if (src == null) return;
        List<string> a = new List<string>();
        a.Add("size"); a.Add(src);
        Execute(a, false);
    }

    static void RunWebGui()
    {
        Header();
        Title(L.T("INTERFAZ WEB"));
        Console.WriteLine(L.T("  Se abre rclone en el navegador con usuario y contraseña al azar."));
        Console.WriteLine(L.T("  La primera vez descarga la interfaz desde GitHub."));
        Console.WriteLine(L.T("  Para cerrarla y volver al menú: Ctrl+C en esta ventana."));
        if (!AskYesNo(L.T("¿Abrir?"), true)) return;
        RunRclone("rcd --rc-web-gui");
        Pause();
    }

    static void RunFreeCommand()
    {
        Header();
        Title(L.T("COMANDO LIBRE"));
        Console.WriteLine(L.T("  Escribí los argumentos tal como en CMD, sin la palabra rclone."));
        Console.WriteLine(L.T("  Ejemplo:  copy C:\\Videos FZ:/subidas -P --transfers 8"));
        Console.WriteLine("  Ayuda:    help   |   help flags   |   copy --help");
        Console.WriteLine();
        Console.Write("  rclone ");
        string line = Console.ReadLine();
        if (string.IsNullOrEmpty(line == null ? null : line.Trim())) return;
        int code = RunRclone(line.Trim());
        Result(code);
        if (AskYesNo(L.T("¿Guardar este comando como .bat para repetirlo?"), false)) SaveBat(line.Trim(), "libre");
        Pause();
    }

    static void RunInteractive(string cmdline)
    {
        Header();
        RunRclone(cmdline);
        Pause();
    }

    // ------------------------------------------------------------------ conexiones

    static void ShowRemotes()
    {
        Header();
        Title(L.T("CONEXIONES CONFIGURADAS"));
        RunRclone("listremotes --long");
        Console.WriteLine();
        Console.WriteLine(L.T("  Archivo de configuración:"));
        RunRclone("config file");
        Console.WriteLine();
        string portable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rclone.conf");
        if (File.Exists(portable))
        {
            Ok(L.T("Modo portátil activo: se usa el rclone.conf que está junto al programa."));
            Pause();
            return;
        }
        Console.WriteLine(L.T("  P) Modo portátil: copiar la configuración junto al programa"));
        Console.WriteLine(L.T("     (para llevarte el .exe con las conexiones a otra PC)"));
        Console.WriteLine(L.T("  Enter) Volver"));
        if (Ask(L.T("Opción"), "").ToUpperInvariant() != "P") return;
        string current = Capture("config file");
        string[] lines = current.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        string src = lines.Length > 0 ? lines[lines.Length - 1].Trim() : "";
        if (!File.Exists(src)) { Error(L.T("No encontré el archivo de configuración actual.")); Pause(); return; }
        File.Copy(src, portable);
        Environment.SetEnvironmentVariable("RCLONE_CONFIG", portable);
        Ok(L.T("Copiado a ") + portable);
        Warn(L.T("Ese archivo tiene las credenciales: no lo compartas."));
        Pause();
    }

    static void TestRemotes()
    {
        Header();
        Title(L.T("PROBAR CONEXIONES"));
        // "nombre:   tipo" de listremotes --long; no se usa config show para no mostrar claves.
        List<string[]> remotes = new List<string[]>();
        foreach (string line in Capture("listremotes --long").Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int c = line.IndexOf(':');
            if (c > 0) remotes.Add(new string[] { line.Substring(0, c), line.Substring(c + 1).Trim() });
        }
        if (remotes.Count == 0) { Warn(L.T("No hay conexiones configuradas. Creá una con la opción 8.")); Pause(); return; }

        int fails = 0;
        foreach (string[] r in remotes)
        {
            string prefix = "  " + (r[0] + ":").PadRight(16) + r[1].PadRight(8) + " ";
            Console.Write(prefix + L.T("probando..."));
            string output, errors;
            int code = CaptureAll("lsf " + Quote(r[0] + ":") + " --max-depth 1 --contimeout 10s --timeout 20s --retries 1 --low-level-retries 1",
                out output, out errors);
            Console.Write("\r" + prefix);
            if (code == 0)
            {
                int items = output.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
                Color(ConsoleColor.Green, L.T("OK  (") + items + L.T(" elementos en la raíz)"));
                continue;
            }
            fails++;
            Color(ConsoleColor.Red, L.T("FALLA      ")); // pisa el "probando..."
            Console.WriteLine("      " + ExplainError(errors, r[0]));
            string detail = LastErrorLine(errors);
            if (detail != "") Color(ConsoleColor.DarkGray, "      rclone: " + detail);
        }
        Console.WriteLine();
        if (fails == 0) Ok(L.T("Todas las conexiones responden."));
        else Console.WriteLine(L.T("  Para corregir una conexión: opción 11 (asistente) > e) Editar."));
        Pause();
    }

    // Traduce los errores más comunes de rclone a qué hacer.
    internal static string ExplainError(string e, string name)
    {
        string l = e.ToLowerInvariant();
        string drive = DriveSetup.Explain(e);
        if (drive != null) return drive;
        if (l.Contains("invalidaccesskeyid")) return L.T("La Access Key no existe en AWS (se borró o se rotó). Cargá una nueva.");
        if (l.Contains("signaturedoesnotmatch")) return L.T("La Secret Access Key es incorrecta.");
        if (l.Contains("accessdenied") || l.Contains("statuscode: 403"))
            return L.T("Las credenciales no tienen permiso para listar. Si la clave es de un solo bucket, usá ") + name + L.T(":nombre-del-bucket.");
        if (l.Contains("anonymous login limit") || l.Contains("too many") || l.Contains(" 421 "))
            return L.T("El servidor no acepta más conexiones: cerrá otras sesiones o reiniciá el servidor FTP.");
        if (l.Contains(" 530 ") || l.Contains("login incorrect") || l.Contains("authentication failed") || l.Contains("unable to authenticate"))
            return L.T("Usuario o contraseña incorrectos.");
        if (l.Contains("refused")) return L.T("El servidor no está escuchando en ese puerto: ¿está prendido? ¿es el puerto correcto?");
        if (l.Contains("no such host")) return L.T("No se encuentra el servidor: revisá el nombre.");
        if (l.Contains("timeout") || l.Contains("timed out") || l.Contains("unreachable") || l.Contains("no route"))
            return L.T("No se llega al servidor: revisá la IP, que estés en la misma red y el firewall.");
        if (l.Contains("x509") || l.Contains("certificate"))
            return L.T("Problema con el certificado TLS: editá la conexión y aceptá certificados autofirmados.");
        if (l.Contains("is it obscured")) return L.T("La contraseña guardada está dañada o sin ofuscar: editá la conexión y volvé a escribirla.");
        if (l.Contains("didn't find section") || l.Contains("not found in config")) return L.T("La conexión no existe en el archivo de configuración.");
        return L.T("Error no reconocido; mirá el detalle de rclone.");
    }

    internal static string LastErrorLine(string e)
    {
        string[] lines = e.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            string s = Regex.Replace(lines[i], "^\\d{4}/\\d\\d/\\d\\d \\d\\d:\\d\\d:\\d\\d ", "").Trim();
            if (s.StartsWith("NOTICE: Failed to")) continue; // resumen, el error real está antes
            s = Regex.Replace(s, ", (RequestID|HostID): [^,]*", ""); // ids de AWS que tapan el motivo
            return s.Length > 220 ? s.Substring(0, 217) + "..." : s;
        }
        return "";
    }

    // Devuelve el nombre del remoto creado, o null.
    static string CreateRemote()
    {
        Header();
        Title(L.T("CONEXIÓN NUEVA"));
        Console.WriteLine(L.T("    1) FTP"));
        Console.WriteLine(L.T("    2) SFTP (SSH)"));
        Console.WriteLine(L.T("    3) SMB (carpeta compartida de Windows / NAS)"));
        Console.WriteLine(L.T("    4) Amazon S3 o compatible (MinIO, Wasabi, R2...)"));
        Console.WriteLine(L.T("    5) WebDAV (Nextcloud, ownCloud...)"));
        Console.WriteLine(L.T("    6) Otro tipo (Google Drive, OneDrive, Dropbox...: asistente de rclone)"));
        Console.WriteLine(L.T("    0) Volver"));
        string t = Ask(L.T("Tipo"), null);
        if (t == "0" || t == "") return null;
        if (t == "6") { RunRclone("config"); return null; }
        string[] types = { "", "ftp", "sftp", "smb", "s3", "webdav" };
        int ti;
        if (!int.TryParse(t, out ti) || ti < 1 || ti > 5) { Warn(L.T("Opción inválida.")); return null; }
        string type = types[ti];

        int mode = ChooseMode(L.T("Por defecto  (solo servidor y usuario, sin contraseña)"), L.T("Guiada      (contraseña, puerto, seguridad...)"));
        if (mode == 0) return null;
        bool guided = mode == 2;

        string name = AskRemoteName(type);
        if (name == null) return null;

        List<string> kv = new List<string>();
        bool hasPass = false;
        switch (type)
        {
            case "ftp":
                Put(kv, "host", AskRequired(L.T("Servidor (ej: ftp.miempresa.com o 192.168.0.10)")));
                Put(kv, "user", Ask(L.T("Usuario"), "anonymous"));
                if (guided)
                {
                    Put(kv, "port", Ask(L.T("Puerto"), "21"));
                    hasPass |= Put(kv, "pass", AskPassword(L.T("Contraseña (Enter = sin contraseña)")));
                    Console.WriteLine(L.T("    Seguridad:  1) Ninguna   2) FTPES (TLS explícito)   3) FTPS (TLS implícito)"));
                    string sec = Ask(L.T("Elegí"), "1");
                    if (sec == "2") Put(kv, "explicit_tls", "true");
                    if (sec == "3") Put(kv, "tls", "true");
                    if ((sec == "2" || sec == "3") && AskYesNo(L.T("¿Aceptar certificados autofirmados o inválidos?"), false))
                        Put(kv, "no_check_certificate", "true");
                    Put(kv, "concurrency", Ask(L.T("Conexiones simultáneas máximas (Enter = sin límite)"), ""));
                    if (AskYesNo(L.T("¿Desactivar EPSV? (solo si un servidor viejo se cuelga al listar)"), false))
                        Put(kv, "disable_epsv", "true");
                }
                // El FTP de rclone falla si no hay pass ("is it obscured?"): sin contraseña se guarda una vacía ofuscada.
                if (!kv.Contains("pass")) { kv.Add("pass"); kv.Add(""); hasPass = true; }
                break;
            case "sftp":
                Put(kv, "host", AskRequired(L.T("Servidor")));
                Put(kv, "user", Ask(L.T("Usuario"), Environment.UserName));
                if (guided)
                {
                    Put(kv, "port", Ask(L.T("Puerto"), "22"));
                    hasPass |= Put(kv, "pass", AskPassword(L.T("Contraseña (Enter = usar clave SSH)")));
                    Put(kv, "key_file", Ask(L.T("Archivo de clave privada (Enter = ninguno / agente SSH)"), ""));
                }
                break;
            case "smb":
                Put(kv, "host", AskRequired(L.T("Servidor (nombre o IP, sin \\\\)")));
                Put(kv, "user", Ask(L.T("Usuario"), Environment.UserName));
                if (guided)
                {
                    hasPass |= Put(kv, "pass", AskPassword(L.T("Contraseña (Enter = sin contraseña)")));
                    Put(kv, "domain", Ask(L.T("Dominio"), "WORKGROUP"));
                    Put(kv, "port", Ask(L.T("Puerto"), "445"));
                }
                break;
            case "s3":
                if (!guided)
                {
                    // Sin claves: usa las credenciales de AWS del equipo (variables de entorno o ~/.aws).
                    Put(kv, "provider", "AWS");
                    Put(kv, "env_auth", "true");
                    Put(kv, "region", Ask(L.T("Región"), "us-east-1"));
                }
                else
                {
                    Console.WriteLine(L.T("    Proveedor:  1) Amazon AWS   2) Otro compatible (MinIO, Wasabi, R2...)"));
                    bool aws = Ask(L.T("Elegí"), "1") != "2";
                    Put(kv, "provider", aws ? "AWS" : "Other");
                    string key = Ask(L.T("Access Key ID (Enter = usar credenciales del equipo)"), "");
                    if (key == "") Put(kv, "env_auth", "true");
                    else
                    {
                        Put(kv, "access_key_id", key);
                        Put(kv, "secret_access_key", AskPassword(L.T("Secret Access Key")));
                    }
                    Put(kv, "region", Ask(L.T("Región"), "us-east-1"));
                    if (!aws) Put(kv, "endpoint", AskRequired(L.T("Endpoint (ej: https://s3.wasabisys.com)")));
                }
                break;
            case "webdav":
                Put(kv, "url", AskRequired(L.T("URL (ej: https://nube.miempresa.com/remote.php/dav/files/usuario)")));
                if (!guided) Put(kv, "vendor", "other");
                else
                {
                    Console.WriteLine(L.T("    Servidor:  1) Otro   2) Nextcloud   3) ownCloud   4) SharePoint"));
                    string v = Ask(L.T("Elegí"), "1");
                    Put(kv, "vendor", v == "2" ? "nextcloud" : v == "3" ? "owncloud" : v == "4" ? "sharepoint" : "other");
                    Put(kv, "user", Ask(L.T("Usuario (Enter = ninguno)"), ""));
                    hasPass |= Put(kv, "pass", AskPassword(L.T("Contraseña (Enter = sin contraseña)")));
                }
                break;
        }

        List<string> a = new List<string>();
        a.Add("config"); a.Add("create"); a.Add(name); a.Add(type);
        a.AddRange(kv);
        if (hasPass) a.Add("--obscure");
        Console.WriteLine();
        Console.WriteLine(L.T("  Creando la conexión '") + name + "'...");
        int code = RunRclone(JoinArgs(a), true);
        if (code != 0) { Error(L.T("rclone no pudo crear la conexión (código ") + code + ")."); return null; }
        Ok(L.T("Conexión '") + name + L.T(":' creada."));
        if (AskYesNo(L.T("¿Probar la conexión ahora?"), true))
        {
            int t2 = RunRclone("lsd " + Quote(name + ":") + " --contimeout 15s --timeout 30s --retries 1 --low-level-retries 1");
            if (t2 == 0) Ok(L.T("La conexión funciona."));
            else Error(L.T("Falló la prueba. Revisá los datos con la opción 11 (asistente) o borrala y creala de nuevo."));
        }
        return name;
    }

    static string AskRemoteName(string type)
    {
        List<string> existing = ListRemotes();
        int n = 1;
        while (existing.Contains(type + n)) n++;
        while (true)
        {
            string name = Ask(L.T("Nombre para esta conexión (letras, números, - o _)"), type + n);
            if (!Regex.IsMatch(name, "^[A-Za-z0-9_][A-Za-z0-9_.\\-]*$")) { Warn(L.T("Usá solo letras, números, guion, punto o guion bajo.")); continue; }
            if (existing.Contains(name)) { Warn(L.T("Ya existe una conexión '") + name + L.T("'. Elegí otro nombre.")); continue; }
            return name;
        }
    }

    // ------------------------------------------------------------------ elegir origen / destino

    static string PickLocation(string role)
    {
        while (true)
        {
            Title(role);
            List<string> remotes = ListRemotes();
            for (int i = 0; i < remotes.Count; i++)
                Console.WriteLine("   " + (i + 1).ToString().PadLeft(2) + ") " + remotes[i] + ":");
            Console.WriteLine(L.T("    L) Carpeta o archivo de esta PC"));
            Console.WriteLine(L.T("    N) Crear una conexión nueva"));
            Console.WriteLine(L.T("    0) Cancelar"));
            string op = Ask(L.T("Elegí"), remotes.Count == 0 ? "L" : null).ToUpperInvariant();
            if (op == "0") return null;
            if (op == "L") return PickLocal(role);
            if (op == "N") { CreateRemote(); continue; }
            int idx;
            if (int.TryParse(op, out idx) && idx >= 1 && idx <= remotes.Count)
                return PickRemotePath(remotes[idx - 1]);
            Warn(L.T("Opción inválida."));
        }
    }

    static string PickRemotePath(string remote)
    {
        Console.WriteLine(L.T("  Escribí la ruta dentro de ") + remote + L.T(":  (ej: videos/2026)"));
        Console.WriteLine(L.T("  Enter = raíz   |   ? = ver carpetas   |   ?ruta = ver carpetas de esa ruta"));
        while (true)
        {
            string p = Ask(L.T("Ruta en ") + remote + ":", "");
            if (p.StartsWith("?"))
            {
                RunRclone("lsd " + Quote(remote + ":" + p.Substring(1).Trim()));
                continue;
            }
            return remote + ":" + p;
        }
    }

    // Una unidad mapeada (ej: M:) no existe para un programa que corre como administrador, aunque en el
    // Explorador se vea. Su ruta de red está en HKCU\Network\<letra>: se cambia "M:\x" por "\\servidor\recurso\x".
    // Devuelve la ruta tal cual si la letra existe o no es una unidad mapeada.
    internal static string ResolveMapped(string path, out string unc)
    {
        unc = null;
        if (path == null || path.Length < 2 || path[1] != ':' || !char.IsLetter(path[0])) return path;
        if (path.Length > 2 && path[2] != '\\' && path[2] != '/') return path;
        if (Directory.Exists(path.Substring(0, 2) + "\\")) return path;
        try
        {
            using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Network\\" + char.ToUpperInvariant(path[0])))
                if (k != null) unc = k.GetValue("RemotePath") as string;
        }
        catch { }
#if NOADMIN_TEST
        // pruebas: RCLONEMENU_MAPEO_FALSO="Q=\\servidor\recurso" simula una unidad mapeada que no se ve
        string fake = Environment.GetEnvironmentVariable("RCLONEMENU_MAPEO_FALSO");
        if (unc == null && fake != null && fake.Length > 2 && char.ToUpperInvariant(fake[0]) == char.ToUpperInvariant(path[0]))
            unc = fake.Substring(2);
#endif
        if (string.IsNullOrEmpty(unc)) return path;
        unc = unc.TrimEnd('\\');
        return unc + (path.Length > 2 ? "\\" + path.Substring(3) : "");
    }

    static string PickLocal(string role)
    {
        Console.WriteLine(L.T("  Escribí o pegá la ruta (ej: D:\\Videos), o Enter para abrir el explorador."));
        string p = Ask(L.T("Ruta local"), "");
        if (p != "")
        {
            string unc, resolved = ResolveMapped(p.Trim('"'), out unc);
            if (unc != null)
                Warn(char.ToUpperInvariant(p.Trim('"')[0]) + L.T(": es una unidad de red mapeada y como administrador no se ve: uso ") + resolved);
            return resolved;
        }
        using (Form owner = new Form())
        using (FolderBrowserDialog dlg = new FolderBrowserDialog())
        {
            owner.TopMost = true;
            dlg.Description = App.Name + L.T(" - elegí la carpeta de ") + role.ToLowerInvariant();
            dlg.ShowNewFolderButton = true;
            if (dlg.ShowDialog(owner) == DialogResult.OK)
            {
                Console.WriteLine("  -> " + dlg.SelectedPath);
                return dlg.SelectedPath;
            }
        }
        Warn(L.T("No se eligió carpeta."));
        return null;
    }

    static List<string> ListRemotes()
    {
        List<string> list = new List<string>();
        foreach (string line in Capture("listremotes").Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string r = line.Trim();
            if (r.EndsWith(":")) list.Add(r.Substring(0, r.Length - 1));
        }
        return list;
    }

    // ------------------------------------------------------------------ ejecución

    static void Execute(List<string> args, bool offerSave)
    {
        Execute(args, offerSave, null);
    }

    // saveArgs: lo que se guarda en el .bat si no es igual a lo que se ejecuta (ej: sin la primera pasada de bisync).
    // Devuelve el código de rclone, o -1 si no se ejecutó.
    static int Execute(List<string> args, bool offerSave, List<string> saveArgs)
    {
        string cmdline = JoinArgs(args);
        Console.WriteLine();
        Title(L.T("RESUMEN"));
        Console.WriteLine(L.T("  Comando que se va a ejecutar:"));
        Color(ConsoleColor.Cyan, "  rclone " + cmdline);
        Console.WriteLine();
        if (!AskYesNo(L.T("¿Ejecutar ahora?"), true)) return -1;
        int code = RunRclone(cmdline);
        Result(code);
        if (offerSave && AskYesNo(L.T("¿Guardar este comando como .bat para repetirlo con doble clic?"), false))
            SaveBat(JoinArgs(saveArgs ?? args), args[0]);
        Pause();
        return code;
    }

    // ------------------------------------------------------------------ sincronizar en los dos sentidos

    static void RunBisync()
    {
        Header();
        Title(L.T("SINCRONIZAR (BIDIRECCIONAL)"));
        Console.WriteLine(L.T("  Mantiene iguales las dos carpetas: los cambios de cada lado pasan al otro (también los borrados)."));
        Console.WriteLine(L.T("  Si un archivo cambió en los dos lados, gana el más nuevo y el otro queda como archivo.conflict1."));
        Console.WriteLine();
        List<string> flags = new List<string>();
        int mode = ChooseMode();
        if (mode == 0) return;
        if (mode == 2)
        {
            if (AskYesNo(L.T("¿Simular primero sin cambiar nada? (dry-run)"), false)) flags.Add("--dry-run");
            AddValue(flags, "--transfers", Ask(L.T("Transferencias simultáneas"), "4"), "4");
            AddValue(flags, "--include", Ask(L.T("Solo incluir archivos que coincidan (ej: *.jpg; Enter = todos)"), ""), "");
            AddValue(flags, "--exclude", Ask(L.T("Excluir archivos que coincidan (ej: *.tmp; Enter = ninguno)"), ""), "");
            if (AskYesNo(L.T("¿Control de acceso? (solo arranca si hay un archivo RCLONE_TEST en los dos lados)"), false)) flags.Add("--check-access");
            AddLogFile(flags, "bisync");
            flags.AddRange(SplitArgs(Ask(L.T("Opciones extra de rclone (avanzado; Enter = ninguna)"), "")));
        }
        string src = PickLocation(L.T("ORIGEN"));
        if (src == null) return;
        string dst = PickLocation(L.T("DESTINO"));
        if (dst == null) return;
        if (Bisync.TooLong(src, dst))
        {
            Error(L.T("Las rutas son demasiado largas: Windows no admite el nombre del archivo de control que arma rclone. Usá rutas más cortas."));
            Pause();
            return;
        }

        List<string> a = new List<string>();
        a.Add("bisync"); a.Add(src); a.Add(dst);
        a.Add("--workdir"); a.Add(Bisync.WorkDir);
        a.Add("--resilient"); a.Add("--recover");
        a.Add("--conflict-resolve"); a.Add("newer");
        a.Add("--conflict-loser"); a.Add("num");
        a.Add("--max-delete"); a.Add("50");
        a.Add("--create-empty-src-dirs");
        a.Add("--max-lock"); a.Add("2m");
        a.AddRange(flags);
        a.Add("-P");
        List<string> normal = new List<string>(a); // lo que se guarda en el .bat: sin la primera pasada

        bool first = !Bisync.Known(src, dst);
        string resync = null;
        if (first)
        {
            Title(L.T("PRIMERA VEZ CON ESTAS CARPETAS"));
            Console.WriteLine(L.T("  En esta primera pasada se juntan las dos carpetas: lo que está de un solo lado se copia al otro"));
            Console.WriteLine(L.T("  y no se borra nada. Desde la próxima vez, los cambios y los borrados de cada lado pasan al otro."));
            Console.WriteLine();
            Console.WriteLine(L.T("  Si un archivo está en los dos lados y es distinto, ¿cuál se queda?"));
            Console.WriteLine(L.T("    1) El más nuevo (recomendado)"));
            Console.WriteLine(L.T("    2) El del ORIGEN   (") + src + ")");
            Console.WriteLine(L.T("    3) El del DESTINO  (") + dst + ")");
            Console.WriteLine(L.T("    0) Cancelar"));
            string m = Ask(L.T("Elegí"), "1");
            if (m == "0") return;
            resync = m == "2" ? "path1" : m == "3" ? "path2" : "newer";
            a.Add("--resync"); a.Add("--resync-mode"); a.Add(resync);
        }
        else if (!flags.Contains("--dry-run"))
            Warn(L.T("Los cambios y los BORRADOS de cada lado pasan al otro."));

        if (Bisync.RemoveStaleLock(src, dst)) Ok(L.T("Se quitó el bloqueo que había dejado una sincronización cortada."));
        if (!flags.Contains("--dry-run")) RunRclone("mkdir " + Quote(dst), true); // bisync necesita que las dos carpetas existan
        int code = Execute(a, true, normal);
        if (code == 0 && resync != null && !flags.Contains("--dry-run")) Bisync.Remember(src, dst);
    }

    // ------------------------------------------------------------------ licencias y apoyo

    internal static void ShowLicenses()
    {
        Header();
        Title(L.T("ACERCA DE Y LICENCIAS"));
        Console.WriteLine("  " + App.Name + " " + App.Version + L.T("  ·  por ") + App.Author);
        Console.WriteLine("  " + L.T(App.Tagline));
        Console.WriteLine("  " + App.CreatedLine);
        Console.WriteLine("  " + L.T("Contacto: ") + App.ContactEmail);
        if (App.Has(App.ContactUrl)) Console.WriteLine(L.T("  Consultas y desarrollos a medida: ") + App.ContactUrl);
        Console.WriteLine();
        foreach (string line in AboutForm.Licenses.Replace("\r", "").Split('\n')) Console.WriteLine("  " + line);
        Pause();
    }

    static void ShowSupport()
    {
        Header();
        Title(L.T("APOYAR ") + App.Name.ToUpperInvariant());
        Console.WriteLine(L.T("  Es gratis y lo va a seguir siendo. Si te ahorró tiempo, cualquier aporte nos ayuda a seguir"));
        Console.WriteLine(L.T("  creciendo y formándonos como profesionales y emprendedores. Si no te sirvió, no pasa nada:"));
        Console.WriteLine(L.T("  para eso estamos."));
        Console.WriteLine();
        if (!Donate.Any) Console.WriteLine(L.T("  Los datos para aportar se van a publicar pronto."));
        if (App.Has(Donate.BinancePayId)) Console.WriteLine("  Binance Pay ID:                      " + Donate.BinancePayId);
        if (App.Has(Donate.UsdtTrc20)) Console.WriteLine(L.T("  USDT · red TRC20 (Tron):             ") + Donate.UsdtTrc20);
        if (App.Has(Donate.UsdtBep20)) Console.WriteLine(L.T("  USDT · red BEP20 (BNB Smart Chain):  ") + Donate.UsdtBep20);
        if (Donate.Any) { Console.WriteLine(); Warn(L.T("Revisá bien la red antes de enviar: TRC20 y BEP20 no son lo mismo.")); }
        Pause();
    }

    static int RunRclone(string cmdline)
    {
        return RunRclone(cmdline, false);
    }

    static int RunRclone(string cmdline, bool quiet)
    {
        ProcessStartInfo psi = new ProcessStartInfo(rclone, cmdline);
        psi.UseShellExecute = false;
        if (quiet) { psi.RedirectStandardOutput = true; }
        childRunning = true;
        try
        {
            using (Process p = Process.Start(psi))
            {
                if (quiet) p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                return p.ExitCode;
            }
        }
        finally { childRunning = false; }
    }

    internal static string Capture(string cmdline)
    {
        ProcessStartInfo psi = new ProcessStartInfo(rclone, cmdline);
        psi.UseShellExecute = false;
        psi.RedirectStandardOutput = true;
        psi.StandardOutputEncoding = Encoding.UTF8;
        using (Process p = Process.Start(psi))
        {
            string o = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return o;
        }
    }

    internal static int CaptureAll(string cmdline, out string output, out string errors)
    {
        ProcessStartInfo psi = new ProcessStartInfo(rclone, cmdline);
        psi.UseShellExecute = false;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardOutputEncoding = Encoding.UTF8;
        psi.StandardErrorEncoding = Encoding.UTF8;
        using (Process p = Process.Start(psi))
        {
            // stderr en paralelo para que no se trabe si se llena un buffer
            System.Threading.Tasks.Task<string> err = p.StandardError.ReadToEndAsync();
            output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            errors = err.Result;
            return p.ExitCode;
        }
    }

    static void Result(int code)
    {
        Console.WriteLine();
        if (code == 0) Ok(L.T("Terminó bien."));
        else Error(L.T("rclone terminó con código ") + code + L.T(". Revisá los mensajes de arriba."));
    }

    static void SaveBat(string cmdline, string verb)
    {
        string path = WriteBat(App.Name + "-" + verb + "-" + DateTime.Now.ToString("yyyyMMdd-HHmm"), verb, cmdline.Replace("%", "%%"), null);
        Ok(L.T("Guardado en ") + path);
    }

    // El .bat va siempre a la carpeta del programa y busca rclone de forma portátil:
    // primero al lado del .bat, después donde CopyLightRay (o RcloneMenu, versión anterior) lo descomprime en esa PC.
    // argsLine ya viene con los % escapados; preLine es una línea opcional antes del comando.
    internal static string WriteBat(string name, string comment, string argsLine, string preLine)
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("chcp 65001 >nul");
        sb.AppendLine("rem " + comment.Replace("%", "%%"));
        sb.AppendLine(L.T("rem Creado por ") + App.Name + " " + App.Version + L.T(" el ") + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + L.T(". Doble clic para repetir la tarea."));
        sb.AppendLine("cd /d \"%~dp0\"");
        sb.AppendLine("set \"RCLONE=%~dp0rclone.exe\"");
        sb.AppendLine("if not exist \"%RCLONE%\" set \"RCLONE=%LOCALAPPDATA%\\" + App.Name + "\\" + RcloneVersion + "\\rclone.exe\"");
        sb.AppendLine("if not exist \"%RCLONE%\" set \"RCLONE=%LOCALAPPDATA%\\CopiaRayo\\" + RcloneVersion + "\\rclone.exe\"");
        sb.AppendLine("if not exist \"%RCLONE%\" set \"RCLONE=%LOCALAPPDATA%\\RcloneMenu\\" + RcloneVersion + "\\rclone.exe\"");
        sb.AppendLine("if not exist \"%RCLONE%\" (");
        sb.AppendLine(L.T("  echo No encuentro rclone.exe. Abri ") + App.Name + L.T(".exe una vez en esta PC, o copia rclone.exe a esta carpeta."));
        sb.AppendLine("  pause");
        sb.AppendLine("  exit /b 1");
        sb.AppendLine(")");
        string conf = Environment.GetEnvironmentVariable("RCLONE_CONFIG");
        string portable = Path.Combine(dir, "rclone.conf");
        if (!string.IsNullOrEmpty(conf))
            sb.AppendLine(string.Equals(Path.GetFullPath(conf), portable, StringComparison.OrdinalIgnoreCase)
                ? "set \"RCLONE_CONFIG=%~dp0rclone.conf\""
                : "set \"RCLONE_CONFIG=" + conf.Replace("%", "%%") + "\"");
        if (preLine != null) sb.AppendLine(preLine);
        sb.AppendLine("\"%RCLONE%\" " + argsLine);
        sb.AppendLine("pause");
        string path = Path.Combine(dir, name + ".bat");
        try { File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false)); }
        catch (UnauthorizedAccessException)
        {
            // carpeta de solo lectura (ej: CD o recurso de red protegido): va al Escritorio
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name + ".bat");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
        return path;
    }

    internal static string LocateRclone()
    {
        // 1) rclone.exe junto al programa (permite actualizar rclone sin recompilar)
        string side = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rclone.exe");
        if (File.Exists(side)) return side;

        // 2) el rclone.exe incluido dentro de este .exe, extraído una sola vez
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("rclone.exe"))
        {
            if (s == null) throw new FileNotFoundException(L.T("rclone.exe no está incluido ni junto al programa."));
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            // si ya lo había preparado la versión anterior (RcloneMenu), se usa ese: no se duplican 85 MB
            // y los .bat viejos, que lo buscan ahí, siguen andando
            foreach (string oldName in new[] { "CopiaRayo", "RcloneMenu" })
            {
                string old = Path.Combine(local, oldName, RcloneVersion, "rclone.exe");
                if (File.Exists(old) && new FileInfo(old).Length == s.Length) return old;
            }
            string dir = Path.Combine(local, App.Name, RcloneVersion);
            string target = Path.Combine(dir, "rclone.exe");
            if (!File.Exists(target) || new FileInfo(target).Length != s.Length)
            {
                Console.WriteLine(L.T("  Preparando rclone ") + RcloneVersion + L.T(" (solo la primera vez)..."));
                Directory.CreateDirectory(dir);
                string tmp = target + ".tmp";
                using (FileStream f = File.Create(tmp)) s.CopyTo(f);
                if (File.Exists(target)) File.Delete(target);
                File.Move(tmp, target);
            }
            return target;
        }
    }

    internal static bool IsAdmin()
    {
        return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    }

    // ------------------------------------------------------------------ helpers de opciones

    static int ChooseMode()
    {
        return ChooseMode(L.T("Por defecto  (recomendada, muestra el progreso)"), L.T("Guiada      (te pregunto cada opción)"));
    }

    static int ChooseMode(string def, string guided)
    {
        Console.WriteLine(L.T("  Configuración:"));
        Console.WriteLine("    1) " + def);
        Console.WriteLine("    2) " + guided);
        Console.WriteLine(L.T("    0) Volver"));
        while (true)
        {
            string m = Ask(L.T("Elegí"), "1");
            if (m == "0") return 0;
            if (m == "1") return 1;
            if (m == "2") return 2;
            Warn(L.T("Opción inválida."));
        }
    }

    static void AddValue(List<string> flags, string flag, string value, string skipIf)
    {
        if (value == null || value == skipIf || value == "") return;
        flags.Add(flag);
        flags.Add(value);
    }

    static void AddLogFile(List<string> flags, string verb)
    {
        if (!AskYesNo(L.T("¿Guardar un registro (log) en un archivo?"), false)) return;
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string def = Path.Combine(desktop, "rclone-" + verb + "-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".log");
        flags.Add("--log-file");
        flags.Add(Ask(L.T("Archivo de log"), def));
        flags.Add("--log-level");
        flags.Add("INFO");
    }

    static bool Put(List<string> kv, string key, string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        kv.Add(key);
        kv.Add(value);
        return true;
    }

    // ------------------------------------------------------------------ comillas de Windows

    internal static string JoinArgs(List<string> args)
    {
        StringBuilder sb = new StringBuilder();
        foreach (string a in args)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(Quote(a));
        }
        return sb.ToString();
    }

    internal static string Quote(string a)
    {
        if (a.Length > 0 && a.IndexOfAny(new char[] { ' ', '\t', '"' }) < 0) return a;
        StringBuilder sb = new StringBuilder("\"");
        int bs = 0;
        foreach (char c in a)
        {
            if (c == '\\') { bs++; continue; }
            if (c == '"') { sb.Append('\\', bs * 2 + 1); sb.Append('"'); bs = 0; continue; }
            sb.Append('\\', bs); bs = 0;
            sb.Append(c);
        }
        sb.Append('\\', bs * 2);
        sb.Append('"');
        return sb.ToString();
    }

    internal static List<string> SplitArgs(string line)
    {
        List<string> list = new List<string>();
        if (string.IsNullOrEmpty(line)) return list;
        StringBuilder cur = new StringBuilder();
        bool inQ = false, any = false;
        foreach (char c in line)
        {
            if (c == '"') { inQ = !inQ; any = true; continue; }
            if (!inQ && (c == ' ' || c == '\t'))
            {
                if (any) { list.Add(cur.ToString()); cur.Length = 0; any = false; }
                continue;
            }
            cur.Append(c); any = true;
        }
        if (any) list.Add(cur.ToString());
        return list;
    }

    // ------------------------------------------------------------------ consola

    static void Header()
    {
        try { Console.Clear(); } catch (IOException) { }
        Color(ConsoleColor.Cyan, "  ==============================================================");
        Color(ConsoleColor.Cyan, "    " + App.Name.ToUpperInvariant() + " " + App.Version + "   |   rclone v" + RcloneVersion + "   |   " + (IsAdmin() ? L.T("Administrador") : L.T("Usuario normal")));
        Color(ConsoleColor.Cyan, "  ==============================================================");
    }

    static void Title(string t)
    {
        Console.WriteLine();
        Color(ConsoleColor.Yellow, "  " + t);
    }

    static string Ask(string prompt, string def)
    {
        Console.Write("  " + prompt + (string.IsNullOrEmpty(def) ? "" : " [" + def + "]") + ": ");
        string s = Console.ReadLine();
        if (s == null) Environment.Exit(0); // entrada cerrada
        s = s.Trim();
        return s == "" && def != null ? def : s;
    }

    static string AskRequired(string prompt)
    {
        while (true)
        {
            string s = Ask(prompt, "");
            if (s != "") return s;
            Warn(L.T("Este dato es obligatorio."));
        }
    }

    static bool AskYesNo(string prompt, bool def)
    {
        while (true)
        {
            string s = Ask(prompt + (def ? L.T(" (S/n)") : L.T(" (s/N)")), "").ToLowerInvariant();
            if (s == "") return def;
            if (s == "s" || s == "si" || s == L.T("sí") || s == "y") return true;
            if (s == "n" || s == "no") return false;
        }
    }

    static string AskPassword(string prompt)
    {
        Console.Write("  " + prompt + ": ");
        if (Console.IsInputRedirected) { string l = Console.ReadLine(); return l == null ? "" : l; }
        StringBuilder sb = new StringBuilder();
        while (true)
        {
            ConsoleKeyInfo k = Console.ReadKey(true);
            if (k.Key == ConsoleKey.Enter) break;
            if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) { sb.Length--; Console.Write("\b \b"); } continue; }
            if (k.KeyChar == '\0') continue;
            sb.Append(k.KeyChar);
            Console.Write('*');
        }
        Console.WriteLine();
        return sb.ToString();
    }

    static void Pause()
    {
        Console.WriteLine();
        Console.Write(L.T("  Presioná Enter para volver al menú..."));
        Console.ReadLine();
    }

    static void Color(ConsoleColor c, string text)
    {
        ConsoleColor old = Console.ForegroundColor;
        Console.ForegroundColor = c;
        Console.WriteLine(text);
        Console.ForegroundColor = old;
    }

    static void Ok(string t) { Color(ConsoleColor.Green, "  OK  " + t); }
    static void Warn(string t) { Color(ConsoleColor.Yellow, "  !!  " + t); }
    static void Error(string t) { Color(ConsoleColor.Red, "  XX  " + t); }
}
