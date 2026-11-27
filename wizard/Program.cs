using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Forms;

namespace PonyvaniaOnlineCoop
{
    /// <summary>
    /// Command line (all optional):
    ///   --game &lt;dir&gt;        preselect the game folder
    ///   --install &lt;dir&gt;     install online co-op into that game folder (shows the window and starts right away)
    ///   --uninstall &lt;dir&gt;   restore the original game
    ///   --build &lt;dir&gt; --output &lt;file&gt; [--lab]   build only, write the patched data.win to a file (developers)
    ///   --selftest          check that the embedded patch files are complete (implies --quiet)
    ///   --no-save-cleanup   with --uninstall: leave the save folder alone (used by the administrator relaunch)
    ///   --quiet             no window: run the action and exit (0 = ok, 1 = failed, 2 = bad arguments)
    ///   --log &lt;file&gt;        with --quiet: write the log here (default %LOCALAPPDATA%\PonyvaniaOnlineCoop\last-run.log)
    /// </summary>
    public sealed class Options
    {
        public string GameDir;
        public string Action;     // "install", "uninstall", "build" or null
        public string Output;
        public bool Lab, Quiet, NoSaveCleanup;
        public string LogFile;
        public string Error;

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string Next() { if (i + 1 < args.Length) return args[++i]; o.Error = "Missing value after " + a; return null; }
                switch (a.ToLowerInvariant())
                {
                    case "--game": o.GameDir = Next(); break;
                    case "--install": o.Action = "install"; o.GameDir = Next(); break;
                    case "--uninstall": o.Action = "uninstall"; o.GameDir = Next(); break;
                    case "--build": o.Action = "build"; o.GameDir = Next(); break;
                    case "--output": o.Output = Next(); break;
                    case "--selftest": o.Action = "selftest"; o.Quiet = true; break;
                    case "--lab": o.Lab = true; break;
                    case "--quiet": o.Quiet = true; break;
                    case "--no-save-cleanup": o.NoSaveCleanup = true; break;
                    case "--log": o.LogFile = Next(); break;
                    default: o.Error = "Unknown option: " + a; break;
                }
            }
            if (o.Action == "build" && string.IsNullOrEmpty(o.Output)) o.Error = "--build needs --output <file>";
            return o;
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            var opts = Options.Parse(args);
            if (opts.Quiet) return RunQuiet(opts);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (opts.Error != null) MessageBox.Show(opts.Error, "Ponyvania Online Co-op", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Application.Run(new MainForm(opts));
            return 0;
        }

        /// <summary>Headless mode for scripts and tests.</summary>
        static int RunQuiet(Options o)
        {
            string logFile = o.LogFile ?? Path.Combine(Patcher.AppDataDir, "last-run.log");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(logFile)));
            using (var w = new StreamWriter(logFile, false) { AutoFlush = true })
            {
                void Log(string s) => w.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + s);
                if (o.Error != null || o.Action == null) { Log("ERROR: " + (o.Error ?? "nothing to do (use --install, --uninstall or --build)")); return 2; }
                try
                {
                    if (o.Action == "selftest") { Patcher.SelfTest(Log); Log("OK"); return 0; }
                    string dir = Path.GetFullPath(o.GameDir);
                    if (o.Action == "uninstall") Patcher.Uninstall(dir, Log, !o.NoSaveCleanup);
                    else
                    {
                        string build = Patcher.Install(dir, Log, p => { }, CancellationToken.None,
                                                       o.Action == "build" ? Path.GetFullPath(o.Output) : null, o.Lab);
                        Log("BUILD " + build);
                    }
                    Log("OK");
                    return 0;
                }
                catch (PatchException ex) { Log("ERROR: " + ex.Message); return 1; }
                catch (Exception ex) { Log("ERROR: " + ex); return 1; }
            }
        }
    }

    /// <summary>Remembers the game folder, port and last host address (in %APPDATA%\PonyvaniaOnlineCoop\settings.txt).</summary>
    static class Settings
    {
        // PONYVANIA_COOP_SETTINGS lets tests use their own settings file instead of the player's.
        static string FilePath => Environment.GetEnvironmentVariable("PONYVANIA_COOP_SETTINGS") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PonyvaniaOnlineCoop", "settings.txt");

        public static Dictionary<string, string> Load()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(FilePath))
                    foreach (var line in File.ReadAllLines(FilePath))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0) d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                    }
            }
            catch { }
            return d;
        }

        public static void Save(Dictionary<string, string> d)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, d.Select(kv => kv.Key + "=" + kv.Value));
            }
            catch { }
        }
    }

    static class NetInfo
    {
        /// <summary>This PC's IPv4 addresses, real network adapters (with a gateway) first; no loopback/link-local.</summary>
        public static List<string> LanAddresses()
        {
            var found = new List<(string Ip, bool Gateway)>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var props = ni.GetIPProperties();
                    bool gw = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        if (ip.StartsWith("169.254.") || ip.StartsWith("127.")) continue;
                        found.Add((ip, gw));
                    }
                }
            }
            catch { }
            return found.OrderByDescending(f => f.Gateway).Select(f => f.Ip).Distinct().ToList();
        }
    }
}
