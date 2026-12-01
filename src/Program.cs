// Punto de entrada: abre la ventana; con --consola abre el menú de consola de siempre.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Program
{
    [DllImport("kernel32.dll")]
    static extern bool AllocConsole();

    [STAThread]
    static int Main(string[] args)
    {
        L.Init(args); // inglés por defecto; castellano si el usuario lo eligió
#if NOADMIN_TEST
        // --prueba-reglas salida-netsh.txt: qué reglas de Discovery se borrarían al arrancar (sin tocar el firewall)
        int pr = Array.IndexOf(args, "--prueba-reglas");
        if (pr >= 0 && pr + 1 < args.Length)
        {
            System.Collections.Generic.List<string> stale = Discovery.StaleRules(File.ReadAllText(args[pr + 1]), delegate (int pid)
            {
                try { return Process.GetProcessById(pid).ProcessName.StartsWith(App.Name, StringComparison.OrdinalIgnoreCase); }
                catch { return false; }
            });
            File.WriteAllText(args[pr + 1] + ".resultado.txt", string.Join("\r\n", stale.ToArray()));
            return 0;
        }
#endif
        if (Array.IndexOf(args, "--licencias") >= 0)
        {
            // CopyLightRay.exe --licencias: muestra el aviso de licencias en una consola
            AllocConsole();
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            ConsoleMenu.ShowLicenses();
            return 0;
        }
        if (Array.IndexOf(args, "--consola") >= 0)
        {
            // Es un .exe de ventana: la consola hay que crearla a mano.
            AllocConsole();
            return ConsoleMenu.Run(args);
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

#if !NOADMIN_TEST
        if (!ConsoleMenu.IsAdmin())
        {
            // El manifiesto ya pide UAC; esto cubre el caso en que se lance sin él.
            MessageBox.Show(L.T("Este programa necesita ejecutarse como ADMINISTRADOR.\n\nWindows te va a pedir permiso."),
                App.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location);
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(L.T("Permiso denegado. Hacé clic derecho > 'Ejecutar como administrador'."),
                    App.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return 1;
        }
#endif

        try { ConsoleMenu.rclone = ConsoleMenu.LocateRclone(); }
        catch (Exception ex)
        {
            MessageBox.Show(L.T("No se pudo preparar rclone: ") + ex.Message, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        // Si hay un rclone.conf junto al programa, se usa ese (modo portátil).
        string portable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rclone.conf");
        if (File.Exists(portable)) Environment.SetEnvironmentVariable("RCLONE_CONFIG", portable);

        // Aviso legal: una sola vez. Las pruebas automáticas (--png) no lo muestran, salvo --aviso-legal.
        bool automated = Array.IndexOf(args, "--png") >= 0 && Array.IndexOf(args, "--aviso-legal") < 0;
        if (!Legal.Accepted && !automated)
            using (LegalForm f = new LegalForm())
                if (f.ShowDialog() != DialogResult.OK) return 0;

        // Discovery: borrar las reglas del firewall que haya dejado una copia que se colgó o se cerró a la fuerza,
        // y al salir (aunque sea por un error) cerrar las propias, además de al cerrar la ventana de Discovery.
        if (ConsoleMenu.IsAdmin())
        {
            System.Threading.Tasks.Task.Factory.StartNew(delegate { try { Discovery.CleanupStaleRules(); } catch { } });
            EventHandler closeRules = delegate { try { if (Discovery.FirewallOpened) Discovery.CloseFirewall(); } catch { } };
            Application.ApplicationExit += closeRules;
            AppDomain.CurrentDomain.ProcessExit += closeRules;
            AppDomain.CurrentDomain.UnhandledException += delegate { closeRules(null, EventArgs.Empty); };
        }

        Application.Run(new MainForm(args));
        return 0;
    }
}
