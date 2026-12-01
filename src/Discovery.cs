// Modo Discovery: dos PCs con CopyLightRay se encuentran en la red local y una usa una carpeta de la otra.
//
//  - La PC que comparte levanta "rclone serve sftp" (SFTP = FTP cifrado) sobre la carpeta elegida, con un
//    código de 8 caracteres como contraseña, y cada 1,5 s avisa por UDP broadcast (puerto 47100) que está
//    disponible: nombre del equipo, nombre de la carpeta (no la ruta), puerto y si se puede escribir.
//  - La otra PC escucha esos avisos y la muestra en una lista. Con el código, la conexión se define con
//    variables de entorno RCLONE_CONFIG_LAN_<EQUIPO>_..., que heredan todos los rclone que lanza el programa:
//    no se guarda en rclone.conf y desaparece al cerrar CopyLightRay.
//  - Como administrador, el programa abre en el Firewall de Windows solo los puertos 47100-47110 y solo para la
//    red local (remoteip=localsubnet), y borra esas reglas al cerrar la ventana.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

class Peer
{
    public string Id, Pc, Ip, Folder, Version;
    public string KeyBlob, ProofB64;   // clave pública del servidor y prueba hecha con el código
    public int Port;
    public bool ReadOnly;
    public DateTime LastSeen;

    public string Key { get { return Id + "|" + KeyBlob; } } // otra PC con el mismo id pero otra clave = otra fila
}

static class Discovery
{
    public const int UdpPort = 47100;
    public const int FirstPort = 47101, LastPort = 47110;
    public const int ProbeOffset = 10;           // la PC que comparte en el puerto P contesta consultas por UDP en P+10
    public const string User = "copylightray";
    // Las reglas llevan el número de proceso: al arrancar se borran las que dejó una copia que ya no existe
    // (por ejemplo, si se colgó o la cerraron a la fuerza), sin tocar las de otra copia abierta.
    static readonly string PidTag = " [pid " + Process.GetCurrentProcess().Id + "]";
    static readonly string RuleUdp = "CopyLightRay Discovery (UDP)" + PidTag;
    static readonly string RuleTcp = "CopyLightRay Discovery (TCP)" + PidTag;
    const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ"; // sin 0/O ni 1/I, para que no se confundan

    // Identifica a esta ventana en los avisos (para no listarse a sí misma).
    public static readonly string Id = Guid.NewGuid().ToString("N").Substring(0, 12);

    // Dónde escuchan el servidor y los avisos. En las pruebas (COPYLIGHTRAY_ESCUCHA=127.0.0.1) todo queda en
    // esta PC: Windows no pregunta por el firewall y no se toca ninguna regla.
    public static string BindIp
    {
        get
        {
#if NOADMIN_TEST
            string t = Environment.GetEnvironmentVariable("COPYLIGHTRAY_ESCUCHA");
            if (!string.IsNullOrEmpty(t)) return t;
#endif
            return "0.0.0.0";
        }
    }

    public static bool LoopbackOnly { get { return BindIp == "127.0.0.1"; } }

    // Nombre del equipo que se anuncia. En las capturas (solo versión de prueba) se pueden mostrar datos de
    // ejemplo en lugar del nombre y la IP reales: COPYLIGHTRAY_EQUIPO, COPYLIGHTRAY_IP_DEMO (esta PC) y
    // COPYLIGHTRAY_IP_OTRA (cómo se ve 127.0.0.1, la otra PC de la prueba).
    public static string PcName
    {
        get
        {
#if NOADMIN_TEST
            string t = Environment.GetEnvironmentVariable("COPYLIGHTRAY_EQUIPO");
            if (!string.IsNullOrEmpty(t)) return t;
#endif
            return Environment.MachineName;
        }
    }

    public static string ShownIp(string ip)
    {
#if NOADMIN_TEST
        string t = Environment.GetEnvironmentVariable("COPYLIGHTRAY_IP_OTRA");
        if (!string.IsNullOrEmpty(t) && ip == "127.0.0.1") return t;
#endif
        return ip;
    }

