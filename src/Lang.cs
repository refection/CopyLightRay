// Idioma de la interfaz: inglés por defecto, castellano a elección. Los textos del código están en
// castellano y se traducen con L.T(...) usando i18n\en.txt (embebido en el .exe).
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

static class L
{
    public static string Lang = "en";
    static Dictionary<string, string> en;

    static string ConfigFile { get { return Path.Combine(App.DataRoot, "idioma.txt"); } }

    // Inglés salvo que el usuario haya elegido castellano (o "--lang es" en la línea de comandos).
    public static void Init(string[] args)
    {
        int i = Array.IndexOf(args, "--lang");
        if (i >= 0 && i + 1 < args.Length) { Lang = args[i + 1] == "es" ? "es" : "en"; return; }
        try { if (File.Exists(ConfigFile) && File.ReadAllText(ConfigFile).Trim() == "es") Lang = "es"; } catch { }
    }

    public static void Save(string lang)
    {
        try { File.WriteAllText(ConfigFile, lang); } catch { }
    }

    public static bool Spanish { get { return Lang == "es"; } }

    public static string T(string es)
    {
        if (Lang == "es" || string.IsNullOrEmpty(es)) return es;
        if (en == null) Load();
        string v;
        if (en.TryGetValue(es, out v)) return v;
#if NOADMIN_TEST
        // pruebas: anotar lo que quedó sin traducir
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "copylightray-sin-traducir.txt"), Escape(es) + Environment.NewLine, Encoding.UTF8); } catch { }
#endif
        return es;
    }

    static void Load()
    {
        en = new Dictionary<string, string>(StringComparer.Ordinal);
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("i18n-en.txt"))
        {
            if (s == null) return;
            using (StreamReader r = new StreamReader(s, Encoding.UTF8))
            {
                string line;
                while ((line = r.ReadLine()) != null)
                {
                    if (line.StartsWith("#") || line.Length == 0) continue;
                    int tab = line.IndexOf('\t');
                    if (tab <= 0) continue;
                    string k = Unescape(line.Substring(0, tab)), v = Unescape(line.Substring(tab + 1));
                    // los editores suelen borrar los espacios al final de la línea: la traducción
                    // termina con los mismos espacios que el texto en castellano (se concatenan con otros)
                    int ks = k.Length - k.TrimEnd(' ').Length, vs = v.Length - v.TrimEnd(' ').Length;
                    if (vs < ks) v += new string(' ', ks - vs);
                    en[k] = v;
                }
            }
        }
    }

    // Las claves se escriben como en el código fuente: \n, \t, \\, \" y \uXXXX.
    static string Unescape(string s)
    {
        if (s.IndexOf('\\') < 0) return s;
        StringBuilder b = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c != '\\' || i + 1 >= s.Length) { b.Append(c); continue; }
            char n = s[++i];
            switch (n)
            {
                case 'n': b.Append('\n'); break;
                case 't': b.Append('\t'); break;
                case 'r': b.Append('\r'); break;
                case 'u':
                    if (i + 4 < s.Length) { b.Append((char)Convert.ToInt32(s.Substring(i + 1, 4), 16)); i += 4; }
                    break;
                default: b.Append(n); break; // \\ y \"
            }
        }
        return b.ToString();
    }

    static string Escape(string s)
    {
        return s.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\"", "\\\"");
    }
}
