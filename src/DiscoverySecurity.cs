// Seguridad del modo Discovery:
//  - HostKey: clave RSA propia del servidor SFTP de esta PC (fija, guardada en Documentos\CopyLightRay\discovery).
//  - Proof: el aviso UDP lleva la clave pública y una "prueba" calculada con el código. El cliente, con el código
//    que escribió el usuario, comprueba la prueba ANTES de conectarse: una PC que no conoce el código no puede
//    armar un aviso válido. Después rclone solo acepta esa clave exacta (host_keys), así que nadie en el medio
//    puede hacerse pasar por la PC real ni recibir la contraseña.
//    La prueba usa PBKDF2 con muchas vueltas para que adivinar el código a partir de un aviso capturado lleve
//    meses de cálculo (el código además cambia cada vez que se empieza a compartir).
//  - NetCategory: si la red activa es Pública (bar, aeropuerto, hotel).
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;

static class HostKey
{
    static string pem, publicBlob;

    public static string KeyFile { get { return Path.Combine(App.DataDir("discovery"), "host-rsa.pem"); } }

    // "ssh-rsa AAAA..." para host_keys del cliente
    public static string PublicEntry { get { Ensure(); return "ssh-rsa " + publicBlob; } }
    public static string PublicBlob { get { Ensure(); return publicBlob; } }

    // Huella corta para mostrar: SHA256 de la clave pública, como OpenSSH
    public static string Fingerprint(string blob)
    {
        using (SHA256 sha = SHA256.Create())
            return "SHA256:" + Convert.ToBase64String(sha.ComputeHash(Convert.FromBase64String(blob))).TrimEnd('=');
    }

    public static void Ensure()
    {
        if (publicBlob != null) return;
        string file = KeyFile;
        RSAParameters p;
        if (File.Exists(file) && TryRead(file, out p)) { }
        else
        {
            using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(3072))
            {
                rsa.PersistKeyInCsp = false;
                p = rsa.ExportParameters(true);
            }
            File.WriteAllText(file, ToPem(p), Encoding.ASCII);
            // solo el usuario actual (y administradores) pueden leer la clave privada
            try
            {
                System.Security.AccessControl.FileSecurity fs = new System.Security.AccessControl.FileSecurity();
                fs.SetAccessRuleProtection(true, false);
                fs.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User,
                    System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
                fs.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null),
                    System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
                File.SetAccessControl(file, fs);
            }
            catch { }
        }
        publicBlob = Convert.ToBase64String(SshRsaBlob(p.Exponent, p.Modulus));
    }

    // ---------- formato SSH de la clave pública: string "ssh-rsa", mpint e, mpint n
    static byte[] SshRsaBlob(byte[] e, byte[] n)
    {
        MemoryStream m = new MemoryStream();
        WriteString(m, Encoding.ASCII.GetBytes("ssh-rsa"));
        WriteString(m, MpInt(e));
        WriteString(m, MpInt(n));
        return m.ToArray();
    }

    static byte[] MpInt(byte[] v)
    {
        int i = 0;
        while (i < v.Length - 1 && v[i] == 0) i++;
        bool pad = (v[i] & 0x80) != 0;
        byte[] r = new byte[v.Length - i + (pad ? 1 : 0)];
        Array.Copy(v, i, r, pad ? 1 : 0, v.Length - i);
        return r;
    }

    static void WriteString(Stream s, byte[] b)
    {
        s.WriteByte((byte)(b.Length >> 24)); s.WriteByte((byte)(b.Length >> 16)); s.WriteByte((byte)(b.Length >> 8)); s.WriteByte((byte)b.Length);
        s.Write(b, 0, b.Length);
    }

    // ---------- PEM PKCS#1 ("RSA PRIVATE KEY"), que rclone (Go) lee con --key
    static string ToPem(RSAParameters p)
    {
        MemoryStream body = new MemoryStream();
        DerInt(body, new byte[] { 0 });
        foreach (byte[] v in new[] { p.Modulus, p.Exponent, p.D, p.P, p.Q, p.DP, p.DQ, p.InverseQ }) DerInt(body, v);
        MemoryStream seq = new MemoryStream();
        seq.WriteByte(0x30);
        DerLen(seq, (int)body.Length);
        body.WriteTo(seq);
        string b64 = Convert.ToBase64String(seq.ToArray());
        StringBuilder sb = new StringBuilder("-----BEGIN RSA PRIVATE KEY-----\n");
        for (int i = 0; i < b64.Length; i += 64) sb.Append(b64.Substring(i, Math.Min(64, b64.Length - i))).Append('\n');
        sb.Append("-----END RSA PRIVATE KEY-----\n");
        return sb.ToString();
    }

    static void DerInt(Stream s, byte[] v)
    {
        byte[] m = MpInt(v);
        s.WriteByte(0x02);
        DerLen(s, m.Length);
        s.Write(m, 0, m.Length);
    }

    static void DerLen(Stream s, int len)
    {
        if (len < 0x80) { s.WriteByte((byte)len); return; }
        if (len < 0x100) { s.WriteByte(0x81); s.WriteByte((byte)len); return; }
        s.WriteByte(0x82); s.WriteByte((byte)(len >> 8)); s.WriteByte((byte)len);
    }

    // Lee la clave guardada (solo lo necesario para la parte pública: n y e).
    static bool TryRead(string file, out RSAParameters p)
    {
        p = new RSAParameters();
        try
        {
            string t = File.ReadAllText(file);
            int a = t.IndexOf("-----BEGIN RSA PRIVATE KEY-----"), b = t.IndexOf("-----END RSA PRIVATE KEY-----");
            if (a < 0 || b < 0) return false;
            byte[] der = Convert.FromBase64String(t.Substring(a + 31, b - a - 31).Replace("\n", "").Replace("\r", "").Trim());
            int pos = 0;
            if (der[pos++] != 0x30) return false;
            ReadLen(der, ref pos);
            ReadInt(der, ref pos); // versión
            p.Modulus = ReadInt(der, ref pos);
            p.Exponent = ReadInt(der, ref pos);
            return p.Modulus.Length >= 256;
        }
        catch { return false; }
    }

    static int ReadLen(byte[] d, ref int pos)
    {
        int b = d[pos++];
        if (b < 0x80) return b;
        int n = b & 0x7f, len = 0;
        for (int i = 0; i < n; i++) len = (len << 8) | d[pos++];
        return len;
    }

    static byte[] ReadInt(byte[] d, ref int pos)
    {
        if (d[pos++] != 0x02) throw new FormatException();
        int len = ReadLen(d, ref pos);
        byte[] r = new byte[len];
        Array.Copy(d, pos, r, 0, len);
        pos += len;
        return r;
    }
}