    public static string RealIp(string ip)
    {
#if NOADMIN_TEST
        string t = Environment.GetEnvironmentVariable("COPYLIGHTRAY_IP_OTRA");
        if (!string.IsNullOrEmpty(t) && ip == t) return "127.0.0.1";
#endif
        return ip;
    }

    public static string NewCode()
    {
#if NOADMIN_TEST
        string fixedCode = Environment.GetEnvironmentVariable("COPYLIGHTRAY_CODIGO");
        if (!string.IsNullOrEmpty(fixedCode)) return fixedCode;
#endif
        byte[] b = new byte[8];
        using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider()) rng.GetBytes(b);
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < 8; i++)
        {
            if (i == 4) sb.Append('-');
            sb.Append(Alphabet[b[i] % Alphabet.Length]); // 256 es múltiplo de 32: sin sesgo
        }
        return sb.ToString();
    }

    // "k7p4 9qxm" -> "K7P49QXM" (la contraseña real, sin guion ni espacios)
    public static string Normalize(string code)
    {
        return Regex.Replace((code ?? "").ToUpperInvariant(), "[^A-Z0-9]", "");
    }

    public static bool ValidCode(string code)
    {
        return Normalize(code).Length == 8;
    }

    // ------------------------------------------------------------------ red

    public class Net
    {
        public IPAddress Ip, Broadcast;
        public bool HasGateway; // las placas virtuales (Hyper-V, VMware, WSL) no tienen puerta de enlace
    }

    public static List<Net> LocalNetworks()
    {
        List<Net> list = new List<Net>();
        try
        {
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                bool gw = false;
                foreach (GatewayIPAddressInformation g in ni.GetIPProperties().GatewayAddresses)
                    if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) gw = true;
                foreach (UnicastIPAddressInformation u in ni.GetIPProperties().UnicastAddresses)
                {
                    if (u.Address.AddressFamily != AddressFamily.InterNetwork || u.IPv4Mask == null) continue;
                    byte[] ip = u.Address.GetAddressBytes(), mask = u.IPv4Mask.GetAddressBytes();
                    if (ip[0] == 169 && ip[1] == 254) continue; // sin DHCP: no sirve
                    byte[] bc = new byte[4];
                    for (int i = 0; i < 4; i++) bc[i] = (byte)(ip[i] | ~mask[i]);
                    Net n = new Net();
                    n.Ip = u.Address;
                    n.Broadcast = new IPAddress(bc);
                    n.HasGateway = gw;
                    list.Add(n);
                }
            }
        }
        catch { }
        return list;
    }

    public static string LocalIps()
    {
#if NOADMIN_TEST
        string demo = Environment.GetEnvironmentVariable("COPYLIGHTRAY_IP_DEMO");
        if (!string.IsNullOrEmpty(demo)) return demo;
#endif
        List<string> ips = new List<string>(), all = new List<string>();
        foreach (Net n in LocalNetworks())
        {
            all.Add(n.Ip.ToString());
            if (n.HasGateway) ips.Add(n.Ip.ToString());
        }
        if (ips.Count == 0) ips = all;
        return ips.Count == 0 ? L.T("(sin red)") : string.Join("  ·  ", ips.ToArray());
    }

    public static int FreePort()
    {
        // se consulta la lista de puertos en uso (abrir uno de prueba haría saltar la pregunta del firewall)
        HashSet<int> used = new HashSet<int>();
        try { foreach (IPEndPoint ep in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()) used.Add(ep.Port); }
        catch { }
        for (int p = FirstPort; p <= LastPort; p++)
            if (!used.Contains(p)) return p;
        return -1;
    }

    // ------------------------------------------------------------------ firewall

    static int Netsh(string args)
    {
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo("netsh.exe", "advfirewall firewall " + args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                p.StandardOutput.ReadToEnd();
                p.WaitForExit(15000);
                return p.ExitCode;
            }
        }
        catch { return -1; }
    }

    static string NetshOut(string args)
    {
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo("netsh.exe", "advfirewall firewall " + args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            using (Process p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd();
                p.WaitForExit(30000);
                return o;
            }
        }
        catch { return ""; }
    }

    public static bool FirewallOpened;
    public static bool FirewallPublic;   // las reglas también valen en redes públicas (el usuario lo confirmó)

    // Abre UDP 47100 y 47111-47120 (avisos y consultas, para CopyLightRay.exe) y TCP 47101-47110 (datos, para
    // rclone.exe), solo para la red local. Las reglas nombran el programa: así Windows no muestra su pregunta de
    // "permitir acceso" (si alguien toca Cancelar ahí, Windows crea una regla de bloqueo que gana sobre cualquier
    // permiso). En redes públicas solo si el usuario lo confirmó. null = bien.
    public static string OpenFirewall(bool includePublic)
    {
#if NOADMIN_TEST
        // capturas con datos de ejemplo: se muestra como en la versión real (sin tocar el firewall)
        if (LoopbackOnly && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("COPYLIGHTRAY_IP_DEMO"))) { FirewallPublic = includePublic; return null; }
