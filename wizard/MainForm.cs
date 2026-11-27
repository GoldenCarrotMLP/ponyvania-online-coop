using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PonyvaniaOnlineCoop
{
    /// <summary>
    /// First run walks through 1 Game folder -> 2 Install -> 3 Play. Later runs open straight on Play.
    /// The gear button on Play opens Settings: game folder, reinstall/update, uninstall, play offline, help and the log.
    /// If the game is not patched any more, or this launcher carries a newer mod, it goes back to Install.
    /// </summary>
    public sealed class MainForm : Form
    {
        enum Page { Locate, Install, Play, Settings }

        static readonly Color HeaderBack = Color.FromArgb(58, 30, 96);
        static readonly Color Accent = Color.FromArgb(104, 58, 160);
        static readonly Color AccentHover = Color.FromArgb(126, 78, 186);
        static readonly Color Ok = Color.FromArgb(0, 120, 60), Warn = Color.FromArgb(190, 100, 0), Bad = Color.FromArgb(180, 30, 30);
        static readonly Color Muted = Color.FromArgb(96, 96, 108);
        const int ContentWidth = 430;

        readonly Options opts;
        readonly Dictionary<string, string> settings;
        readonly Dictionary<Page, TableLayoutPanel> pages = new Dictionary<Page, TableLayoutPanel>();
        readonly ToolTip tips = new ToolTip();
        readonly StringBuilder logText = new StringBuilder();
        GameInfo game = new GameInfo { State = GameState.NotFound };
        string gameDir;
        bool busy;
        Page current = Page.Locate;
        ProgressBar activeBar;
        Label activeStep;

        Panel header, body;
        Label lblTitle, lblSub;
        Button btnGear;
        // 1 Game folder
        TextBox txtLocate; Label lblLocateStatus; Button btnLocateBrowse, btnNext;
        // 2 Install
        Label lblInstallHead, lblInstallText, lblInstallStep; ProgressBar barInstall; Button btnInstall; LinkLabel lnkOtherFolder, lnkRestore, lnkKeep;
        bool keepInstalled;   // the player chose to keep a newer installed version (this session only)
        // 3 Play
        NumericUpDown numPort; TextBox txtIp; Button btnHost, btnJoin; Label lblMyIp; LinkLabel lnkCopy, lnkHelp;
        // Settings
        TextBox txtSetDir, txtLog; Label lblSetStatus, lblSetStep; ProgressBar barSet;
        Button btnSetBrowse, btnReinstall, btnUninstall, btnOffline, btnDone; LinkLabel lnkSetHelp, lnkLogs, lnkLicenses;

        public MainForm(Options o)
        {
            opts = o;
            settings = Settings.Load();
            var v = typeof(MainForm).Assembly.GetName().Version;
            Text = "Ponyvania Online Co-op " + v.Major + "." + v.Minor + "." + v.Build;
            Font = new Font("Segoe UI", 9.5F);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Color.White;
            BuildUi();
            Load += async (s, e) => await InitAsync();
            FormClosing += (s, e) =>
            {
                if (busy)
                {
                    MessageBox.Show(this, "Please wait until the current step finishes.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    e.Cancel = true;
                }
            };
        }

        // ================================================================== layout
        void BuildUi()
        {
            body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 14, 20, 14), BackColor = Color.White };
            header = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = HeaderBack };
            lblTitle = new Label { Text = "Ponyvania Online Co-op", ForeColor = Color.White, Font = new Font("Segoe UI", 14F, FontStyle.Bold), AutoSize = true, Location = new Point(16, 8), BackColor = Color.Transparent };
            lblSub = new Label { ForeColor = Color.FromArgb(220, 205, 240), AutoSize = true, Location = new Point(19, 38), BackColor = Color.Transparent };
            btnGear = new Button
            {
                Text = "⚙", Font = new Font("Segoe UI Symbol", 15F), ForeColor = Color.White, BackColor = HeaderBack,
                FlatStyle = FlatStyle.Flat, Size = new Size(44, 44), Anchor = AnchorStyles.Top | AnchorStyles.Right, Cursor = Cursors.Hand,
                AccessibleName = "Settings", TabStop = true,
            };
            btnGear.FlatAppearance.BorderSize = 0;
            btnGear.FlatAppearance.MouseOverBackColor = Accent;
            btnGear.Click += (s, e) => ShowSettings();
            tips.SetToolTip(btnGear, "Settings");
            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSub);
            header.Controls.Add(btnGear);
            header.Resize += (s, e) => btnGear.Location = new Point(header.ClientSize.Width - btnGear.Width - 10, 10);
            Controls.Add(body);
            Controls.Add(header);

            BuildLocatePage();
            BuildInstallPage();
            BuildPlayPage();
            BuildSettingsPage();
            foreach (var p in pages.Values) { p.Visible = false; body.Controls.Add(p); }
        }

        TableLayoutPanel NewPage(Page which)
        {
            var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(20, 14), Width = ContentWidth };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ContentWidth));
            pages[which] = t;
            return t;
        }

        Label Heading(string text) => new Label { Text = text, Font = new Font("Segoe UI", 12.5F, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, 4) };

        Label Note(string text, Color? color = null) => new Label
        {
            Text = text, AutoSize = true, MaximumSize = new Size(ContentWidth, 0), ForeColor = color ?? Muted, Margin = new Padding(0, 0, 0, 10),
        };

        Button Primary(string text, int width)
        {
            var b = new Button
            {
                Text = text, Width = width, Height = 38, FlatStyle = FlatStyle.Flat, BackColor = Accent, ForeColor = Color.White,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(0, 4, 0, 4),
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = AccentHover;
            b.EnabledChanged += (s, e) => b.BackColor = b.Enabled ? Accent : Color.FromArgb(190, 180, 205);
            return b;
        }

        static Button Secondary(string text) => new Button { Text = text, AutoSize = true, Height = 30, Padding = new Padding(6, 0, 6, 0), Margin = new Padding(0, 4, 8, 4), FlatStyle = FlatStyle.System };

        static FlowLayoutPanel Row(params Control[] controls)
        {
            var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), FlowDirection = FlowDirection.LeftToRight };
            f.Controls.AddRange(controls);
            return f;
        }

        TableLayoutPanel FillRow(Control fill, Control right)
        {
            var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 4) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fill.Dock = DockStyle.Fill;
            fill.Margin = new Padding(0, 6, 8, 4);
            t.Controls.Add(fill, 0, 0);
            t.Controls.Add(right, 1, 0);
            return t;
        }

        void BuildLocatePage()
        {
            var p = NewPage(Page.Locate);
            p.Controls.Add(Heading("Where is Ponyvania installed?"));
            p.Controls.Add(Note("Choose the folder that contains Ponyvania.exe. You only have to do this once."));
            txtLocate = new TextBox { ReadOnly = true, BackColor = Color.White, AccessibleName = "Game folder" };
            btnLocateBrowse = Secondary("Browse...");
            btnLocateBrowse.Click += (s, e) => BrowseForLocate();
            p.Controls.Add(FillRow(txtLocate, btnLocateBrowse));
            lblLocateStatus = Note("");
            p.Controls.Add(lblLocateStatus);
            btnNext = Primary("Next", 140);
            btnNext.Anchor = AnchorStyles.Right;
            btnNext.Click += async (s, e) => await LocateNextAsync();
            p.Controls.Add(btnNext);
        }

        void BuildInstallPage()
        {
            var p = NewPage(Page.Install);
            lblInstallHead = Heading("Install online co-op");
            p.Controls.Add(lblInstallHead);
            lblInstallText = Note("");
            p.Controls.Add(lblInstallText);
            btnInstall = Primary("Install", 180);
            btnInstall.Click += async (s, e) => await InstallAsync();
            p.Controls.Add(btnInstall);
            barInstall = new ProgressBar { Width = ContentWidth, Height = 14, Visible = false, Margin = new Padding(0, 8, 0, 2) };
            p.Controls.Add(barInstall);
            lblInstallStep = Note("");
            p.Controls.Add(lblInstallStep);
            lnkKeep = new LinkLabel { Text = "Keep the installed version and play", AutoSize = true, Margin = new Padding(0, 4, 0, 0), Visible = false };
            lnkKeep.LinkClicked += (s, e) => { keepInstalled = true; ShowPlay(); };
            p.Controls.Add(lnkKeep);
            lnkRestore = new LinkLabel { Text = "Uninstall instead (restore the original game)", AutoSize = true, Margin = new Padding(0, 4, 0, 0), Visible = false };
            lnkRestore.LinkClicked += async (s, e) => { ShowSettings(); await UninstallAsync(); };
            p.Controls.Add(lnkRestore);
            lnkOtherFolder = new LinkLabel { Text = "Use a different game folder", AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
            lnkOtherFolder.LinkClicked += (s, e) => ShowLocate(gameDir, null);
            p.Controls.Add(lnkOtherFolder);
        }

        void BuildPlayPage()
        {
            var p = NewPage(Page.Play);
            p.Controls.Add(Heading("Play together"));
            numPort = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = 7777, Width = 90, Margin = new Padding(6, 4, 0, 6), AccessibleName = "Port" };
            numPort.ValueChanged += (s, e) => UpdateMyIp();
            p.Controls.Add(Row(new Label { Text = "Port", AutoSize = true, Margin = new Padding(0, 7, 0, 0) }, numPort));
            tips.SetToolTip(numPort, "The host and the friend who joins use the same port (7777 unless you change it).");

            btnHost = Primary("Host game", ContentWidth);
            btnHost.Click += (s, e) => Host();
            tips.SetToolTip(btnHost, "Start the game and wait for your friend. You are Player 1.");
            p.Controls.Add(btnHost);
            lblMyIp = new Label { AutoSize = true, ForeColor = Muted, Margin = new Padding(0, 2, 4, 0) };
            lnkCopy = new LinkLabel { Text = "Copy", AutoSize = true, Margin = new Padding(0, 2, 0, 0) };
            lnkCopy.LinkClicked += (s, e) => CopyMyIp();
            p.Controls.Add(Row(lblMyIp, lnkCopy));

            p.Controls.Add(new Label { AutoSize = false, Height = 2, Width = ContentWidth, BorderStyle = BorderStyle.Fixed3D, Margin = new Padding(0, 14, 0, 12) });
            p.Controls.Add(new Label { Text = "Join a friend", Font = new Font("Segoe UI", 10F, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, 2) });
            txtIp = new TextBox { AccessibleName = "Friend's IP address" };
            txtIp.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Join(); } };
            txtIp.HandleCreated += (s, e) => SendMessage(txtIp.Handle, 0x1501, (IntPtr)1, "Friend's IP address, e.g. 192.168.1.20");   // EM_SETCUEBANNER
            btnJoin = Primary("Join game", 130);
            btnJoin.Margin = new Padding(0);
            btnJoin.Click += (s, e) => Join();
            tips.SetToolTip(btnJoin, "Join the host's game. You are Player 2.");
            p.Controls.Add(FillRow(txtIp, btnJoin));

            lnkHelp = new LinkLabel { Text = "Playing over the internet?", AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
            lnkHelp.LinkClicked += (s, e) => ShowInternetHelp();
            p.Controls.Add(lnkHelp);

            txtIp.Text = Get("lastAddress", "");
            if (int.TryParse(Get("port", "7777"), out int port) && port >= 1 && port <= 65535) numPort.Value = port;
        }

        void BuildSettingsPage()
        {
            var p = NewPage(Page.Settings);
            p.Controls.Add(Heading("Settings"));
            p.Controls.Add(new Label { Text = "Game folder", Font = new Font(Font, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 4, 0, 0) });
            txtSetDir = new TextBox { ReadOnly = true, BackColor = Color.White, AccessibleName = "Game folder" };
            btnSetBrowse = Secondary("Change...");
            btnSetBrowse.Click += async (s, e) => await ChangeFolderAsync();
            p.Controls.Add(FillRow(txtSetDir, btnSetBrowse));
            lblSetStatus = Note("");
            lblSetStatus.Font = new Font(Font, FontStyle.Bold);
            p.Controls.Add(lblSetStatus);
            btnReinstall = Secondary("Reinstall / update");
            btnReinstall.Click += async (s, e) => await InstallAsync();
            btnUninstall = Secondary("Uninstall");
            btnUninstall.Click += async (s, e) => await UninstallAsync();
            btnOffline = Secondary("Play offline");
            btnOffline.Click += (s, e) => PlayOffline();
            tips.SetToolTip(btnOffline, "Start the game normally (single player or couch co-op).");
            p.Controls.Add(Row(btnReinstall, btnUninstall, btnOffline));
            barSet = new ProgressBar { Width = ContentWidth, Height = 14, Visible = false, Margin = new Padding(0, 6, 0, 2) };
            p.Controls.Add(barSet);
            lblSetStep = Note("");
            p.Controls.Add(lblSetStep);
            lnkSetHelp = new LinkLabel { Text = "Playing over the internet?", AutoSize = true, Margin = new Padding(0, 0, 16, 8) };
            lnkSetHelp.LinkClicked += (s, e) => ShowInternetHelp();
            lnkLogs = new LinkLabel { Text = "Open the netplay logs folder", AutoSize = true, Margin = new Padding(0, 0, 16, 8) };
            lnkLogs.LinkClicked += (s, e) => OpenLogsFolder();
            tips.SetToolTip(lnkLogs, "netplay_host.log / netplay_join.log: attach them to a bug report if the game shows DESYNC.");
            lnkLicenses = new LinkLabel { Text = "Licenses", AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
            lnkLicenses.LinkClicked += (s, e) => ShowLicenses();
            p.Controls.Add(Row(lnkSetHelp, lnkLogs, lnkLicenses));
            p.Controls.Add(new Label { Text = "Log", Font = new Font(Font, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, 2) });
            txtLog = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Width = ContentWidth, Height = 120,
                Font = new Font("Consolas", 8.5F), BackColor = Color.FromArgb(248, 248, 250), Margin = new Padding(0, 0, 0, 10),
                AccessibleName = "Log",
            };
            p.Controls.Add(txtLog);
            btnDone = Primary("Done", 140);
            btnDone.Anchor = AnchorStyles.Right;
            btnDone.Click += async (s, e) => { await InspectAsync(); Route(); };
            p.Controls.Add(btnDone);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        string Get(string key, string def) => settings.TryGetValue(key, out var v) ? v : def;

        void Put(string key, string value) { settings[key] = value; Settings.Save(settings); }

        // ================================================================== navigation
        void ShowPage(Page which, string sub)
        {
            current = which;
            foreach (var kv in pages) kv.Value.Visible = kv.Key == which;
            lblSub.Text = sub;
            btnGear.Visible = which == Page.Play || which == Page.Install;
            var page = pages[which];
            page.PerformLayout();
            int w = LogicalToDeviceUnits(ContentWidth + 40);
            int h = header.Height + page.PreferredSize.Height + body.Padding.Vertical + LogicalToDeviceUnits(10);
            ClientSize = new Size(w, h);
        }

        void ShowLocate(string suggestion, string problem)
        {
            txtLocate.Text = suggestion ?? "";
            if (problem != null) SetLabel(lblLocateStatus, problem, Bad);
            else if (Patcher.IsGameDir(suggestion)) SetLabel(lblLocateStatus, "Found Ponyvania here. Click Next, or Browse to pick another folder.", Ok);
            else SetLabel(lblLocateStatus, "Click Browse and pick the folder with Ponyvania.exe.", Muted);
            btnNext.Enabled = Patcher.IsGameDir(txtLocate.Text);
            ShowPage(Page.Locate, "Step 1 of 3  ·  Find your game");
        }

        /// <summary>mode: install, update (installed is older), repair (no record of the install), reinstall (same version,
        /// different build), newer (the installed version is newer than this launcher).</summary>
        void ShowInstall(string mode)
        {
            string own = Patcher.OwnVersion() ?? "?";
            string have = game.Version ?? "?";
            switch (mode)
            {
                case "update":
                    lblInstallHead.Text = "Update online co-op";
                    lblInstallText.Text = "This launcher has a newer version of online co-op (" + own + ") than the one installed in your game (" + have + "). " +
                                          "Update so you can play with friends who use this version.";
                    btnInstall.Text = "Update";
                    break;
                case "repair":
                    lblInstallHead.Text = "Repair online co-op";
                    lblInstallText.Text = "Online co-op in this game was installed by an older version of this launcher, or the last install did not finish. " +
                                          "Click Repair to install it again.";
                    btnInstall.Text = "Repair";
                    break;
                case "reinstall":
                    lblInstallHead.Text = "Reinstall online co-op";
                    lblInstallText.Text = "The online co-op installed in your game is a different build of version " + have + " than this launcher's. " +
                                          "Reinstall so you can play with friends who use this launcher.";
                    btnInstall.Text = "Reinstall";
                    break;
                case "newer":
                    lblInstallHead.Text = "A newer version is installed";
                    lblInstallText.Text = "Your game has a newer version of online co-op (" + have + ") than this launcher (" + own + "). " +
                                          "Use the newer launcher. Install " + own + " only if your friend still uses it.";
                    btnInstall.Text = "Install " + own;
                    break;
                default:
                    lblInstallHead.Text = "Install online co-op";
                    lblInstallText.Text = "This builds the online version of Ponyvania on this PC from your own game files (it takes about a minute the first time). " +
                                          "Your original game is kept as a backup, and you can uninstall at any time from Settings.";
                    btnInstall.Text = "Install";
                    break;
            }
            lnkKeep.Visible = mode == "newer";
            lnkRestore.Visible = mode != "install";
            lblInstallStep.Text = "";
            barInstall.Visible = false;
            ShowPage(Page.Install, mode == "install" ? "Step 2 of 3  \u00B7  Install online co-op" : "Online co-op needs attention");
        }

        void ShowPlay()
        {
            UpdateMyIp();
            ShowPage(Page.Play, game.Build != null ? "Ready to play  ·  build " + game.Build : "Ready to play");
        }

        void ShowSettings()
        {
            RefreshSettings();
            txtLog.Text = logText.ToString();
            txtLog.SelectionStart = txtLog.TextLength;
            txtLog.ScrollToCaret();
            ShowPage(Page.Settings, "Settings");
        }

        void RefreshSettings()
        {
            txtSetDir.Text = gameDir ?? "";
            switch (game.State)
            {
                case GameState.Installed:
                    bool currentPatch = game.PatchId == Patcher.EmbeddedPatchId();
                    SetLabel(lblSetStatus, currentPatch ? "Online co-op is installed" + (game.Build != null ? " (build " + game.Build + ")." : ".")
                                                        : "Online co-op " + (game.Version ?? "(unknown version)") + " is installed; this launcher has " +
                                                          (Patcher.OwnVersion() ?? "?") + ". Reinstall / update installs this launcher's version.", currentPatch ? Ok : Warn);
                    break;
                case GameState.Original: SetLabel(lblSetStatus, "Online co-op is not installed in this game.", Warn); break;
                case GameState.Changed:
                    SetLabel(lblSetStatus, "The game files changed after online co-op was installed (a game update?). This version supports Ponyvania v3.12 only. " +
                                           "Uninstall removes the mod and leaves the game as it is.", Warn);
                    break;
                case GameState.UnknownVersion: SetLabel(lblSetStatus, "This game is not the original v3.12 version.", Bad); break;
                default: SetLabel(lblSetStatus, "Game folder not found.", Bad); break;
            }
            btnReinstall.Enabled = !busy && (game.State == GameState.Installed || game.State == GameState.Original);
            btnReinstall.Text = game.State == GameState.Installed ? "Reinstall / update" : "Install";
            btnUninstall.Enabled = !busy && (game.State == GameState.Installed || game.State == GameState.Changed);
            btnOffline.Enabled = !busy && game.State != GameState.NotFound;
            btnSetBrowse.Enabled = btnDone.Enabled = !busy;
        }

        /// <summary>Picks the page that fits the game's state.</summary>
        void Route()
        {
            switch (game.State)
            {
                case GameState.NotFound:
                    ShowLocate(Patcher.FindGameDir(null), gameDir != null ? "The game is not in the saved folder any more. Please pick it again." : null);
                    break;
                case GameState.UnknownVersion:
                    ShowLocate(gameDir, "This data.win is not the original Ponyvania v3.12 file. Reinstall the game, or pick another folder.");
                    break;
                case GameState.Original:
                    ShowInstall("install");
                    break;
                case GameState.Changed:
                    ShowSettings();
                    break;
                default:
                    RouteInstalled();
                    break;
            }
        }

        void RouteInstalled()
        {
            if (game.PatchId == Patcher.EmbeddedPatchId() || keepInstalled) { ShowPlay(); return; }
            if (game.PatchId == null && game.Build == null) { ShowInstall("repair"); return; }
            if (Version.TryParse(game.Version ?? "", out var have) && Version.TryParse(Patcher.OwnVersion() ?? "", out var own))
            {
                if (have > own) { ShowInstall("newer"); return; }
                if (have == own) { ShowInstall("reinstall"); return; }
            }
            ShowInstall("update");
        }

        static void SetLabel(Label l, string text, Color c) { l.Text = text; l.ForeColor = c; }

        // ================================================================== state
        async Task InitAsync()
        {
            string dir = opts.GameDir ?? Get("gameDir", null);
            if (Patcher.IsGameDir(dir))
            {
                gameDir = dir;
                if (Get("gameDir", null) != dir) Put("gameDir", dir);
                await InspectAsync();
                if (opts.Action != null) { await RunAutoActionAsync(); return; }
                Route();
                return;
            }
            Log("Looking for the game...");
            ShowLocate(null, null);
            lblLocateStatus.Text = "Looking for the game...";
            string found = await Task.Run(() => Patcher.FindGameDir(null));
            if (current == Page.Locate && string.IsNullOrEmpty(txtLocate.Text)) ShowLocate(found, null);
        }

        async Task InspectAsync()
        {
            if (!Patcher.IsGameDir(gameDir)) { game = new GameInfo { Dir = gameDir, State = GameState.NotFound }; return; }
            string dir = gameDir;
            try { game = await Task.Run(() => Patcher.Inspect(dir)); }
            catch (Exception ex) { game = new GameInfo { Dir = dir, State = GameState.UnknownVersion }; Log("Could not read the game files: " + ex.Message); }
        }

        void SetBusy(bool on)
        {
            busy = on;
            btnNext.Enabled = !on && Patcher.IsGameDir(txtLocate.Text);
            btnLocateBrowse.Enabled = btnInstall.Enabled = lnkOtherFolder.Enabled = lnkRestore.Enabled = lnkKeep.Enabled = btnGear.Enabled = !on;
            if (activeBar != null) { activeBar.Visible = on; if (on) activeBar.Style = ProgressBarStyle.Marquee; }
            if (current == Page.Settings) RefreshSettings();
            UseWaitCursor = on;
        }

        void Log(string line)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(Log), line); return; }
            string l = DateTime.Now.ToString("HH:mm:ss") + "  " + line + Environment.NewLine;
            logText.Append(l);
            if (current == Page.Settings) txtLog.AppendText(l);
        }

        void Step(string line)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(Step), line); return; }
            if (activeStep != null) activeStep.Text = line;
            Log(line);
        }

        void Progress(int pct)
        {
            if (InvokeRequired) { BeginInvoke(new Action<int>(Progress), pct); return; }
            if (activeBar == null) return;
            if (pct < 0) { activeBar.Style = ProgressBarStyle.Marquee; return; }
            activeBar.Style = ProgressBarStyle.Continuous;
            activeBar.Value = Math.Max(0, Math.Min(100, pct));
        }

        void Fail(string message)
        {
            Log("ERROR: " + message);
            if (activeStep != null) { activeStep.Text = message; activeStep.ForeColor = Bad; }
            MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        // ================================================================== step 1: game folder
        void BrowseForLocate()
        {
            string picked = PickFolder(txtLocate.Text);
            if (picked == null) return;
            if (!Patcher.IsGameDir(picked)) { ShowLocate(picked, "There is no Ponyvania.exe and data.win in that folder."); return; }
            ShowLocate(picked, null);
        }

        string PickFolder(string start)
        {
            using (var dlg = new FolderBrowserDialog { Description = "Select the Ponyvania folder (the one that contains Ponyvania.exe)", ShowNewFolderButton = false })
            {
                if (Patcher.IsGameDir(start)) dlg.SelectedPath = start;
                return dlg.ShowDialog(this) == DialogResult.OK ? dlg.SelectedPath : null;
            }
        }

        async Task LocateNextAsync()
        {
            if (!Patcher.IsGameDir(txtLocate.Text)) return;
            gameDir = txtLocate.Text;
            Put("gameDir", gameDir);
            btnNext.Enabled = false;
            SetLabel(lblLocateStatus, "Checking the game files...", Muted);
            await InspectAsync();
            btnNext.Enabled = true;
            Route();
        }

        async Task ChangeFolderAsync()
        {
            string picked = PickFolder(gameDir);
            if (picked == null) return;
            if (!Patcher.IsGameDir(picked)) { MessageBox.Show(this, "There is no Ponyvania.exe and data.win in that folder.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            gameDir = picked;
            Put("gameDir", gameDir);
            await InspectAsync();
            RefreshSettings();
        }

        // ================================================================== step 2: install
        void UseProgress(bool settingsPage)
        {
            activeBar = settingsPage ? barSet : barInstall;
            activeStep = settingsPage ? lblSetStep : lblInstallStep;
            activeStep.ForeColor = Muted;
        }

        async Task InstallAsync()
        {
            UseProgress(current == Page.Settings);
            if (Patcher.GameIsRunning(gameDir)) { Fail("Close Ponyvania first (every game window), then try again."); return; }
            if (!Patcher.CanWrite(gameDir)) { await RelaunchElevatedAsync("install"); return; }
            if (await RunInstallAsync() && current == Page.Install) Route();
        }

        async Task UninstallAsync()
        {
            UseProgress(true);
            if (MessageBox.Show(this, "Remove online co-op and restore the original game?\nYour saves are not touched.", Text,
                                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if (Patcher.GameIsRunning(gameDir)) { Fail("Close Ponyvania first (every game window), then try again."); return; }
            if (!Patcher.CanWrite(gameDir)) { await RelaunchElevatedAsync("uninstall"); return; }
            await RunUninstallAsync();
        }

        async Task<bool> RunInstallAsync()
        {
            string dir = gameDir;
            SetBusy(true);
            bool ok = false;
            try
            {
                string build = await Task.Run(() => Patcher.Install(dir, Step, Progress, CancellationToken.None));
                Step("Installed build " + build + ".");
                ok = true;
            }
            catch (PatchException ex) { SetBusy(false); Fail(ex.Message); }
            catch (Exception ex) { SetBusy(false); Log(ex.ToString()); Fail("Something went wrong: " + ex.Message); }
            SetBusy(false);
            await InspectAsync();
            if (current == Page.Settings) RefreshSettings();
            return ok;
        }

        async Task<bool> RunUninstallAsync()
        {
            string dir = gameDir;
            SetBusy(true);
            bool ok = false;
            try
            {
                await Task.Run(() => Patcher.Uninstall(dir, Step));
                ok = true;
            }
            catch (PatchException ex) { SetBusy(false); Fail(ex.Message); }
            catch (Exception ex) { SetBusy(false); Log(ex.ToString()); Fail("Something went wrong: " + ex.Message); }
            SetBusy(false);
            await InspectAsync();
            if (current == Page.Settings) RefreshSettings();
            return ok;
        }

        /// <summary>
        /// The game folder needs administrator rights (e.g. Program Files): run this exe elevated, without a window, for that
        /// one step, then show its result here. The player's own save folder is tidied by this (non-elevated) window, because
        /// the elevated copy may run as another Windows account.
        /// </summary>
        async Task RelaunchElevatedAsync(string action)
        {
            if (Patcher.IsElevated() || opts.Action != null)
            {
                Fail("Windows does not allow changes to the game folder, even as administrator:\n" + gameDir +
                     "\n\nCheck that the folder is not read-only or blocked by Controlled Folder Access, or move the game to another folder.");
                return;
            }
            Log("The game folder needs administrator rights to change. Asking Windows for permission...");
            Directory.CreateDirectory(Patcher.AppDataDir);
            string elevatedLog = Path.Combine(Patcher.AppDataDir, "elevated-" + Guid.NewGuid().ToString("N") + ".log");
            string args = "--quiet --log " + Patcher.Q(elevatedLog) + " --" + action + " " + Patcher.Q(gameDir) +
                          (action == "uninstall" ? " --no-save-cleanup" : "");
            Process p;
            try { p = Process.Start(new ProcessStartInfo(Application.ExecutablePath, args) { UseShellExecute = true, Verb = "runas" }); }
            catch (Win32Exception) { Fail("Administrator permission was not given, so nothing was changed."); return; }
            SetBusy(true);
            Step(action == "uninstall" ? "Uninstalling with administrator rights..." : "Installing with administrator rights (this can take a minute)...");
            int code = -1;
            if (p != null) code = await Task.Run(() => { using (p) { p.WaitForExit(); return p.ExitCode; } });
            string[] lines = new string[0];
            try { if (File.Exists(elevatedLog)) { lines = File.ReadAllLines(elevatedLog); File.Delete(elevatedLog); } } catch { }
            foreach (var l in lines) Log("(admin) " + l);
            SetBusy(false);
            await InspectAsync();
            if (code == 0)
            {
                if (action == "uninstall") { await Task.Run(() => Patcher.CleanSaveFolder(Log)); Step("Removed online co-op. The original game is restored."); }
                else Step("Installed build " + (game.Build ?? "") + ".");
                if (current == Page.Settings) RefreshSettings(); else Route();
            }
            else
            {
                string err = null;
                foreach (var l in lines) { int i = l.IndexOf("ERROR: "); if (i >= 0) err = l.Substring(i + 7); }
                if (current == Page.Settings) RefreshSettings(); else Route();
                Fail(err ?? "The administrator step did not finish. Nothing was changed.");
            }
        }

        /// <summary>Started with --install/--uninstall/--build (e.g. by the elevated relaunch): run it, report, close on success.</summary>
        async Task RunAutoActionAsync()
        {
            bool ok;
            if (opts.Action == "uninstall") { ShowSettings(); UseProgress(true); ok = await RunUninstallAsync(); }
            else if (opts.Action == "build")
            {
                ShowInstall("install");
                UseProgress(false);
                SetBusy(true);
                try
                {
                    string dir = gameDir;
                    string b = await Task.Run(() => Patcher.Install(dir, Step, Progress, CancellationToken.None, Path.GetFullPath(opts.Output), opts.Lab));
                    Step("Built " + b);
                    ok = true;
                }
                catch (Exception ex) { SetBusy(false); Fail(ex.Message); ok = false; }
                SetBusy(false);
            }
            else { ShowInstall("install"); UseProgress(false); ok = await RunInstallAsync(); }
            if (ok)
            {
                MessageBox.Show(this, activeStep.Text, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
        }

        // ================================================================== step 3: play
        void UpdateMyIp()
        {
            var ips = NetInfo.LanAddresses();
            int port = (int)numPort.Value;
            if (ips.Count == 0) { lblMyIp.Text = "No network connection found."; lnkCopy.Visible = false; return; }
            lnkCopy.Visible = true;
            lblMyIp.Text = "Friends on your network join with  " + ips[0] + (port != 7777 ? "  (port " + port + ")" : "");
            tips.SetToolTip(lblMyIp, ips.Count > 1 ? "All addresses of this PC: " + string.Join(", ", ips) : "This PC's address on your network");
        }

        void CopyMyIp()
        {
            var ips = NetInfo.LanAddresses();
            if (ips.Count == 0) return;
            try { Clipboard.SetText(ips[0]); Log("Copied " + ips[0] + " to the clipboard."); lnkCopy.Text = "Copied"; } catch { }
        }

        void ShowInternetHelp()
        {
            var ips = NetInfo.LanAddresses();
            string me = ips.Count > 0 ? ips[0] : "this PC";
            int port = (int)numPort.Value;
            MessageBox.Show(this,
                "On the same network, your friend just types the address shown under Host game.\n\n" +
                "Over the internet:\n" +
                "1. In your router's settings, forward TCP port " + port + " to this PC (" + me + ").\n" +
                "2. Find your public IPv4 address: search \"what is my ip\" on this PC and use the one made of four numbers " +
                "with dots (like 203.0.113.5). Addresses with colons are IPv6 and do not work.\n" +
                "3. Click Host game. If Windows Firewall asks about Ponyvania, click Allow. If you closed that prompt, open " +
                "Windows Security > Firewall & network protection > Allow an app through firewall, and tick Ponyvania for your network type.\n" +
                "4. Your friend types your public IP, uses the same port, and clicks Join game.\n\n" +
                "If it still cannot connect: some internet providers (mobile internet, or routers whose WAN address starts with 100.64 to 100.127) " +
                "do not allow incoming connections. A virtual LAN tool can help then (for example ZeroTier or Tailscale): " +
                "use the address it gives this PC.\n\n" +
                "Both players need the same version of this program.",
                "Playing over the internet", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void OpenLogsFolder()
        {
            string dir = Patcher.GameSaveDir;
            try
            {
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", Patcher.Q(dir)) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex) { Fail("Could not open " + dir + ": " + ex.Message); }
        }

        void ShowLicenses()
        {
            var asm = typeof(MainForm).Assembly;
            var text = new StringBuilder();
            foreach (var name in new[] { "docs/LICENSE.txt", "docs/THIRD-PARTY-NOTICES.txt" })
            {
                using (var st = asm.GetManifestResourceStream(name))
                {
                    if (st == null) continue;
                    using (var r = new StreamReader(st)) text.Append(r.ReadToEnd().Replace("\r\n", "\n").Replace("\n", "\r\n")).Append("\r\n\r\n");
                }
            }
            using (var f = new Form { Text = "Licenses", Size = new Size(LogicalToDeviceUnits(640), LogicalToDeviceUnits(520)), StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, ShowIcon = false })
            {
                f.Controls.Add(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, Font = new Font("Consolas", 8.5F), Text = text.ToString() });
                f.ShowDialog(this);
            }
        }

        void Host()
        {
            int port = (int)numPort.Value;
            Put("port", port.ToString());
            if (!Launch("-nphost " + port)) return;
            Log("Started the game as host on port " + port + ".");
        }

        void Join()
        {
            if (!Patcher.TryParseAddress(txtIp.Text, (int)numPort.Value, out string host, out int port, out string error))
            {
                MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                txtIp.Focus();
                return;
            }
            Put("lastAddress", txtIp.Text.Trim());
            Put("port", ((int)numPort.Value).ToString());
            if (Launch("-npjoin " + host + ":" + port)) Log("Started the game and joining " + host + ":" + port + " ...");
        }

        void PlayOffline()
        {
            if (Launch("")) Log("Started the game (offline).");
        }

        bool Launch(string args)
        {
            try { Patcher.LaunchGame(gameDir, args)?.Dispose(); return true; }
            catch (Exception ex)
            {
                Fail("Could not start the game: " + ex.Message);
                return false;
            }
        }
    }
}
