# Ponyvania online lockstep netplay - MODLOG

Goal: turn the local 2P co-op into online play. Two PCs each run the full game; every frame they exchange
input (lockstep) and must stay identical. Connect by IP:port (LAN, or internet after forwarding the port).
Distribution: this repo holds only our code; the launcher (`PonyvaniaOnlineCoop.exe`, `wizard/`) builds the online
data.win on each player's PC from their own original data.win (bring-your-own-game).

## Resume here (next session)
1. Read this file, then README.md (player + developer docs). docs/determinism-audit.md is the pre-implementation audit.
2. Build: `dotnet build wizard/PonyvaniaOnlineCoop.csproj -c Release`. Lab: `tools\dev\lab-setup.ps1` (builds the exe,
   makes labgame\ with its own save folder %LOCALAPPDATA%\PonyvaniaNetLab), then `tools\dev\run2.ps1` (host + client on
   one PC), `step.ps1` / `mash2.ps1` (keys + screenshots), `wizard-ui.ps1` (click launcher buttons). Headless launcher
   tests: `PonyvaniaOnlineCoop.exe --install|--uninstall|--build ... --quiet --log <file>` on a scratch copy of the game
   (Ponyvania.exe + backup\data.win.orig as data.win); set PONYVANIA_COOP_SETTINGS for UI tests.
3. Never test on the real game folder or the real save folder; never let test tools open windows/UAC on the desktop.
4. Release: bump <Version> in the csproj and ModVersion in src/build.csx (the self-test fails if they differ), commit,
   `git tag vX.Y.Z`, push the tag: GitHub Actions builds, attests and publishes the exe. Changing src/ or
   bin/netplay.dll changes the build id, so every player must update together.

## Publication
- GitHub: https://github.com/GoldenCarrotMLP/ponyvania-online-coop (public, MIT). Commits are authored by the repo
  owner only.
- v1.0.0 released 2026-11-27 (tag v1.0.0, release built by GitHub Actions run 46063772642). Release exe
  PonyvaniaOnlineCoop.exe, 410,112 bytes, sha256 b85a563fc26bf7765f48d18d648f18e8ca6ca1fc20b833bdc94d4c34d2087434,
  build-provenance attestation on GitHub. Verified after download: self-test OK (patch id f27691a93c4b09f6), builds
  1.0.0-55f30cef594d from a clean v3.12 copy.

## Upstream game and developer
- Ponyvania: Order of Equestria by Ziggylung Studios: https://ziggylung.itch.io/ponyvania (also Twitter/X @ZiggyLung,
  patreon.com/ziggylung, fan wiki ponyvania-order-of-equestria.fandom.com). No public Discord found (2026-11-27).
- The Windows download on 2026-11-27 was Ponyvania_Installer_Win_312.zip (v3.12, 317 MB). The developer still posts
  updates (Trophy Oct 2025, Linux Jan 2026, Android ~Nov 2026): a new Windows version means a new mod version
  (the launcher refuses any data.win that is not the v3.12 original).
- The developer replies to itch.io comments. On modding they wrote that the game was not made with mods in mind,
  that they know no good alternative to UndertaleModTool, and that they are considering releasing the source code
  in a few years for modders. No formal permission for this mod yet; asking them was suggested to the owner.

## Local-only material (ignored by git, on the dev PC)
- `backup/`: original data.win (data.win.orig) and a backup of the real saves. `labgame/`: the test lab.
- `work/audits/`: full reports of both pre-publish audits (JSON + summaries). `work/lab/`: test screenshots.
- %LOCALAPPDATA%\PonyvaniaOnlineCoop: the launcher's UndertaleModTool download and decompile cache.
- Legacy, unused: `decomp/`, `lab/`, `release/` (old xdelta package), `tools/cli|gui|xdelta`.

## Status (2026-11-27)
- Mod version 1.0.0, build id `1.0.0-55f30cef594d` (deterministic: the same id from different folders, CRLF and LF
  checkouts, and repeated builds; an earlier script builder and the exe produced byte-identical data.win files).
- Verified on ONE PC over loopback (two instances): connect/handshake, intro skip, menus, 2P new game (controller
  gate bypassed - no gamepad present), P2 input from the client, random names/ponies identical, gameplay with both
  players mashing (90 s + 45 s + 45 s, pause menu, minimized client) - hash logs identical, host save loaded by both
  (client mirror, including a slot-12 save), saving in netplay -> byte-identical files, disconnect -> offline, solo
  mode loads the real save, IPv6 join address -> message instead of crash, launcher install/uninstall/update/
  changed-game/damaged-backup/read-only/locked-DLL cases, launcher Host/Join buttons start two copies that connect,
  offline quit dialog answers keys while obj_settings is frozen, a second host on a busy port fails cleanly, the
  waiting host closes from its close button.