#endif
        if (LoopbackOnly) { FirewallPublic = includePublic; return L.T("Prueba en esta PC (127.0.0.1): no hace falta el firewall."); }
        if (!ConsoleMenu.IsAdmin()) return L.T("Sin administrador no se puede abrir el Firewall de Windows: si no aparecen equipos o no conecta, abrí CopyLightRay como administrador.");
        CloseFirewall();
        string profile = includePublic ? "private,domain,public" : "private,domain";
        // con Tailscale instalado también los equipos de esa red privada (100.64.0.0/10), que no son "la subred local"
        string remote = "localsubnet" + (Tailscale.Installed ? ",100.64.0.0/10" : "");
        int a = Netsh("add rule name=\"" + RuleUdp + "\" dir=in action=allow program=\"" + System.Windows.Forms.Application.ExecutablePath + "\" protocol=UDP localport=" + UdpPort + "," + (FirstPort + ProbeOffset) + "-" + (LastPort + ProbeOffset) + " remoteip=" + remote + " profile=" + profile);
        int b = Netsh("add rule name=\"" + RuleTcp + "\" dir=in action=allow program=\"" + ConsoleMenu.rclone + "\" protocol=TCP localport=" + FirstPort + "-" + LastPort + " remoteip=" + remote + " profile=" + profile);
        FirewallOpened = a == 0 || b == 0;
        FirewallPublic = includePublic;
        if (a != 0 || b != 0) return L.T("No se pudo crear la regla del Firewall de Windows (netsh). Si otro firewall o antivirus controla la red, permití los puertos 47100-47120 en la red local.");
        return null;
    }

    public static void CloseFirewall()
    {
        if (!ConsoleMenu.IsAdmin() || LoopbackOnly) return;
        Netsh("delete rule name=\"" + RuleUdp + "\"");
        Netsh("delete rule name=\"" + RuleTcp + "\"");
        FirewallOpened = false;
    }

    static readonly Regex ruleName = new Regex(@"CopyLightRay Discovery \([^)\r\n]*\)(?: \[pid (\d+)\])?");

    // Reglas que quedaron de una copia que ya no está abierta (se colgó, la cerraron a la fuerza, o versiones
    // anteriores sin número de proceso). Se separa del borrado para poder probarlo sin ser administrador.
    public static List<string> StaleRules(string netshOutput, Func<int, bool> alive)
    {
        List<string> stale = new List<string>();
        foreach (Match m in ruleName.Matches(netshOutput ?? ""))
        {
            string name = m.Value;
            if (stale.Contains(name)) continue;
            int pid;
            if (!m.Groups[1].Success || !int.TryParse(m.Groups[1].Value, out pid) || !alive(pid)) stale.Add(name);
        }
        return stale;
    }

    static bool IsCopyLightRay(int pid)
    {
        try { return Process.GetProcessById(pid).ProcessName.StartsWith(App.Name, StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    // Al arrancar (como administrador): borra las reglas huérfanas. Devuelve cuántas borró.
    public static int CleanupStaleRules()
    {
        if (!ConsoleMenu.IsAdmin()) return 0;
        int n = 0;
        foreach (string name in StaleRules(NetshOut("show rule name=all dir=in"), IsCopyLightRay))
            if (Netsh("delete rule name=\"" + name + "\"") == 0) n++;
        return n;
    }

    // ------------------------------------------------------------------ conexión del lado que usa

    // "lan_notebook": nombre de la conexión para el equipo (solo letras, números y _).
    public static string RemoteNameFor(string pc)
    {
        string n = Regex.Replace((pc ?? "").ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
        if (n == "") n = "pc";
        if (n.Length > 24) n = n.Substring(0, 24);
        return "lan_" + n;
    }

    // nombre de la carpeta compartida de cada conexión (para «Crear carpeta … adentro» en el destino)
    public static readonly Dictionary<string, string> FolderOf = new Dictionary<string, string>();
    // clave del servidor de cada conexión (para recordar la tarea y volver a encontrar esa misma PC)
    public static readonly Dictionary<string, string> KeyOf = new Dictionary<string, string>();

    public static bool IsDiscoveryRemote(string remote)
    {
        return remote != null && remote.StartsWith("lan_");
    }

    // Define la conexión SFTP en las variables de entorno de este proceso (las heredan los rclone que se lanzan).
    // host_keys fija la clave del servidor ya verificada con el código: rclone corta la conexión, antes de mandar
    // la contraseña, si del otro lado aparece cualquier otra clave.
    public static void Define(string remote, string ip, int port, string code, string keyBlob)
    {
        string o, e;
        Util.Run("obscure " + Normalize(code), out o, out e, null);
        string p = "RCLONE_CONFIG_" + remote.ToUpperInvariant() + "_";
        Environment.SetEnvironmentVariable(p + "TYPE", "sftp");
        Environment.SetEnvironmentVariable(p + "HOST", ip);
        Environment.SetEnvironmentVariable(p + "PORT", port.ToString());
        Environment.SetEnvironmentVariable(p + "USER", User);
        Environment.SetEnvironmentVariable(p + "PASS", o.Trim());
        Environment.SetEnvironmentVariable(p + "KEY_FILE", null);
        Environment.SetEnvironmentVariable(p + "HOST_KEYS", "ssh-rsa " + keyBlob);
        Environment.SetEnvironmentVariable(p + "KNOWN_HOSTS_FILE", null); // si estuviera, rclone ignora host_keys
        Environment.SetEnvironmentVariable(p + "DESCRIPTION", "CopyLightRay Discovery");
        KeyOf[remote] = keyBlob;
    }

    // PC vinculada: en lugar del código, la clave propia de esta PC (la otra la tiene en --authorized-keys).
    public static void DefineWithKey(string remote, string ip, int port, string keyBlob)
    {
        HostKey.Ensure();
        string p = "RCLONE_CONFIG_" + remote.ToUpperInvariant() + "_";
        Environment.SetEnvironmentVariable(p + "TYPE", "sftp");
        Environment.SetEnvironmentVariable(p + "HOST", ip);
        Environment.SetEnvironmentVariable(p + "PORT", port.ToString());
        Environment.SetEnvironmentVariable(p + "USER", User);
        Environment.SetEnvironmentVariable(p + "PASS", null);
        Environment.SetEnvironmentVariable(p + "KEY_FILE", HostKey.KeyFile);
        Environment.SetEnvironmentVariable(p + "HOST_KEYS", "ssh-rsa " + keyBlob);
        Environment.SetEnvironmentVariable(p + "KNOWN_HOSTS_FILE", null);
        Environment.SetEnvironmentVariable(p + "DESCRIPTION", "CopyLightRay Discovery");
        KeyOf[remote] = keyBlob;
    }

    public static bool IsDefined(string remote)
    {
        return Environment.GetEnvironmentVariable("RCLONE_CONFIG_" + remote.ToUpperInvariant() + "_TYPE") != null;
    }

    public static void Forget(string remote)
    {
        string p = "RCLONE_CONFIG_" + remote.ToUpperInvariant() + "_";
        foreach (string k in new[] { "TYPE", "HOST", "PORT", "USER", "PASS", "KEY_FILE", "HOST_KEYS", "KNOWN_HOSTS_FILE", "DESCRIPTION" })
            Environment.SetEnvironmentVariable(p + k, null);
        KeyOf.Remove(remote);
    }

    // ¿Este aviso lo hizo una PC que conoce el código? Sin esto, otra PC podría anunciarse con el mismo nombre
    // y recibir la contraseña o los archivos. Lento a propósito (~0,3 s).
    public static bool Verify(Peer p, string code)
    {
        if (p == null || string.IsNullOrEmpty(p.KeyBlob) || string.IsNullOrEmpty(p.ProofB64)) return false;
        return Proof.Check(Proof.Key(code, p.Id), Proof.Message(p.Id, p.Pc, p.Folder, p.Port, p.ReadOnly, p.KeyBlob), p.ProofB64);
    }

    // Para una IP escrita a mano (redes que bloquean los avisos): se le pide el aviso directamente.
    public static Peer Probe(string ip, int port, int timeoutMs)
    {
        try
        {
            using (UdpClient u = LoopbackOnly ? new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)) : new UdpClient())
            {
                u.Client.ReceiveTimeout = timeoutMs;
                byte[] q = Encoding.UTF8.GetBytes("{\"app\":\"" + App.Name + "\",\"proto\":1,\"probe\":1}");
                IPEndPoint to = new IPEndPoint(IPAddress.Parse(ip), port + ProbeOffset);
                DateTime end = DateTime.Now.AddMilliseconds(timeoutMs);
                for (int attempt = 0; attempt < 3 && DateTime.Now < end; attempt++)
                {
                    u.Send(q, q.Length, to);
                    try
                    {
                        IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                        byte[] data = u.Receive(ref from);
                        if (!from.Address.Equals(to.Address)) continue;
                        Peer p = Parse(data, from);
                        if (p != null && p.Port == port) return p;
                    }
                    catch (SocketException) { }
                }
            }
        }
        catch { }
        return null;
    }

    // ------------------------------------------------------------------ avisos por UDP

    static readonly JavaScriptSerializer json = new JavaScriptSerializer();

    // El aviso firmado: proofKey = Proof.Key(código, Id). Los textos van recortados igual que los lee la otra PC.
    public static byte[] Announcement(string folder, int port, bool readOnly, byte[] proofKey)
    {
        string pc = Clean(PcName, 40), f = Clean(folder, 60);
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["app"] = App.Name;
        d["proto"] = 1;
        d["id"] = Id;
        d["pc"] = pc;
        d["folder"] = f;
        d["port"] = port;
        d["mode"] = readOnly ? "ro" : "rw";
        d["ver"] = App.Version;
        d["key"] = HostKey.PublicBlob;
        d["proof"] = Proof.Sign(proofKey, Proof.Message(Id, pc, f, port, readOnly, HostKey.PublicBlob));
        return Encoding.UTF8.GetBytes(json.Serialize(d));
    }

    public static bool IsProbe(byte[] data)
    {
        if (data == null || data.Length > 256) return false;
        try
        {
            Dictionary<string, object> d = json.DeserializeObject(Encoding.UTF8.GetString(data)) as Dictionary<string, object>;
            return d != null && Util.Str(d, "app") == App.Name && Util.Str(d, "probe") == "1";
        }
        catch { return false; }
    }

    // Lo que llega de la red no es confiable: se valida todo y se recortan los textos.
    public static Peer Parse(byte[] data, IPEndPoint from)
    {
        if (data == null || data.Length > 4096) return null;
        Dictionary<string, object> d;
        try { d = json.DeserializeObject(Encoding.UTF8.GetString(data)) as Dictionary<string, object>; }
        catch { return null; }
        if (d == null || Util.Str(d, "app") != App.Name || Util.Str(d, "proto") != "1") return null;
        int port;
        if (!int.TryParse(Util.Str(d, "port"), out port) || port < FirstPort || port > LastPort) return null;
        Peer p = new Peer();
        p.Id = Clean(Util.Str(d, "id"), 20);
        p.Pc = Clean(Util.Str(d, "pc"), 40);
        p.Folder = Clean(Util.Str(d, "folder"), 60);
        p.Version = Clean(Util.Str(d, "ver"), 10);
        p.ReadOnly = Util.Str(d, "mode") != "rw";
        p.KeyBlob = Util.Str(d, "key");
        p.ProofB64 = Util.Str(d, "proof");
        if (p.KeyBlob.Length > 1200 || !Regex.IsMatch(p.KeyBlob, "^[A-Za-z0-9+/=]+$") || p.ProofB64.Length > 100) return null;
        p.Port = port;
        p.Ip = from.Address.ToString();
        p.LastSeen = DateTime.Now;
        if (p.Id == "" || p.Id == Id) return null;
        return p;
    }

    static string Clean(string s, int max)
    {
        s = Regex.Replace(s ?? "", @"[\x00-\x1f\x7f]", "").Trim();
        return s.Length > max ? s.Substring(0, max) : s;
    }

    // Envía el aviso a cada red local (broadcast dirigido), a 255.255.255.255 y a esta misma PC.
    public static void Send(UdpClient udp, byte[] msg)
    {
        List<IPAddress> targets = new List<IPAddress>();
        if (!LoopbackOnly)
        {
            foreach (Net n in LocalNetworks()) targets.Add(n.Broadcast);
            targets.Add(IPAddress.Broadcast);
        }
        targets.Add(IPAddress.Loopback);
        foreach (IPAddress a in targets)
        {
            try { udp.Send(msg, msg.Length, new IPEndPoint(a, UdpPort)); } catch { }
        }
    }
}

// Escucha los avisos de otras PCs. Varias instancias en la misma PC pueden escuchar a la vez (ReuseAddress).
class PeerListener : IDisposable
{
    UdpClient udp;
    Thread thread;
    volatile bool stop;
    public event Action<Peer> Seen;
    public string Error;

    public void Start()
    {
        try
        {
            udp = new UdpClient();
            udp.ExclusiveAddressUse = false;
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Parse(Discovery.BindIp), Discovery.UdpPort));
        }
        catch (Exception ex) { Error = ex.Message; return; }
        thread = new Thread(Loop);
        thread.IsBackground = true;
        thread.Start();
    }

    void Loop()
    {
        while (!stop)
        {
            try
            {
                IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                byte[] data = udp.Receive(ref from);
                Peer p = Discovery.Parse(data, from);
                if (p != null && Seen != null) Seen(p);
            }
            catch { if (stop) return; Thread.Sleep(200); }
        }
    }

    public void Dispose()
    {
        stop = true;
        try { if (udp != null) udp.Close(); } catch { }
    }
}

