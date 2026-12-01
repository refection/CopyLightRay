// PCs vinculadas: la memoria de Discovery, para no escribir el código cada vez.
//
//  - La primera vez se conecta con el código, como siempre. Si el usuario deja tildado «Recordar esta PC», el
//    cliente le manda a la otra PC su clave pública (la misma clave RSA propia de esta PC, ver HostKey) en un
//    mensaje firmado con el código: así la otra PC sabe que viene de quien conoce el código.
//  - La PC que comparte la anota como «puede entrar sin código a ESTA carpeta» y, desde la próxima vez que la
//    comparta, rclone serve sftp la acepta por clave (--authorized-keys), como SSH.
//  - El cliente anota la PC (su clave de servidor, la carpeta y la última IP). Para volver a conectarse la busca
//    por esa clave (no por el nombre: otra PC podría llamarse igual) y rclone solo acepta esa clave exacta.
//  - Se guarda en Documentos\CopyLightRay\discovery\vinculadas.json. Se puede quitar desde «PCs vinculadas...».
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Una PC que esta PC recuerda (para usar su carpeta sin código).
class KnownPc
{
    public string Pc, Key, Folder, Ip, Remote, Since;
    public int Port;
    public bool ReadOnly;
    public string Net = "lan"; // lan | tailscale
}

// Una PC que puede entrar sin código a una carpeta de esta PC.
class AllowedPc
{
    public string Pc, Key, Path, Since;
}

static class Linked
{
    static readonly object gate = new object();

    static string StoreFile { get { return Path.Combine(App.DataDir("discovery"), "vinculadas.json"); } }

    // ------------------------------------------------------------------ guardar y leer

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

    static void Save(Dictionary<string, object> d)
    {
        try { File.WriteAllText(StoreFile, Util.ToJson(d), Encoding.UTF8); } catch { }
    }

    static List<Dictionary<string, object>> List(Dictionary<string, object> d, string key)
    {
        List<Dictionary<string, object>> r = new List<Dictionary<string, object>>();
        object v;
        object[] arr = d.TryGetValue(key, out v) ? v as object[] : null;
        System.Collections.ArrayList al = v as System.Collections.ArrayList;
        if (arr == null && al != null) arr = al.ToArray();
        if (arr != null) foreach (object o in arr) { Dictionary<string, object> x = o as Dictionary<string, object>; if (x != null) r.Add(x); }
        return r;
    }

    public static List<KnownPc> Known()
    {
        List<KnownPc> r = new List<KnownPc>();
        lock (gate)
            foreach (Dictionary<string, object> x in List(Load(), "conozco"))
            {
                KnownPc k = new KnownPc();
                k.Pc = Util.Str(x, "pc"); k.Key = Util.Str(x, "key"); k.Folder = Util.Str(x, "folder");
                k.Ip = Util.Str(x, "ip"); k.Remote = Util.Str(x, "remote"); k.Since = Util.Str(x, "since");
                k.Port = (int)Util.Num(x, "port"); k.ReadOnly = Util.Str(x, "ro") == "True";
                k.Net = Util.Str(x, "net") == "" ? "lan" : Util.Str(x, "net");
                if (k.Key != "" && k.Remote != "") r.Add(k);
            }
        return r;
    }

    public static List<AllowedPc> Allowed()
    {
        List<AllowedPc> r = new List<AllowedPc>();
        lock (gate)
            foreach (Dictionary<string, object> x in List(Load(), "permito"))
            {
                AllowedPc a = new AllowedPc();
                a.Pc = Util.Str(x, "pc"); a.Key = Util.Str(x, "key"); a.Path = Util.Str(x, "path"); a.Since = Util.Str(x, "since");
                if (a.Key != "" && a.Path != "") r.Add(a);
            }
        return r;
    }

    static void Write(List<KnownPc> known, List<AllowedPc> allowed)
    {
        Dictionary<string, object> d = Load();
        if (known != null)
        {
            List<object> l = new List<object>();
            foreach (KnownPc k in known)
            {
                Dictionary<string, object> x = new Dictionary<string, object>();
                x["pc"] = k.Pc; x["key"] = k.Key; x["folder"] = k.Folder; x["ip"] = k.Ip; x["port"] = k.Port;
                x["remote"] = k.Remote; x["ro"] = k.ReadOnly; x["since"] = k.Since; x["net"] = k.Net;
                l.Add(x);
            }
            d["conozco"] = l;
        }
        if (allowed != null)
        {
            List<object> l = new List<object>();
            foreach (AllowedPc a in allowed)
            {
                Dictionary<string, object> x = new Dictionary<string, object>();
                x["pc"] = a.Pc; x["key"] = a.Key; x["path"] = a.Path; x["since"] = a.Since;
                l.Add(x);
            }
            d["permito"] = l;
        }
        Save(d);
    }