static class Proof
{
    const int Iterations = 200000;

    // Clave derivada del código (lento a propósito). La sal es el id de la ventana que comparte.
    public static byte[] Key(string code, string id)
    {
        using (Rfc2898DeriveBytes k = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(Discovery.Normalize(code)),
                   Encoding.UTF8.GetBytes("CopyLightRay-Discovery|" + id), Iterations))
            return k.GetBytes(32);
    }

    // Todo lo que el cliente va a creer del aviso queda firmado: si alguien cambia algo, no coincide.
    public static string Message(string id, string pc, string folder, int port, bool readOnly, string keyBlob)
    {
        return "CLR1|" + id + "|" + pc + "|" + folder + "|" + port + "|" + (readOnly ? "ro" : "rw") + "|" + keyBlob;
    }

    public static string Sign(byte[] key, string message)
    {
        using (HMACSHA256 h = new HMACSHA256(key))
            return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(message)));
    }

    public static bool Check(byte[] key, string message, string proof)
    {
        byte[] want, got;
        using (HMACSHA256 h = new HMACSHA256(key)) want = h.ComputeHash(Encoding.UTF8.GetBytes(message));
        try { got = Convert.FromBase64String(proof ?? ""); } catch { return false; }
        if (got.Length != want.Length) return false;
        int diff = 0;
        for (int i = 0; i < want.Length; i++) diff |= want[i] ^ got[i];
        return diff == 0;
    }
}

static class NetCategory
{
    // true si alguna red con salida (puerta de enlace) está marcada como Pública en Windows.
    public static bool IsPublic(out string name)
    {
        name = "";
#if NOADMIN_TEST
        string fake = Environment.GetEnvironmentVariable("COPYLIGHTRAY_RED");
        if (fake == "publica") { name = "Airport Free WiFi"; return true; }
        if (fake == "privada") return false;
#endif
        HashSet<uint> withGateway = new HashSet<uint>();
        try
        {
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                IPInterfaceProperties ip = ni.GetIPProperties();
                bool gw = false;
                foreach (GatewayIPAddressInformation g in ip.GatewayAddresses)
                    if (g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any)) gw = true;
                if (!gw) continue;
                try { withGateway.Add((uint)ip.GetIPv4Properties().Index); } catch { }
            }
        }
        catch { }
        try
        {
            using (System.Management.ManagementObjectSearcher s = new System.Management.ManagementObjectSearcher(
                       @"root\StandardCimv2", "SELECT Name, InterfaceIndex, NetworkCategory FROM MSFT_NetConnectionProfile"))
                foreach (System.Management.ManagementObject o in s.Get())
                {
                    uint idx = Convert.ToUInt32(o["InterfaceIndex"]);
                    if (withGateway.Count > 0 && !withGateway.Contains(idx)) continue; // placas virtuales: no cuentan
                    if (Convert.ToInt32(o["NetworkCategory"]) == 0) { name = Convert.ToString(o["Name"]); return true; }
                }
        }
        catch { }
        return false;
    }
}