// La carpeta compartida: rclone serve sftp + avisos periódicos. Se corta sola si alguien prueba muchos códigos.
class Share : IDisposable
{
    public string Folder, Code;
    public bool ReadOnly;
    public bool AllowLinking = true;               // aceptar pedidos de «Recordar esta PC»
    public int Port;
    public event Action<string, bool> Activity;   // texto, es error
    public event Action Stopped;
    public event Action<string> Paired;           // nombre de la PC que quedó vinculada
    byte[] proofKey;

    Process proc;
    UdpClient udp;
    System.Threading.Timer timer;
    int failed;
    readonly HashSet<string> seenIps = new HashSet<string>();
    volatile bool disposed;

    public const int MaxFailed = 10;

    public string Start()
    {
        Port = Discovery.FreePort();
        if (Port < 0) return L.T("Los puertos 47101 a 47110 están ocupados. Cerrá otras copias de CopyLightRay que estén compartiendo.");
        Code = Discovery.NewCode();

        // claves autorizadas: solo las PCs vinculadas a ESTA carpeta (sin ninguna, el archivo queda vacío y solo
        // entra quien tenga el código; sin el archivo, rclone leería ~/.ssh/authorized_keys)
        string dir = App.DataDir("discovery");
        string noKeys = Path.Combine(dir, "authorized_keys-" + Port);
        File.WriteAllText(noKeys, Linked.AuthorizedKeysFor(Folder), new UTF8Encoding(false));
        try { File.Delete(Path.Combine(dir, "authorized_keys-vacio")); } catch { } // nombre de versiones anteriores

        // "D:\" tal cual rompería las comillas (\" escapa la comilla): la raíz de una unidad va como "D:\."
        string folderArg = Folder.TrimEnd('\\');
        if (folderArg.EndsWith(":")) folderArg += "\\.";
        // clave propia y fija del servidor (la que va en el aviso firmado); la primera vez se crea (~1-3 s)
        HostKey.Ensure();
        proofKey = Proof.Key(Code, Discovery.Id);

        string args = "serve sftp \"" + folderArg + "\"" +
            " --addr " + Discovery.BindIp + ":" + Port +
            " --user " + Discovery.User + " --pass " + Discovery.Normalize(Code) +
            " --authorized-keys \"" + noKeys + "\"" +
            " --key \"" + HostKey.KeyFile + "\"" +
            (ReadOnly ? " --read-only" : "") +
            " --dir-cache-time 2s -v --stats 0";
        ProcessStartInfo psi = new ProcessStartInfo(ConsoleMenu.rclone, args);
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardError = true;
        psi.RedirectStandardOutput = true;
        psi.StandardErrorEncoding = Encoding.UTF8;
        try { proc = Process.Start(psi); }
        catch (Exception ex) { return ex.Message; }
        KillWithApp.Add(proc);
        proc.EnableRaisingEvents = true;
        proc.ErrorDataReceived += delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) OnLog(e.Data); };
        proc.OutputDataReceived += delegate { };
        proc.Exited += delegate { if (!disposed) { Say(L.T("El servidor se detuvo."), true); if (Stopped != null) Stopped(); } };
        proc.BeginErrorReadLine();
        proc.BeginOutputReadLine();

        udp = Discovery.LoopbackOnly ? new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)) : new UdpClient();
        udp.EnableBroadcast = true;
        byte[] msg = Discovery.Announcement(Path.GetFileName(Folder.TrimEnd('\\')) == "" ? Folder : Path.GetFileName(Folder.TrimEnd('\\')), Port, ReadOnly, proofKey);
        timer = new System.Threading.Timer(delegate { if (!disposed) Discovery.Send(udp, msg); }, null, 0, 1500);

        // contesta las consultas directas (IP escrita a mano) con el mismo aviso firmado
        try
        {
            probe = new UdpClient(new IPEndPoint(IPAddress.Parse(Discovery.BindIp), Port + Discovery.ProbeOffset));
            Thread t = new Thread(delegate ()
            {
                while (!disposed)
                {
                    try
                    {
                        IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                        byte[] q = probe.Receive(ref from);
                        Dictionary<string, object> pair;
                        if (Discovery.IsProbe(q)) probe.Send(msg, msg.Length, from);
                        else if (Linked.IsPairRequest(q, out pair))
                        {
                            // «Recordar esta PC» desde la otra: firmado con el código, si no, ni se contesta
                            string pc = Linked.HandlePair(pair, proofKey, Folder, AllowLinking, probe, from);
                            if (pc != null)
                            {
                                Say(pc + L.T(" quedó vinculada: la próxima vez que compartas esta carpeta entra sin código."), false);
                                if (Paired != null) Paired(pc);
                            }
                        }
                    }
                    catch { if (disposed) return; Thread.Sleep(100); }
                }
            });
            t.IsBackground = true;
            t.Start();
        }
        catch (Exception ex) { Say(L.T("No se pudo atender consultas directas por IP: ") + ex.Message, true); }
        return null;
    }

    UdpClient probe;

    static readonly Regex login = new Regex(@"serve sftp ([0-9.]+):\d+->.*SSH login from");
    static readonly Regex loginFail = new Regex(@"serve sftp ([0-9.]+):\d+->.*SSH login failed");
    static readonly Regex moved = new Regex(@"INFO\s*:\s*(.+?)\.[0-9a-f]{8}\.partial: Moved \(server-side\) to: (.+)$");

    void OnLog(string line)
    {
        Match m;
        if ((m = loginFail.Match(line)).Success)
        {
            failed++; // cualquier intento fallido cuenta para el corte de seguridad
            Say((line.Contains("password rejected") ? L.T("Código incorrecto desde ") : L.T("Intento de conexión rechazado desde ")) +
                Discovery.ShownIp(m.Groups[1].Value) + " (" + failed + "/" + MaxFailed + ")", true);
            if (failed >= MaxFailed)
            {
                Say(L.T("Demasiados códigos incorrectos: se dejó de compartir por seguridad."), true);
                Dispose();
                if (Stopped != null) Stopped();
            }
            return;
        }
        if ((m = login.Match(line)).Success)
        {
            lock (seenIps) { if (!seenIps.Add(m.Groups[1].Value)) return; }
            Say(L.T("Conectado: ") + Discovery.ShownIp(m.Groups[1].Value), false);
            return;
        }
        if ((m = moved.Match(line)).Success) { Say(L.T("Recibido: ") + m.Groups[2].Value, false); return; }
        if (line.Contains("ERROR") && !line.Contains("SSH login")) Say(Regex.Replace(line, @"^\S+ \S+ ERROR\s*:\s*", ""), true);
    }

    void Say(string text, bool error)
    {
        if (Activity != null) Activity(DateTime.Now.ToString("HH:mm:ss") + "  " + text, error);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { if (timer != null) timer.Dispose(); } catch { }
        try { if (udp != null) udp.Close(); } catch { }
        try { if (probe != null) probe.Close(); } catch { }
        try { if (proc != null && !proc.HasExited) proc.Kill(); } catch { }
    }
}