    static bool SamePath(string a, string b)
    {
        return string.Equals((a ?? "").TrimEnd('\\'), (b ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    public static void Remember(KnownPc p)
    {
        lock (gate)
        {
            List<KnownPc> l = Known();
            l.RemoveAll(x => x.Key == p.Key && x.Folder == p.Folder);
            if (string.IsNullOrEmpty(p.Since)) p.Since = DateTime.Now.ToString("yyyy-MM-dd");
            l.Insert(0, p);
            if (l.Count > 50) l.RemoveRange(50, l.Count - 50);
            Write(l, null);
        }
    }

    public static void Forget(string key, string folder)
    {
        lock (gate)
        {
            List<KnownPc> l = Known();
            l.RemoveAll(x => x.Key == key && x.Folder == folder);
            Write(l, null);
        }
    }

    public static KnownPc Find(string key, string folder)
    {
        foreach (KnownPc k in Known()) if (k.Key == key && k.Folder == folder) return k;
        return null;
    }

    // La PC recordada para una conexión lan_x (si hay varias carpetas, la de esa carpeta; si no, la más reciente).
    public static KnownPc ForRemote(string remote, string folder, string key)
    {
        KnownPc any = null;
        foreach (KnownPc k in Known())
        {
            if (k.Remote != remote) continue;
            if (!string.IsNullOrEmpty(key) && k.Key != key) continue;
            if (!string.IsNullOrEmpty(folder) && k.Folder == folder) return k;
            if (any == null) any = k;
        }
        return string.IsNullOrEmpty(folder) ? any : null;
    }

    public static void UpdateAddress(string key, string folder, string ip, int port, string net)
    {
        lock (gate)
        {
            List<KnownPc> l = Known();
            bool changed = false;
            foreach (KnownPc k in l)
                if (k.Key == key && k.Folder == folder && (k.Ip != ip || k.Port != port || k.Net != net)) { k.Ip = ip; k.Port = port; k.Net = net; changed = true; }
            if (changed) Write(l, null);
        }
    }

    public static void Allow(AllowedPc a)
    {
        lock (gate)
        {
            List<AllowedPc> l = Allowed();
            l.RemoveAll(x => x.Key == a.Key && SamePath(x.Path, a.Path));
            if (string.IsNullOrEmpty(a.Since)) a.Since = DateTime.Now.ToString("yyyy-MM-dd");
            l.Insert(0, a);
            if (l.Count > 50) l.RemoveRange(50, l.Count - 50);
            Write(null, l);
        }
    }

    public static void Revoke(string key, string path)
    {
        lock (gate)
        {
            List<AllowedPc> l = Allowed();
            l.RemoveAll(x => x.Key == key && SamePath(x.Path, path));
            Write(null, l);
        }
    }

    public static bool IsAllowed(string key, string path)
    {
        foreach (AllowedPc a in Allowed()) if (a.Key == key && SamePath(a.Path, path)) return true;
        return false;
    }

    // Contenido de --authorized-keys para compartir esa carpeta: solo las PCs vinculadas a ESA carpeta.
    public static string AuthorizedKeysFor(string path)
    {
        StringBuilder sb = new StringBuilder();
        foreach (AllowedPc a in Allowed())
            if (SamePath(a.Path, path) && System.Text.RegularExpressions.Regex.IsMatch(a.Key, "^[A-Za-z0-9+/=]+$"))
                sb.Append("ssh-rsa ").Append(a.Key).Append(" copylightray-").Append(System.Text.RegularExpressions.Regex.Replace(a.Pc, "[^A-Za-z0-9_-]", "")).Append('\n');
        return sb.ToString();
    }

    // ------------------------------------------------------------------ lo último que se compartió

    public static string LastFolder { get { lock (gate) return Util.Str(Load(), "ultimaCarpeta"); } }
    public static bool LastWrite { get { lock (gate) return Util.Str(Load(), "ultimaEscritura") == "True"; } }
    public static bool AllowLinking { get { lock (gate) { string v = Util.Str(Load(), "permitirVincular"); return v == "" || v == "True"; } } }
    public static bool AutoShare { get { lock (gate) return Util.Str(Load(), "compartirAlAbrir") == "True"; } }

    public static void SaveShareSettings(string folder, bool write, bool allowLinking, bool autoShare)
    {
        lock (gate)
        {
            Dictionary<string, object> d = Load();
            d["ultimaCarpeta"] = folder; d["ultimaEscritura"] = write; d["permitirVincular"] = allowLinking; d["compartirAlAbrir"] = autoShare;
            Save(d);
        }
    }

    // ------------------------------------------------------------------ vincular (protocolo)

    // Mensaje del cliente: firmado con la clave derivada del código (la misma del aviso de la otra PC).
    static string PairMessage(string serverKey, string pc, string clientKey, string nonce)
    {
        return "CLRPAIR1|" + serverKey + "|" + pc + "|" + clientKey + "|" + nonce;
    }

    static string PairOkMessage(string nonce, string clientKey)
    {
        return "CLRPAIROK1|" + nonce + "|" + clientKey;
    }

    // Cliente: pide quedar vinculado. null = bien; si no, el motivo.
    public static string RequestPair(Peer peer, string code)
    {
        try
        {
            byte[] key = Proof.Key(code, peer.Id);
            string clientKey = HostKey.PublicBlob, pc = Discovery.PcName;
            byte[] nb = new byte[12];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider()) rng.GetBytes(nb);
            string nonce = Convert.ToBase64String(nb);
            Dictionary<string, object> m = new Dictionary<string, object>();
            m["app"] = App.Name; m["proto"] = 1; m["pair"] = 1;
            m["pc"] = pc; m["key"] = clientKey; m["nonce"] = nonce;
            m["mac"] = Proof.Sign(key, PairMessage(peer.KeyBlob, pc, clientKey, nonce));
            byte[] q = Encoding.UTF8.GetBytes(Util.ToJson(m));
            using (UdpClient u = Discovery.LoopbackOnly ? new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)) : new UdpClient())
            {
                u.Client.ReceiveTimeout = 1500;
                IPEndPoint to = new IPEndPoint(IPAddress.Parse(peer.Ip), peer.Port + Discovery.ProbeOffset);
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    u.Send(q, q.Length, to);
                    try
                    {
                        IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                        byte[] data = u.Receive(ref from);
                        if (!from.Address.Equals(to.Address)) continue;
                        Dictionary<string, object> r = Util.ParseObject(Encoding.UTF8.GetString(data));
                        if (r == null || Util.Str(r, "app") != App.Name || Util.Str(r, "nonce") != nonce) continue;
                        if (Util.Str(r, "pairno") == "1") return L.T("La otra PC no permite vincular PCs (lo puede activar al compartir).");
                        if (Util.Str(r, "pairok") == "1" && Proof.Check(key, PairOkMessage(nonce, clientKey), Util.Str(r, "mac"))) return null;
                    }
                    catch (SocketException) { }
                }
            }
            return L.T("La otra PC no respondió al pedido de vincular.");
        }
        catch (Exception ex) { return ex.Message; }
    }

    // PC que comparte: ¿es un pedido de vincular? (los que llegan de la red no son confiables: se valida todo)
    public static bool IsPairRequest(byte[] data, out Dictionary<string, object> m)
    {
        m = null;
        if (data == null || data.Length > 4096) return false;
        try { m = Util.ParseObject(Encoding.UTF8.GetString(data)); }
        catch { return false; }
        return m != null && Util.Str(m, "app") == App.Name && Util.Str(m, "pair") == "1";
    }

    // Contesta el pedido. Devuelve el nombre de la PC vinculada (o null si no se vinculó).
    public static string HandlePair(Dictionary<string, object> m, byte[] proofKey, string folderPath, bool allow, UdpClient sock, IPEndPoint from)
    {
        string pc = Util.Str(m, "pc"), clientKey = Util.Str(m, "key"), nonce = Util.Str(m, "nonce"), mac = Util.Str(m, "mac");
        if (pc.Length > 40 || clientKey.Length > 1200 || nonce.Length > 40 || mac.Length > 100) return null;
        if (!System.Text.RegularExpressions.Regex.IsMatch(clientKey, "^[A-Za-z0-9+/=]+$")) return null;
        pc = System.Text.RegularExpressions.Regex.Replace(pc, @"[\x00-\x1f\x7f]", "").Trim();
        // sin el código no hay firma válida: no se contesta nada
        if (!Proof.Check(proofKey, PairMessage(HostKey.PublicBlob, pc, clientKey, nonce), mac)) return null;
        Dictionary<string, object> r = new Dictionary<string, object>();
        r["app"] = App.Name; r["nonce"] = nonce;
        if (allow)
        {
            AllowedPc a = new AllowedPc();
            a.Pc = pc; a.Key = clientKey; a.Path = folderPath;
            Allow(a);
            r["pairok"] = 1;
            r["mac"] = Proof.Sign(proofKey, PairOkMessage(nonce, clientKey));
        }
        else r["pairno"] = 1;
        byte[] b = Encoding.UTF8.GetBytes(Util.ToJson(r));
        try { sock.Send(b, b.Length, from); } catch { }
        return allow ? pc : null;
    }

    // ------------------------------------------------------------------ volver a encontrar una PC vinculada

    // Busca la PC recordada por su clave y carpeta: primero en su última IP, después por los avisos de la red y,
    // si hay Tailscale, en los equipos de esa red. null = no apareció en ms milisegundos.
    public static Peer Locate(KnownPc k, int ms)
    {
        Peer found = null;
        object lk = new object();
        ManualResetEvent done = new ManualResetEvent(false);
        Action<Peer> offer = delegate (Peer p)
        {
            if (p == null || p.KeyBlob != k.Key || p.Folder != k.Folder) return;
            lock (lk) { if (found == null) { found = p; done.Set(); } }
        };
        List<string> ips = new List<string>();
        if (!string.IsNullOrEmpty(k.Ip)) ips.Add(k.Ip);
        foreach (TsPeer t in Tailscale.Peers()) if (t.Online && !ips.Contains(t.Ip)) ips.Add(t.Ip);
        if (ips.Count > 30) ips.RemoveRange(30, ips.Count - 30);

        // consultas directas: la última IP en su puerto primero, después todos los puertos de cada IP
        foreach (string ip in ips)
        {
            string ipc = ip;
            Task.Factory.StartNew(delegate
            {
                if (k.Port >= Discovery.FirstPort) offer(Discovery.Probe(ipc, k.Port, 1200));
                for (int port = Discovery.FirstPort; port <= Discovery.LastPort && found == null; port++)
                    if (port != k.Port) offer(Discovery.Probe(ipc, port, 600));
            });
        }
        // avisos de la red local
        PeerListener listener = null;
        try
        {
            listener = new PeerListener();
            listener.Seen += offer;
            listener.Start();
        }
        catch { }
        done.WaitOne(ms);
        if (listener != null) listener.Dispose();
        return found;
    }

    // Conecta con una PC recordada (sin código). null = bien; si no, el motivo para mostrar.
    public static string Reconnect(KnownPc k, int ms)
    {
        Peer p = Locate(k, ms);
        if (p == null)
            return k.Pc + L.T(" no aparece compartiendo «") + k.Folder + L.T("». Abrí CopyLightRay en esa PC y tocá «Empezar a compartir» con esa carpeta (o activá «Compartir al abrir»).");
        Discovery.DefineWithKey(k.Remote, p.Ip, p.Port, p.KeyBlob);
        string o, e;
        int rc = Util.Run("lsf --max-depth 1 " + k.Remote + ":" + Util.Timeouts, out o, out e, null);
        if (rc != 0)
        {
            Discovery.Forget(k.Remote);
            string l = (e ?? "").ToLowerInvariant();
            if (l.Contains("unable to authenticate") || l.Contains("no supported methods"))
                return k.Pc + L.T(" ya no tiene vinculada a esta PC para esa carpeta (la quitó, o la vinculaste en esta sesión y todavía no volvió a compartir). Conectá con el código.");
            return L.T("No se pudo conectar con ") + k.Pc + ": " + ConsoleMenu.LastErrorLine(e);
        }
        string net = Tailscale.IsTailscaleIp(p.Ip) ? "tailscale" : "lan";
        UpdateAddress(k.Key, k.Folder, p.Ip, p.Port, net);
        Discovery.FolderOf[k.Remote] = k.Folder;
        Discovery.KeyOf[k.Remote] = k.Key;
        return null;
    }
}