- Two pre-publish audits, both before the first commit (so their fixes are not in this repository's history):
  1. 35 agents on the earlier .bat/.ps1 patcher: netplay.dll license notices, logs without IP addresses, an atomic
     and checked decompile cache, culture-invariant UTMT, join-address validation, game-update detection, logs in the
     save folder, all save slots mirrored, README/MODLOG corrections; the .bat/.ps1 issues became moot with the exe.
  2. 20 agents on the exe and runtime: staged + atomic data.win swap (marker removed first, DLL before data.win,
     MoveFileEx), read-only files, download stall timeouts, a route to Settings/Uninstall from the Install page,
     version-aware Update/Repair/Reinstall/newer wording, the administrator step run headless with its result shown
     (and the player's own save folder tidied), strict validation of everything the host sends (no path names),
     settings the host lacks reset on the joiner, key-code cache for frozen obj_settings (also fixes online input
     during freeze-frames), UTF-8 log paths and texts, an exclusive listen port, Esc/close while waiting, messages for
     missing switch values, docs corrections.
- NOT yet verified: two physical PCs, real internet latency, gamepads, long sessions / bosses / cutscenes / credits,
  the launcher's administrator relaunch (needs a UAC click; this PC's game folder is writable, so it never triggers).

## Facts (verified)
- Game: Ponyvania: Order of Equestria v3.12. GameMaker Studio 2.3+ **VM** build (bytecode 17, CODE chunk 11.9 MB,
  not YYC). Original data.win 162,733,244 bytes, sha256 4b6dc5b2c7c97342fb6c1d2e3f2c83d1b73a670fa39d5ed9cd126e528c894b77.
  UndertaleModTool 0.9.2.0 decompiles it to exactly 10486 code entries (one of them empty).
- Runner supports `-game <data.win>`, but the game reads saves via `buffer_load(working_directory + name)`, which
  only works when data.win sits next to the exe -> the lab is a full game-folder copy (`labgame/`).
- No `network_*` code originally; multiplayer = local co-op. 2P is gated by `joystick_exists(1)||(2)` in
  obj_creationMenu_Step_0 (3 places). `joystick_exists` is a GAME compatibility script, not a builtin.
- `randomize()` once at obj_settings_Create_0:393 -> net_randomize (shared seed in netplay).
- Input: gameplay reads `keyboard_check*(obj_settings.key<Btn>[slot])`; gamepads become virtual keys via
  `joystick_support_new` (called mid obj_settings Step). `obj_settings.<x>_press[]` (local pad state) is read by
  player code for Bubbler/Mega Buster -> forced false in netplay (the virtual key carries the press).
- `instance_deactivate_all(true)` (17 code entries in 14 objects, 30 calls) freezes obj_settings -> obj_netplay is
  re-activated after each.
- Machine-dependent values: window_has_focus (movement gate), current_hour (brooch stats), fps (auto-quality
  destroys effects; pause-menu key repeat), delta_time (unused FMV), audio_is_playing(msc_gameOver /
  msc_endingTheme) gates, os_id (keys the unlock flags), mouse (Rapid Fire / The Creator; menus).
- Saves: `%LOCALAPPDATA%\Ponyvania\` settings.ini, savePonyFile<N> (fast_file_key_crypt, fixed key, portable),
  ponySaveFile<N> (ds_map_secure_save, may be PC-locked -> sent as ds_map_write text), saveData.ini (temp plaintext).
  The load list shows slots 1-99, so the host sends every slot it has (file_find), not just 1-9.
- UTMT quirks: `global.map[? k]` compiles wrong (map becomes array) -> ds_map_set/find_value; `local += ...`
  inside `with(all)` fails at runtime -> global accumulator; CLI `load -s a.csx b.csx` hangs -> one script per run;
  it formats numbers with the Windows culture (custom negative sign breaks the build) -> run it with
  DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1.
- LoadLibrary needs an absolute path: `program_directory + "netplay.dll"`.
- The game folder is often not writable (Program Files) -> netplay logs go to `game_save_id`.
- The game window stays hidden until the first frame -> waiting screens are painted by the DLL (GDI) on the
  YYGameMakerYY window, and PeekMessage keeps Windows from flagging it "Not Responding".
- This dev environment sets NoDefaultCurrentDirectoryInExePath -> scripts call programs by full path.

## Layout
- `wizard/` launcher (C#, WinForms, net48): Patcher.cs (find game, verify sha, download UTMT CLI 0.9.2.0 [zip sha256
  e7573e45d107be34f81f955c6e4afc3c7c8f2628e5a6f307a871e3825b3dfb40] to %LOCALAPPDATA%\PonyvaniaOnlineCoop\tools,
  decompile atomically to work\decomp-<sha12> (count + exit-code check, complete.txt stamp), run the embedded
  src/build.csx, install data.win + netplay.dll + netplay.build marker), MainForm.cs (pages: game folder -> install ->
  play; gear = settings), Program.cs (command line, settings, LAN addresses).
- `src/build.csx` patcher (env NETPLAY_ROOT / NETPLAY_DECOMP / NETPLAY_WORK), `src/lab.csx` (lab save folder),
  `src/gml/` runtime, `src/netplay.c` -> `bin/netplay.dll` (`tools/dev/build-dll.sh`, mingw-w64).
- `tools/dev/`: lab-setup.ps1 (builds the exe, labgame + lab saves), run2.ps1 (host+client with -npnofocus),
  keys.ps1 (PostMessage keys), shot.ps1 (window capture), step.ps1, play2.ps1, mash.ps1/mash2.ps1 (random bots),
  win.ps1 (minimize), wizard-ui.ps1 (click launcher buttons).
- Ignored (local only): `work/`, `labgame/`, `wizard/bin|obj`, `tools/cli|gui|xdelta`, and legacy `backup/`
  (original data.win + saves backup), `decomp/`, `lab/`, `release/` (pre-launcher builds, superseded).
- `docs/determinism-audit.md`: pre-implementation audit (sources found, fixes planned).

## Design
- netplay.dll: TCP (NODELAY), length-framed string messages, blocking recv with timeout = the lockstep wait. Logs
  say loopback/LAN/internet, never addresses.
- Handshake (host -> client): pings (auto delay = clamp(ceil((rtt/2+8)/16.7)+1, 2, 12)), "S,build,seed,delay,os_id,hour",
  "C,<setting>,<value>" (inputTiming, commandType, language, skipIntro, skipIntroOnce, unlocks, music/soundVolume),
  "K,b,code" host P1 keys (tutorial text), "F,name,base64" raw files, "M,name,ds_map_write" for ponySaveFile*, "E".
- Client file mirror: save/settings names -> `netplay_client_<name>` in the same save folder (client's own saves
  never touched); all old mirror files are deleted first. Client mirror settings = its own settings.ini with the 8
  synced keys removed, then the host's values. Every setup message is validated (names: saveData.ini or
  ponySaveFile/savePonyFile + 1-4 digits, built canonically; K/C/S values checked); anything else = "bad handshake"
  and the mirror is cleared.
- Waiting to host (10 min) or join (30 s): Esc cancels (status "hosting/joining cancelled"), the close button or
  Alt+F4 quits the game. The listen socket is exclusive (a busy port fails with WSAEADDRINUSE).
- net_keyarr caches key codes while obj_settings is active (it is deactivated during freeze-frames and the quit
  dialog) and falls back to the calling instance's own key arrays.
- obj_netplay (persistent, created first in obj_settings Create; survives game_restart via globals):
  Begin Step net_sync(): sample local (both binding sets, raw Esc/Shift/Space, mouse x/y/buttons, hour, audio-done
  bits) -> send "I,f+D,..." -> block for remote frame f -> publish. Every 60 frames "H,f,hash" (x/y/object of all
  instances + room) -> DESYNC overlay + log. Draw GUI status line.
- Build id = ModVersion + first 6 bytes of SHA-256 over the runtime GML, every patched code entry (CRLF-normalized,
  sorted) and bin/netplay.dll.
- Launcher marker `netplay.build`: build id, version, embedded patch fingerprint, sha256 of the installed data.win.
  Install order: backup (tmp + verify + rename) -> delete marker -> copy netplay.dll -> stage data.win.new + verify ->
  MoveFileEx swap -> write marker atomically. Uninstall: remove mod files, then MoveFileEx the backup over data.win.
  The marker drives Update/Repair/Reinstall/newer routing and game-update detection (install refuses, uninstall does
  not roll the game back). Only one launcher may install at a time (named mutex).
- Patch counts (build output, verbatim):
  btn 881, ctype 4, deactivate_all 30, delta_time 3, draw_rng 1100, file_io 127, focus 7, fps 26, hostkey 24,
  hour 63, inject 2, io_clear 5, joy_exists 11, key_event_guard 113, mouse_btn 48, mouse_wheel 6, mouse_xy 447,
  os_id 1, pad_connected 1, padpress 20, randomize 1, rawkey 80, snd_done 3 (415 code entries patched),
  + per-file hooks (obj_settings Create, obj_player Step, logo FMV skip, pauseMenu rebinding no-op).
  Function definitions are never renamed.

## Next / open
- Real two-PC test (LAN, then internet with port forward). Watch for DESYNC in logs.
- First release: push tag v1.0.0 (GitHub Actions builds, attests and publishes the exe).
- In-game host/join menu; reconnect after a drop; spectator text for 1P saves.
- Residual risk: pause-menu window/gamepad-type pages read per-PC values; tantabus/discord audio flags (low).
- Game EULA (GameMaker boilerplate) forbids modifying/decompiling; the repo ships no game material and the patch is
  built on each player's PC. Asking the game's developer for their blessing is advisable.