// Job de Windows: si CopyLightRay se cierra o se cuelga, el servidor rclone muere con él (no queda una carpeta compartida suelta).
static class KillWithApp
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateJobObject(IntPtr a, string name);
    [DllImport("kernel32.dll")]
    static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);
    [DllImport("kernel32.dll")]
    static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [StructLayout(LayoutKind.Sequential)]
    struct BasicLimit
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct IoCounters { public ulong a, b, c, d, e, f; }
    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedLimit
    {
        public BasicLimit Basic;
        public IoCounters Io;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    static IntPtr job = IntPtr.Zero;

    public static void Add(Process p)
    {
        try
        {
            if (job == IntPtr.Zero)
            {
                job = CreateJobObject(IntPtr.Zero, null);
                ExtendedLimit info = new ExtendedLimit();
                info.Basic.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                int len = Marshal.SizeOf(typeof(ExtendedLimit));
                IntPtr ptr = Marshal.AllocHGlobal(len);
                Marshal.StructureToPtr(info, ptr, false);
                SetInformationJobObject(job, 9, ptr, (uint)len); // JobObjectExtendedLimitInformation
                Marshal.FreeHGlobal(ptr);
            }
            AssignProcessToJobObject(job, p.Handle);
        }
        catch { }
    }
}
