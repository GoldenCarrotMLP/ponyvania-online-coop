using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace PonyvaniaOnlineCoop
{
    public enum GameState
    {
        NotFound,        // no Ponyvania.exe + data.win
        Original,        // the original v3.12 game, online co-op not installed
        Installed,       // online co-op installed
        Changed,         // installed once, but data.win was replaced since (game update or another mod)
        UnknownVersion,  // not the v3.12 game this mod supports
    }

    public sealed class GameInfo
    {
        public string Dir;
        public GameState State;
        public string Build;      // installed build id (from the marker file), if known
        public string PatchId;    // fingerprint of the patch files that were installed, if known
        public string Version;    // mod version that was installed, if known ("1.0.0")
    }

    /// <summary>A problem the player can understand and act on.</summary>
    public sealed class PatchException : Exception
    {
        public PatchException(string message) : base(message) { }
    }

    /// <summary>
    /// Builds the online co-op version of the player's own copy of the game and installs/uninstalls it.
    /// Steps: verify the original data.win (v3.12) -> download UndertaleModTool CLI (pinned checksum) ->
    /// decompile -> run the embedded src/build.csx -> back up data.win.original, install data.win + netplay.dll.
    /// </summary>
    public static class Patcher
    {
        public const string OrigSha = "4B6DC5B2C7C97342FB6C1D2E3F2C83D1B73A670FA39D5ED9CD126E528C894B77";   // Ponyvania v3.12 data.win
        public const long OrigSize = 162733244;
        public const int ExpectedCodeEntries = 10486;   // decompiled entries of that data.win with UndertaleModTool 0.9.2.0
        public const string UtmtUrl = "https://github.com/UnderminersTeam/UndertaleModTool/releases/download/0.9.2.0/UTMT_CLI_v0.9.2.0-Windows.zip";
        public const string UtmtSha = "E7573E45D107BE34F81F955C6E4AFC3C7C8F2628E5A6F307A871E3825B3DFB40";
        public const string MarkerFile = "netplay.build";
        /// <summary>Files older versions of this mod put in the game folder; removed on install/uninstall.</summary>
        static readonly string[] OldGameFolderFiles = { "Online Co-op - HOST.bat", "Online Co-op - JOIN.bat", "netplay_host.log", "netplay_join.log" };

        public static string AppDataDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PonyvaniaOnlineCoop");

        /// <summary>The game's own save folder (GameMaker sandbox).</summary>
        public static string GameSaveDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ponyvania");

        public static bool IsElevated()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }

        // ------------------------------------------------------------------ game folder
        public static bool IsGameDir(string dir) =>
            !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "Ponyvania.exe")) && File.Exists(Path.Combine(dir, "data.win"));

        /// <summary>Folders where the game usually is: next to/above this exe, then the default install folder on every drive.</summary>
        public static IEnumerable<string> CandidateDirs()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            yield return exeDir;
            string parent = Path.GetDirectoryName(exeDir);
            if (parent != null) yield return parent;
            string[] rel = {
                @"Program Files (x86)\Ponyvania Order of Equestria", @"Program Files\Ponyvania Order of Equestria",
                @"Ponyvania Order of Equestria", @"Games\Ponyvania Order of Equestria",
            };
            foreach (var d in DriveInfo.GetDrives())
            {
                bool ready;
                try { ready = d.IsReady && d.DriveType == DriveType.Fixed; } catch { ready = false; }
                if (!ready) continue;
                foreach (var r in rel) yield return Path.Combine(d.RootDirectory.FullName, r);
            }
        }

        /// <summary>
        /// Best game folder: the preferred one if valid; otherwise, of all installs found, one that already has online
        /// co-op, then one whose data.win has the v3.12 size, then any (a PC can have several copies/versions).
        /// </summary>
        public static string FindGameDir(string preferred)
        {
            if (IsGameDir(preferred)) return preferred;
            string best = null;
            int bestRank = int.MaxValue;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in CandidateDirs())
            {
                try
                {
                    string full = Path.GetFullPath(d);
                    if (!seen.Add(full) || !IsGameDir(full)) continue;
                    int rank = File.Exists(Path.Combine(full, "data.win.original")) ? 0
                             : new FileInfo(Path.Combine(full, "data.win")).Length == OrigSize ? 1 : 2;
                    if (rank < bestRank) { best = full; bestRank = rank; }
                }
                catch { }
            }
            return best;
        }

        sealed class Marker { public string Build, Patch, Installed, Version; }

        /// <summary>The mod version this launcher installs (the ModVersion in the embedded build.csx).</summary>
        public static string OwnVersion()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("patch/src/build.csx"))
            {
                if (s == null) return null;
                using (var r = new StreamReader(s))
                {
                    var m = Regex.Match(r.ReadToEnd(), "const string ModVersion = \"([0-9.]+)\"");
                    return m.Success ? m.Groups[1].Value : null;
                }
            }
        }

        // ------------------------------------------------------------------ safe file operations
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool MoveFileEx(string from, string to, int flags);

        /// <summary>Atomically replaces 'to' with 'from' (same folder). On failure both files are left as they were.</summary>
        static void SwapIn(string from, string to)
        {
            MakeWritable(to);
            if (!MoveFileEx(from, to, 1 /* REPLACE_EXISTING */ | 8 /* WRITE_THROUGH */))
                throw new IOException("Could not replace " + Path.GetFileName(to) + ": " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
        }

        /// <summary>Clears read-only/hidden, which would make overwriting or deleting a game file fail.</summary>
        static void MakeWritable(string path)
        {
            if (!File.Exists(path)) return;
            var a = File.GetAttributes(path);
            var block = FileAttributes.ReadOnly | FileAttributes.Hidden;
            if ((a & block) != 0) File.SetAttributes(path, a & ~block);
        }

        static void WriteAtomically(string path, string text)
        {
            string tmp = path + ".tmp";
            MakeWritable(tmp);
            File.WriteAllText(tmp, text);
            SwapIn(tmp, path);
        }

        /// <summary>Only one launcher window may install/uninstall at a time (they share the cache folders).</summary>
        sealed class InstallLock : IDisposable
        {
            readonly Mutex mutex;
            public InstallLock()
            {
                mutex = new Mutex(false, @"Local\PonyvaniaOnlineCoop.install");
                bool got;
                try { got = mutex.WaitOne(0); } catch (AbandonedMutexException) { got = true; }
                if (!got)
                {
                    mutex.Dispose();
                    throw new PatchException("Another Ponyvania Online Co-op window is installing or uninstalling right now. Wait for it to finish.");
                }
            }
            public void Dispose() { try { mutex.ReleaseMutex(); } catch { } mutex.Dispose(); }
        }

        static Marker ReadMarker(string dir)
        {
            var m = new Marker();
            string path = Path.Combine(dir, MarkerFile);
            if (!File.Exists(path)) return m;
            foreach (var line in File.ReadAllLines(path))
            {
                string l = line.Trim();
                if (l.StartsWith("build=")) m.Build = l.Substring(6);
                else if (l.StartsWith("version=")) m.Version = l.Substring(8);
                else if (l.StartsWith("patch=")) m.Patch = l.Substring(6);
                else if (l.StartsWith("installed=")) m.Installed = l.Substring(10).ToUpperInvariant();
                else if (l.Length > 0 && !l.Contains("=") && m.Build == null) m.Build = l;   // first versions wrote only the id
            }
            return m;
        }

        public static GameInfo Inspect(string dir)
        {
            var info = new GameInfo { Dir = dir, State = GameState.NotFound };
            if (!IsGameDir(dir)) return info;
            string dataWin = Path.Combine(dir, "data.win");
            string backup = Path.Combine(dir, "data.win.original");
            bool isOriginal = new FileInfo(dataWin).Length == OrigSize && Sha256(dataWin) == OrigSha;
            if (!File.Exists(backup))
            {
                info.State = isOriginal ? GameState.Original : GameState.UnknownVersion;
                return info;
            }
            var m = ReadMarker(dir);
            info.Build = m.Build;
            info.PatchId = m.Patch;
            info.Version = m.Version ?? (m.Build != null && m.Build.Contains("-") ? m.Build.Substring(0, m.Build.IndexOf('-')) : null);
            if (isOriginal) info.State = GameState.Original;                 // restored by hand or reinstalled
            else if (m.Installed != null && Sha256(dataWin) != m.Installed) info.State = GameState.Changed;
            else info.State = GameState.Installed;
            return info;
        }

        public static bool CanWrite(string dir)
        {
            string probe = Path.Combine(dir, "netplay_write_test_" + Guid.NewGuid().ToString("N") + ".tmp");
            try { File.WriteAllText(probe, "x"); File.Delete(probe); return true; }
            catch { return false; }
        }

        public static bool GameIsRunning(string dir)
        {
            string exe = Path.Combine(dir, "Ponyvania.exe");
            foreach (var p in Process.GetProcessesByName("Ponyvania"))
            {
                try { if (string.Equals(p.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase)) return true; }
                catch { return true; }   // cannot tell (another user or elevated): be safe
                finally { p.Dispose(); }
            }
            return false;
        }

        public static string Sha256(string path)
        {
            using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            using (var h = SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "");
        }

        static void SetAside(string path, Action<string> log)
        {
            string aside = path + ".bad-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Move(path, aside);
            log("Moved a damaged " + Path.GetFileName(path) + " aside to " + Path.GetFileName(aside) + ".");
        }

        // ------------------------------------------------------------------ install / uninstall
        /// <summary>Builds the patched data.win. Returns the build id. output == null means install into the game folder.</summary>
        public static string Install(string dir, Action<string> log, Action<int> progress, CancellationToken ct,
                                     string output = null, bool lab = false)
        {
            using (new InstallLock()) return InstallCore(dir, log, progress, ct, output, lab);
        }

        static string InstallCore(string dir, Action<string> log, Action<int> progress, CancellationToken ct, string output, bool lab)
        {
            if (!IsGameDir(dir)) throw new PatchException("No Ponyvania.exe and data.win in " + dir);
            bool install = output == null;
            if (install && GameIsRunning(dir)) throw new PatchException("Close Ponyvania first (every game window), then try again.");
            string dataWin = Path.Combine(dir, "data.win");
            string backup = Path.Combine(dir, "data.win.original");

            log("Checking the game version...");
            progress(-1);
            string source;
            string current = Sha256(dataWin);
            if (current == OrigSha)
            {
                // data.win is the original (fresh install, or the game was reinstalled after patching).
                if (File.Exists(backup) && Sha256(backup) != OrigSha)
                {
                    if (install) SetAside(backup, log);
                    else log("Note: data.win.original is damaged; data.win is used instead.");
                }
                source = dataWin;
                log("data.win is the original v3.12 file.");
            }
            else if (File.Exists(backup))
            {
                if (Sha256(backup) != OrigSha)
                    throw new PatchException("Neither data.win nor data.win.original is the original Ponyvania v3.12 file, so the game cannot be patched.\n" +
                                             "Reinstall the game, then install online co-op.");
                var marker = ReadMarker(dir);
                if (marker.Installed != null && current != marker.Installed)
                    throw new PatchException("data.win changed after online co-op was installed (a game update or another mod?).\n" +
                                             "This version of online co-op supports Ponyvania v3.12 only, so nothing was changed.");
                source = backup;
                log("Using the original game kept in data.win.original.");
            }
            else
            {
                throw new PatchException("data.win is not the original Ponyvania v3.12 file, so it cannot be patched.\n" +
                                         "Both players need the same game version. If the game was modified, reinstall it first.");
            }
            ct.ThrowIfCancellationRequested();

            string cli = EnsureUtmt(log, progress, ct);
            string patchRoot = Path.Combine(AppDataDir, "patch");
            ExtractPatchFiles(patchRoot);
            string work = Path.Combine(AppDataDir, "work");
            Directory.CreateDirectory(work);

            // Decompile once into a temp folder; it only becomes the cache when it is complete.
            string decomp = Path.Combine(work, "decomp-" + OrigSha.Substring(0, 12).ToLowerInvariant());
            string codeDir = Path.Combine(decomp, "CodeEntries");
            string stamp = Path.Combine(decomp, "complete.txt");
            if (!File.Exists(stamp))
            {
                log("Decompiling the game code (about 10 seconds)...");
                progress(-1);
                string tmp = decomp + ".tmp";
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                if (Directory.Exists(decomp)) Directory.Delete(decomp, true);
                string dumpLog = Path.Combine(work, "decompile.log");
                int code = RunUtmt(cli, "dump " + Q(source) + " -o " + Q(tmp) + " -c UMT_DUMP_ALL", null, dumpLog, ct, out _);
                string tmpCode = Path.Combine(tmp, "CodeEntries");
                int count = Directory.Exists(tmpCode) ? Directory.GetFiles(tmpCode, "*.gml").Length : 0;
                if (code != 0 || count != ExpectedCodeEntries)
                    throw new PatchException("Decompiling the game failed (exit code " + code + ", " + count + " of " + ExpectedCodeEntries + " code entries). Details: " + dumpLog);
                File.WriteAllText(Path.Combine(tmp, "complete.txt"), count.ToString());
                Directory.Move(tmp, decomp);
            }
            ct.ThrowIfCancellationRequested();

            log("Building the online version (about 15 seconds)...");
            progress(-1);
            string built = Path.Combine(work, "data.win.netplay");
            if (File.Exists(built)) File.Delete(built);
            var env = new Dictionary<string, string> {
                { "NETPLAY_ROOT", patchRoot }, { "NETPLAY_DECOMP", codeDir }, { "NETPLAY_WORK", work },
            };
            string buildLog = Path.Combine(work, "build.log");
            int exit = RunUtmt(cli, "load " + Q(source) + " -s " + Q(Path.Combine(patchRoot, "src", "build.csx")) + " -o " + Q(built) + " -f",
                               env, buildLog, ct, out string outText);
            var m = Regex.Match(outText, @"(?m)^build (\S+): patched files=(\d+)");
            if (exit != 0 || !m.Success || !File.Exists(built) || outText.Contains("Exception"))
                throw new PatchException("Building the online version failed. Details: " + buildLog);
            string build = m.Groups[1].Value;
            log("Built " + build + " (" + m.Groups[2].Value + " code entries patched).");

            if (lab)
            {
                string labOut = Path.Combine(work, "data.win.lab");
                if (File.Exists(labOut)) File.Delete(labOut);
                string labLog = Path.Combine(work, "lab.log");
                int labExit = RunUtmt(cli, "load " + Q(built) + " -s " + Q(Path.Combine(patchRoot, "src", "lab.csx")) + " -o " + Q(labOut) + " -f",
                                      null, labLog, ct, out string labText);
                if (labExit != 0 || !File.Exists(labOut) || labText.Contains("Exception"))
                    throw new PatchException("Lab step failed. Details: " + labLog);
                File.Delete(built);
                File.Move(labOut, built);
                log("Lab build: saves go to %LOCALAPPDATA%\\PonyvaniaNetLab.");
            }

            if (!install)
            {
                if (File.Exists(output)) File.Delete(output);
                File.Move(built, output);
                log("Wrote " + output);
                return build;
            }

            log("Installing...");
            // Order matters: every step can fail (antivirus, a locked file, a full disk) and leave a state that the
            // next run can still repair from data.win.original.
            if (!File.Exists(backup))
            {
                // Copy to a temp name, check it, then rename: an interrupted copy never leaves a bad data.win.original.
                string tmpBackup = backup + ".tmp";
                MakeWritable(tmpBackup);
                if (File.Exists(tmpBackup)) File.Delete(tmpBackup);
                File.Copy(dataWin, tmpBackup);
                MakeWritable(tmpBackup);
                if (Sha256(tmpBackup) != OrigSha) { File.Delete(tmpBackup); throw new PatchException("Backing up the original game failed (the copy did not match). Nothing was changed."); }
                File.Move(tmpBackup, backup);
                log("Backed up the original game to data.win.original.");
            }
            // 1. No marker while the files change: a half-finished install shows up as "Repair", never as a changed game.
            string markerPath = Path.Combine(dir, MarkerFile);
            MakeWritable(markerPath);
            if (File.Exists(markerPath)) File.Delete(markerPath);
            // 2. The DLL first, so a locked or quarantined netplay.dll fails before data.win is touched.
            string dllPath = Path.Combine(dir, "netplay.dll");
            MakeWritable(dllPath);
            try { File.Copy(Path.Combine(patchRoot, "bin", "netplay.dll"), dllPath, true); }
            catch (IOException ex) { throw new PatchException("Could not update netplay.dll (is the game still running?): " + ex.Message); }
            // 3. Stage the new data.win next to the old one and check it.
            string installedSha = Sha256(built);
            string staged = dataWin + ".new";
            MakeWritable(staged);
            if (File.Exists(staged)) File.Delete(staged);
            File.Copy(built, staged);
            if (Sha256(staged) != installedSha) { File.Delete(staged); throw new PatchException("Copying the new data.win failed (the copy did not match). Nothing was changed; please try again."); }
            // 4. Swap it in atomically: either the old data.win or the new one, never a missing or partial file.
            if (GameIsRunning(dir)) { File.Delete(staged); throw new PatchException("Close Ponyvania first (every game window), then try again."); }
            try { SwapIn(staged, dataWin); }
            catch (IOException ex) { try { File.Delete(staged); } catch { } throw new PatchException(ex.Message); }
            // 5. The marker last.
            WriteAtomically(markerPath, "build=" + build + "\r\nversion=" + build.Split('-')[0] + "\r\npatch=" + EmbeddedPatchId() + "\r\ninstalled=" + installedSha + "\r\n");
            // 6. Tidy up (best effort).
            try { File.Delete(built); } catch { }
            foreach (var f in OldGameFolderFiles) { try { DeleteIfExists(Path.Combine(dir, f), log); } catch { } }
            progress(100);
            log("Online co-op is installed.");
            return build;
        }

        /// <summary>
        /// Restores the original game. cleanSaveFolder=false is used by the administrator relaunch: an elevated copy may run
        /// as another Windows account, so the player's own window tidies the player's save folder afterwards.
        /// </summary>
        public static void Uninstall(string dir, Action<string> log, bool cleanSaveFolder = true)
        {
            using (new InstallLock()) UninstallCore(dir, log, cleanSaveFolder);
        }

        static void UninstallCore(string dir, Action<string> log, bool cleanSaveFolder)
        {
            if (!IsGameDir(dir)) throw new PatchException("No Ponyvania.exe and data.win in " + dir);
            if (GameIsRunning(dir)) throw new PatchException("Close Ponyvania first (every game window), then try again.");
            string dataWin = Path.Combine(dir, "data.win");
            string backup = Path.Combine(dir, "data.win.original");
            var marker = ReadMarker(dir);
            log("Removing online co-op...");

            if (!File.Exists(backup))
            {
                if (RemoveModFiles(dir, log) == 0) throw new PatchException("Online co-op is not installed in this folder.");
                if (cleanSaveFolder) CleanSaveFolder(log);
                log("Removed leftover online co-op files.");
                return;
            }
            string current = Sha256(dataWin);
            bool backupOk = Sha256(backup) == OrigSha;
            if (current == OrigSha)
            {
                // Already the original game: just tidy up.
                RemoveModFiles(dir, log);
                MakeWritable(backup);
                if (backupOk) File.Delete(backup); else SetAside(backup, log);
                if (cleanSaveFolder) CleanSaveFolder(log);
                log("The game was already the original. Removed the online co-op files.");
                return;
            }
            if (!backupOk)
                throw new PatchException("data.win.original is not the original v3.12 file, so the original game cannot be restored automatically.\n" +
                                         "Reinstall the game to fix it. Your saves are not affected.");
            if (marker.Installed != null && current != marker.Installed)
            {
                // The game was updated (or modded) after installing: don't roll it back to the old version.
                RemoveModFiles(dir, log);
                string keep = Path.Combine(dir, "data.win.v3.12-original");
                MakeWritable(keep);
                if (File.Exists(keep)) File.Delete(keep);
                File.Move(backup, keep);
                if (cleanSaveFolder) CleanSaveFolder(log);
                log("data.win changed after online co-op was installed (a game update?), so it was left as it is. " +
                    "The old v3.12 file was kept as data.win.v3.12-original.");
                return;
            }
            // Mod files first, then put the backup back by renaming it over data.win (atomic: no copy that can fail
            // half-way). If anything fails before that, data.win.original is still there for a re-run.
            RemoveModFiles(dir, log);
            try { SwapIn(backup, dataWin); }
            catch (IOException ex) { throw new PatchException(ex.Message + "\ndata.win.original was kept; close the game and try again."); }
            if (cleanSaveFolder) CleanSaveFolder(log);
            log("Restored the original game. Your saves were not touched.");
        }

        static int RemoveModFiles(string dir, Action<string> log)
        {
            int n = 0;
            foreach (var f in new[] { "netplay.dll", MarkerFile }.Concat(OldGameFolderFiles))
                if (DeleteIfExists(Path.Combine(dir, f), log)) n++;
            return n;
        }

        /// <summary>Removes this mod's files from the game's save folder: the joiner's mirrored copies of the host's saves and the logs.</summary>
        public static void CleanSaveFolder(Action<string> log)
        {
            try
            {
                if (!Directory.Exists(GameSaveDir)) return;
                var files = Directory.GetFiles(GameSaveDir, "netplay_client_*").Concat(Directory.GetFiles(GameSaveDir, "netplay_*.log")).ToList();
                foreach (var f in files) File.Delete(f);
                if (files.Count > 0) log("Removed " + files.Count + " online co-op file(s) from the save folder (your own saves were not touched).");
            }
            catch (Exception ex) { log("Could not tidy the save folder: " + ex.Message); }
        }

        static bool DeleteIfExists(string path, Action<string> log)
        {
            if (!File.Exists(path)) return false;
            try
            {
                MakeWritable(path);
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                throw new PatchException("Could not remove " + Path.GetFileName(path) + " (is the game still running?). Close it and try again.\n" + ex.Message);
            }
            log("Removed " + Path.GetFileName(path) + ".");
            return true;
        }

        // ------------------------------------------------------------------ UndertaleModTool
        static string EnsureUtmt(Action<string> log, Action<int> progress, CancellationToken ct)
        {
            string cliDir = Path.Combine(AppDataDir, "tools", "cli");
            string exe = Path.Combine(cliDir, "UndertaleModCli.exe");
            if (File.Exists(exe)) return exe;
            Directory.CreateDirectory(Path.Combine(AppDataDir, "tools"));
            string zip = Path.Combine(AppDataDir, "tools", "utmt-cli.zip");
            log("Downloading UndertaleModTool 0.9.2.0 (about 60 MB, one time only)...");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(UtmtUrl);
                req.Timeout = 30000;            // connecting, TLS, redirects, headers
                req.ReadWriteTimeout = 30000;   // longest silence allowed while downloading
                using (ct.Register(req.Abort))
                using (var resp = req.GetResponse())
                using (var src = resp.GetResponseStream())
                using (var dst = File.Create(zip))
                {
                    long total = resp.ContentLength, got = 0;
                    var buf = new byte[81920];
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        dst.Write(buf, 0, n);
                        got += n;
                        if (total > 0) progress((int)(got * 100 / total));
                    }
                }
            }
            catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(); }
            catch (WebException ex) when (ex.Status == WebExceptionStatus.Timeout)
            {
                throw new PatchException("The download stopped (no data for 30 seconds). Check your internet connection and try again.");
            }
            catch (Exception ex) { throw new PatchException("Downloading UndertaleModTool failed: " + ex.Message + "\nCheck your internet connection and try again."); }
            progress(-1);
            if (Sha256(zip) != UtmtSha)
            {
                File.Delete(zip);
                throw new PatchException("The UndertaleModTool download did not match its expected checksum, so it was not used.");
            }
            string tmp = cliDir + ".tmp";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            ZipFile.ExtractToDirectory(zip, tmp);
            if (Directory.Exists(cliDir)) Directory.Delete(cliDir, true);
            Directory.Move(tmp, cliDir);
            File.Delete(zip);
            if (!File.Exists(exe)) throw new PatchException("UndertaleModCli.exe is missing after unpacking the download.");
            return exe;
        }

        /// <summary>
        /// Runs the UndertaleModTool CLI hidden, with a timeout. Saves stdout+stderr to logFile; returns the exit code.
        /// It runs culture-invariant: with some Windows number formats it would otherwise write numbers differently.
        /// </summary>
        static int RunUtmt(string cli, string args, IDictionary<string, string> env, string logFile, CancellationToken ct, out string output)
        {
            var psi = new ProcessStartInfo(cli, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                WorkingDirectory = Path.GetDirectoryName(logFile),
            };
            psi.EnvironmentVariables["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"] = "1";
            if (env != null) foreach (var kv in env) psi.EnvironmentVariables[kv.Key] = kv.Value;
            var sb = new StringBuilder();
            object gate = new object();
            int exitCode;
            bool timedOut = false;
            using (var p = new Process { StartInfo = psi })
            {
                p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (gate) sb.AppendLine(e.Data); };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (gate) sb.AppendLine(e.Data); };
                p.Start();
                p.StandardInput.Close();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                var deadline = DateTime.UtcNow.AddMinutes(15);
                while (!p.WaitForExit(250))
                {
                    if (ct.IsCancellationRequested || DateTime.UtcNow > deadline)
                    {
                        try { p.Kill(); } catch { }
                        p.WaitForExit(5000);
                        timedOut = !ct.IsCancellationRequested;
                        break;
                    }
                }
                p.WaitForExit();
                exitCode = p.HasExited ? p.ExitCode : -1;
            }
            lock (gate) output = sb.ToString();
            File.WriteAllText(logFile, "> UndertaleModCli " + args + Environment.NewLine + output + Environment.NewLine + "exit code " + exitCode + Environment.NewLine);
            if (ct.IsCancellationRequested) throw new OperationCanceledException();
            if (timedOut) throw new PatchException("UndertaleModTool did not finish in time. Details: " + logFile);
            return exitCode;
        }

        static string patchIdCache;

        /// <summary>
        /// Fingerprint of the patch embedded in this exe (text normalized to LF). Written to netplay.build at install,
        /// so the launcher can tell when the installed mod is older than the one it carries.
        /// </summary>
        public static string EmbeddedPatchId()
        {
            if (patchIdCache != null) return patchIdCache;
            var asm = Assembly.GetExecutingAssembly();
            using (var sha = SHA256.Create())
            using (var all = new MemoryStream())
            {
                foreach (var name in asm.GetManifestResourceNames().Where(r => r.StartsWith("patch/", StringComparison.Ordinal)).OrderBy(r => r, StringComparer.Ordinal))
                {
                    byte[] nameBytes = Encoding.UTF8.GetBytes(name + "\n");
                    all.Write(nameBytes, 0, nameBytes.Length);
                    using (var s = asm.GetManifestResourceStream(name))
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        byte[] data = ms.ToArray();
                        if (!name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                            data = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(data).Replace("\r\n", "\n"));
                        all.Write(data, 0, data.Length);
                    }
                }
                patchIdCache = BitConverter.ToString(sha.ComputeHash(all.ToArray()), 0, 8).Replace("-", "").ToLowerInvariant();
            }
            return patchIdCache;
        }

        /// <summary>Checks that the embedded patch is complete (used by CI): extracts it to a temp folder and lists it.</summary>
        public static void SelfTest(Action<string> log)
        {
            string dir = Path.Combine(Path.GetTempPath(), "PonyvaniaOnlineCoop-selftest-" + Guid.NewGuid().ToString("N"));
            try
            {
                ExtractPatchFiles(dir);
                string[] need = {
                    @"src\build.csx", @"src\lab.csx", @"src\gml\net.gml", @"src\gml\obj_netplay_Create_0.gml",
                    @"src\gml\obj_netplay_Step_1.gml", @"src\gml\obj_netplay_Draw_64.gml", @"bin\netplay.dll",
                };
                foreach (var rel in need)
                {
                    string p = Path.Combine(dir, rel);
                    if (!File.Exists(p)) throw new PatchException("Embedded file missing: " + rel);
                    log(rel + "  " + new FileInfo(p).Length + " bytes  sha256 " + Sha256(p).Substring(0, 16).ToLowerInvariant());
                }
                log("patch id " + EmbeddedPatchId());
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                string exeVersion = v.Major + "." + v.Minor + "." + v.Build;
                string modVersion = OwnVersion();
                log("launcher version " + exeVersion + ", mod version " + modVersion);
                if (modVersion != exeVersion) throw new PatchException("The launcher version (" + exeVersion + ") and ModVersion in src/build.csx (" + modVersion + ") differ.");
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }

        /// <summary>Writes the embedded patch (src/build.csx, src/lab.csx, src/gml/*, bin/netplay.dll) to dir.</summary>
        static void ExtractPatchFiles(string dir)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            var asm = Assembly.GetExecutingAssembly();
            foreach (var name in asm.GetManifestResourceNames().Where(r => r.StartsWith("patch/", StringComparison.Ordinal)))
            {
                string rel = name.Substring("patch/".Length).Replace('/', Path.DirectorySeparatorChar);
                string dest = Path.Combine(dir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                using (var s = asm.GetManifestResourceStream(name))
                using (var f = File.Create(dest))
                    s.CopyTo(f);
            }
            if (!File.Exists(Path.Combine(dir, "src", "build.csx")) || !File.Exists(Path.Combine(dir, "bin", "netplay.dll")))
                throw new PatchException("This program is incomplete (embedded patch files missing). Download it again.");
        }

        /// <summary>Quotes one argument for the Windows command line (CommandLineToArgvW rules).</summary>
        public static string Q(string s)
        {
            if (s.Length > 0 && s.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return s;
            var sb = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char c in s)
            {
                if (c == '\\') { backslashes++; continue; }
                if (c == '"') { sb.Append('\\', backslashes * 2 + 1).Append('"'); backslashes = 0; continue; }
                sb.Append('\\', backslashes).Append(c);
                backslashes = 0;
            }
            sb.Append('\\', backslashes * 2).Append('"');
            return sb.ToString();
        }

        // ------------------------------------------------------------------ playing
        public static Process LaunchGame(string dir, string args)
        {
            return Process.Start(new ProcessStartInfo(Path.Combine(dir, "Ponyvania.exe"), args ?? "")
            {
                WorkingDirectory = dir,
                UseShellExecute = false,
            });
        }

        static readonly Regex HostRx = new Regex(@"^[A-Za-z0-9.\-]{1,253}$");

        /// <summary>Parses "1.2.3.4", "1.2.3.4:7777" or "host.name:7777" (IPv4 or host names only).</summary>
        public static bool TryParseAddress(string input, int defaultPort, out string host, out int port, out string error)
        {
            host = null; port = defaultPort; error = null;
            string s = (input ?? "").Trim();
            if (s.Length == 0) { error = "Type your friend's IP address first."; return false; }
            if (s.Contains("://")) { error = "Type just the address, for example 192.168.1.20 or 203.0.113.5:7777."; return false; }
            int colons = s.Count(c => c == ':');
            if (colons > 1) { error = "IPv6 addresses are not supported. Ask your friend for their IPv4 address (four numbers with dots, like 203.0.113.5)."; return false; }
            if (colons == 1)
            {
                string p = s.Substring(s.IndexOf(':') + 1).Trim();
                s = s.Substring(0, s.IndexOf(':')).Trim();
                if (!int.TryParse(p, out port) || port < 1 || port > 65535) { error = "The port must be a number from 1 to 65535."; return false; }
            }
            if (!HostRx.IsMatch(s)) { error = "That does not look like an IP address."; return false; }
            host = s;
            return true;
        }
    }
}
