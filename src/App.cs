// Identidad del producto y datos que todavía hay que completar, todo en un solo lugar.
using System;
using System.IO;
using System.Reflection;

static class App
{
    public const string Name = "CopyLightRay";
    public const string Version = "2.34";
    public const string Author = "Refection Engineer";
    public const string CreatedBy = "Nicolas el Grande";
    public const string ContactEmail = "refection.engineer@gmail.com";

    // "Creado por: Nicolas el Grande (Refection Engineer)" en el idioma elegido.
    public static string CreatedLine
    {
        get { return L.T("Creado por: ") + CreatedBy + " (" + Author + ")"; }
    }
    public const string Tagline = "Copiá, respaldá y sincronizá a la velocidad de tu red  ·  USB  ·  Red  ·  FTP  ·  Nube";

    // Enlace para consultas o desarrollos a medida. Vacío o [COMPLETAR] = no se muestra.
    public const string ContactUrl = "[COMPLETAR]";

    public static string VersionLine
    {
        get { return Name + " " + Version + "  ·  rclone v" + ConsoleMenu.RcloneVersion; }
    }

    public static bool Has(string value)
    {
        return !string.IsNullOrEmpty(value) && value.Trim() != "" && !value.Contains("[COMPLETAR]");
    }

    // Documentos\CopyLightRay. La primera vez se mueve ahí Documentos\RcloneMenu (versión anterior),
    // así registros, informes y la tarea para "Retomar" siguen estando.
    static string dataRoot;
    public static string DataRoot
    {
        get
        {
            if (dataRoot != null) return dataRoot;
#if NOADMIN_TEST
            // no mezclar con los datos reales; COPYLIGHTRAY_DATOS permite una ruta neutra para capturas
            dataRoot = Environment.GetEnvironmentVariable("COPYLIGHTRAY_DATOS") ?? Path.Combine(Path.GetTempPath(), Name + "-prueba");
#else
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string now = Path.Combine(docs, Name);
            dataRoot = now;
            // nombres anteriores del programa: se migra el primero que exista
            foreach (string oldName in new[] { "CopiaRayo", "RcloneMenu" })
            {
                string old = Path.Combine(docs, oldName);
                if (Directory.Exists(now) || !Directory.Exists(old)) continue;
                try { Directory.Move(old, now); }
                catch { dataRoot = old; } // si está en uso, se sigue usando la vieja
                break;
            }
#endif
            Directory.CreateDirectory(dataRoot);
            return dataRoot;
        }
    }

    public static string DataDir(string sub)
    {
        string d = Path.Combine(DataRoot, sub);
        Directory.CreateDirectory(d);
        return d;
    }

    // Textos embebidos en el .exe (licencias).
    public static string Resource(string name)
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        {
            if (s == null) return L.T("(no se encontró ") + name + ")";
            using (StreamReader r = new StreamReader(s, System.Text.Encoding.UTF8)) return r.ReadToEnd();
        }
    }
}

// Datos de cobro para donaciones en USDT. Todavía no están: una línea vacía o con [COMPLETAR] no se muestra.
// No inventar direcciones: un error acá manda la plata a otra persona.
static class Donate
{
    public const string BinancePayId = "[COMPLETAR]";
    // TRC20: código de control base58 verificado (prefijo 0x41 de Tron + checksum correcto).
    public const string UsdtTrc20 = "TDd7rYKZcvAmnV8zPzWMAhm1TF1NuLzfJi";
    // BEP20: formato correcto (0x + 40 hex). En minúsculas no trae checksum: comparar con Binance.
    public const string UsdtBep20 = "0x25cba0967e2fff5264137c368ed2aca0f4cd1997";

    public static bool Any
    {
        get { return App.Has(BinancePayId) || App.Has(UsdtTrc20) || App.Has(UsdtBep20); }
    }
}
