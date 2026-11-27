# Ponyvania Online Co-op

Online multiplayer for **[Ponyvania: Order of Equestria](https://ziggylung.itch.io/ponyvania)** by Ziggylung Studios. The game's built-in
2-player couch co-op becomes
online co-op: each player runs their own copy of the game, the two copies exchange button presses every
frame and stay identical (*lockstep netplay*). Connect over your home network or the internet with an
IP address and port. No controller is required on either side.

This repository contains **no game files and no game code**. The launcher builds the online version of the
game from your own copy, on your own PC.

> **Status:** works in testing with two copies of the game on one PC: menus, a 2-player new game, both players
> playing at once, pause menu, saving and loading, disconnects. **Not tested yet:** two separate PCs, a real
> internet connection, gamepads (keyboard was tested), long sessions with boss fights, cutscenes and the credits,
> and the administrator prompt the launcher uses when the game folder cannot be written to (for example under
> `C:\Program Files`). Reports are welcome, especially logs from a `DESYNC` (see Troubleshooting).

## What you need

- Windows 10 or 11
- Ponyvania: Order of Equestria **v3.12** for Windows, from [itch.io](https://ziggylung.itch.io/ponyvania)
  (`Ponyvania_Installer_Win_312.zip`, the current Windows download as of November 2026). The launcher checks that
  `data.win` has SHA-256 `4b6dc5b2c7c97342fb6c1d2e3f2c83d1b73a670fa39d5ed9cd126e528c894b77`. Both players need this
  same version. If the game gets a newer Windows version, the launcher will refuse it until this mod is updated for it.
- An internet connection the first time you install (the launcher downloads UndertaleModTool, about 60 MB)

## Get started

1. Download **`PonyvaniaOnlineCoop.exe`** from the [Releases](../../releases) page and run it. It needs no
   installation. Because the exe is not code-signed, Windows may say "Windows protected your PC": click
   **More info > Run anyway**. Every release exe is built by GitHub Actions from this repository's code, with a
   [build provenance attestation](../../attestations) you can check with
   `gh attestation verify PonyvaniaOnlineCoop.exe --repo GoldenCarrotMLP/ponyvania-online-coop`.
2. The first time, it walks you through three steps:
   1. **Find your game.** It suggests the folder it found; click **Next**, or **Browse** to pick the folder that
      contains `Ponyvania.exe`.
   2. **Install online co-op.** It checks the game version, downloads UndertaleModTool (checksum-verified),
      decompiles the game code, applies the netplay patch, and installs the result. The original `data.win` is
      kept as `data.win.original`. If Windows does not let the launcher change the game folder (typical for
      `C:\Program Files`), it asks for administrator permission and does that one step with it.
   3. **Play together.**
3. From then on the launcher opens straight on **Play together**. The **gear** (top right) opens Settings: game
   folder, reinstall/update, uninstall, play offline, help, the netplay logs folder and the log.

If the online co-op installed in your game is not the launcher's version, the launcher says so before you play:
**Update** (the launcher's version is newer), **Repair** (an install from an older launcher, or one that did not
finish), or, when your game has a *newer* version than the launcher, a note to use the newer launcher with an option
to keep the installed version.

Starting `Ponyvania.exe` normally still plays the regular game (single player or couch co-op).

## Play

- **Host (Player 1):** choose a port (7777 unless you change it) and click **Host game**. The game opens a window
  that says "waiting for player 2" and lists this PC's addresses; it waits up to 10 minutes. The launcher shows the
  address friends on your network should use (with a **Copy** link). Press **Esc** in the game window to stop waiting.
- **Join (Player 2):** type the host's IP address under **Join a friend** and click **Join game**. The port box is
  used, unless you type the address as `ip:port`. The game gives up after 30 seconds if it cannot reach the host
  (**Esc** cancels sooner).

On the same network, the friend types the host's local address (usually `192.168.x.x` or `10.x.x.x`).

Over the internet:

1. The host forwards **TCP port 7777** (or the port they chose) on their router to their PC's local address.
2. The host finds their public **IPv4** address (search "what is my ip" on that PC and use the address made of four
   numbers with dots). Addresses with colons are IPv6 and do not work.
3. The first time the host hosts, Windows Firewall asks about Ponyvania: click **Allow**. If that prompt was closed,
   open Windows Security > Firewall & network protection > Allow an app through firewall, and tick Ponyvania for
   your network type.
4. Some connections (mobile internet, or a router whose WAN address starts with 100.64 to 100.127) do not accept
   incoming connections at all. A virtual LAN tool such as ZeroTier or Tailscale works around that: use the address
   it gives the host's PC.

About saves and characters:

- The host's saves are used. When the friend connects, their game receives copies of the host's save files and
  gameplay settings and keeps them as `netplay_client_*` files in `%LOCALAPPDATA%\Ponyvania`. The friend's own
  saves are never touched.
- For both players to have a character, start a **new game and choose "Two" players**, or load a 2-player save.
  A 1-player save loads with only Player 1.
- Changing key bindings is not possible during an online session; set your controls in a normal game first.

During a session the top-left corner shows `NET P1 f<frame> d<delay> w<wait>ms` (P2 on the friend's side). The input
delay is chosen automatically from the ping (2 frames on a LAN).

## Troubleshooting

In-game messages appear top-left and start with `NETPLAY:`. A message ending in `(now offline)` means the session
ended; the game keeps running offline. To play online again, both players start from the launcher again.

| Message | Who sees it | What to do |
|---|---|---|
| `different netplay builds (host ..., you ...)` | friend | The two players have different versions of this launcher. Both use the same version (the host only sees `peer disconnected`). |
| `could not reach <ip>:<port>` | friend | Check the address and port, that the host is already waiting, the router port forward and the host's firewall. |
| `nobody joined` | host | Nobody connected within 10 minutes. Host again. |
| `could not listen on port <port>` | host | Another program (or another Ponyvania window) already uses that port. Close it or pick another port; the friend then uses the same port, and the router forward must match. |
| `hosting cancelled` / `joining cancelled` | either | Esc was pressed while waiting. The game continues offline. |
| `peer timed out (now offline)` / `peer disconnected (now offline)` | both | The connection dropped or the other game closed. Start again from the launcher. |
| `bad handshake` / `setup interrupted` / `player 2 stopped answering` | either | The connection broke while connecting. Try again. |
| `IPv6 addresses are not supported, use the host's IPv4 address (playing offline)` | friend | Use the host's IPv4 address (four numbers with dots). |
| `DESYNC @<frame>` (red) | both | The two games drifted apart: this is a bug. Please report it with `netplay_host.log` / `netplay_join.log` (Settings > **Open the netplay logs folder**). The logs contain no IP addresses. |
| Launcher: `data.win is not the original Ponyvania v3.12 file` | | The game is a different version or was modified. Install Ponyvania v3.12 (reinstall the game), then install online co-op. |
| Launcher: `changed after online co-op was installed` | | The game was updated or changed after installing. This version supports v3.12 only. Settings > **Uninstall** removes the mod and leaves the new game as it is. |
| Launcher: `Could not remove netplay.dll` / `Could not update netplay.dll` | | The game (or something else) still has the file open. Close every Ponyvania window and try again. |
| Launcher: `Close Ponyvania first` | | A game window from that folder is still open. |

## Uninstall

Settings > **Uninstall** restores the original `data.win` from `data.win.original`, removes `netplay.dll` and
`netplay.build` from the game folder, and removes this mod's files from `%LOCALAPPDATA%\Ponyvania` (the
`netplay_client_*` copies and the netplay logs). Your own saves are not touched. If the game was updated after
installing, uninstall leaves the new game as it is and keeps the old v3.12 file as `data.win.v3.12-original`
(about 160 MB); delete it if you don't need it.

Other files that can stay in the game folder (safe to delete by hand):
- `data.win.original.bad-<date>-<time>`: a `data.win.original` that was not the v3.12 original (for example a
  backup made by another tool). The launcher sets it aside instead of deleting it.
- If you reinstalled the game after installing online co-op, the launcher offers Install, not Uninstall. Your
  `data.win` is then the original again; `data.win.original` (about 160 MB), `netplay.dll` and `netplay.build` can
  be deleted by hand, or the next Install replaces them.

The launcher keeps its downloads and cache (UndertaleModTool and the decompiled game code, about 170 MB) in
`%LOCALAPPDATA%\PonyvaniaOnlineCoop` and its settings in `%APPDATA%\PonyvaniaOnlineCoop`; delete those folders to
remove everything. Hosts can also remove the router port forward and the Ponyvania entry under Windows Security >
Firewall & network protection > Allow an app through firewall.

## How it works

- **`netplay.dll`** (`src/netplay.c`): a small TCP connection with length-framed messages. Its blocking receive is
  the lockstep wait: a frame starts only when the other player's input for that frame has arrived.
- **`obj_netplay`** (`src/gml/`): a new persistent object. Every frame it samples the local player's buttons (the
  game turns gamepad buttons into its own key presses, so pads should work too, but only keyboard was tested), sends
  them for frame *f + delay*, waits for the other player's input for frame *f*, and publishes both. Every second both
  sides compare a checksum of the room, the instance count and every instance's type and position, and show
  `DESYNC` if they differ. A difference in other state (HP, items, random numbers) is only caught once it changes one
  of those.
- **The patch** (`src/build.csx`) rewrites the decompiled game code so that the per-PC values known to affect
  gameplay come from the synced data instead:
  - every key check (`keyboard_check*` on the game's key bindings) reads the synced per-player buttons, so key
    bindings never need to match between PCs;
  - the random seed is shared at connect time; random calls in Draw events use a separate generator;
  - window focus, the clock hour, `fps`, `delta_time`, the mouse (two mouse-aimed subweapons), music-finished
    checks, the controller check for 2-player mode, and keyboard-only debug/function keys are replaced or synced;
  - the friend's save and settings files are redirected to mirrored copies of the host's;
  - a few known leftovers (sound-effect replays, window-size options in the pause menu) still read local values.
- **Build id:** a fingerprint of all patched code plus the DLL. Two players who install the same launcher version on
  the same game version get the same id; the game refuses to connect different builds. The launcher records which
  version it installed (`netplay.build` in the game folder) and compares it with its own before you play.

`MODLOG.md` is the development journal (verified facts about the game, design, test log, patch counts).
`docs/determinism-audit.md` is the audit made *before* the patch was written: the sources of non-determinism found in
the original game and the fix planned for each. Where the code took another route, `MODLOG.md` and `src/build.csx`
are authoritative.

## Repository layout

| Path | What |
|---|---|
| `wizard/` | The launcher, `PonyvaniaOnlineCoop.exe` (C#, WinForms, .NET Framework 4.8). It embeds `src/` and `bin/netplay.dll`. |
| `src/build.csx` | UndertaleModTool script that patches the decompiled game code |
| `src/gml/` | Netplay runtime in GML (`net.gml`, `obj_netplay` events) |
| `src/lab.csx` | Developer lab builds only: renames the build so its saves go to `%LOCALAPPDATA%\PonyvaniaNetLab` |
| `src/netplay.c`, `bin/netplay.dll` | Network DLL source and the prebuilt DLL the launcher installs |
| `tools/dev/` | Developer lab and test helpers |
| `docs/` | Determinism audit |
| `.github/workflows/build.yml` | Builds the exe; a `v*` tag publishes a release |

## Development

- **Build the launcher:** `dotnet build wizard/PonyvaniaOnlineCoop.csproj -c Release` (any .NET SDK 6 or newer on
  Windows) gives `wizard/bin/Release/PonyvaniaOnlineCoop.exe`.
- **Command line:** `--install <dir>`, `--uninstall <dir> [--no-save-cleanup]`, `--build <dir> --output <file> [--lab]`
  (build only), `--game <dir>`, `--selftest` (also checks that the launcher version equals `ModVersion` in
  `src/build.csx`; keep them equal when releasing), and `--quiet [--log <file>]` to run without a window (exit code
  0 = ok, 1 = failed, 2 = bad arguments). The administrator relaunch uses `--quiet`. The environment variable `PONYVANIA_COOP_SETTINGS` points tests at their own settings file.
- **Game switches** (what the launcher passes): `-nphost <port>`, `-npjoin <ip[:port]>`, optional `-npdelay <frames>`;
  test-only `-npnofocus` makes an unfocused window accept input. Logs: `netplay_host.log` / `netplay_join.log` in the
  game's save folder.
- **Lab:** `tools\dev\lab-setup.ps1` builds the launcher, creates `labgame\` (a full copy of the game running a lab
  build with its own save folder) and seeds the lab save folder with copies of your saves. `run2.ps1` starts a host
  and a client of the lab game on one PC. `step.ps1` sends keys and saves screenshots of both windows to
  `work\lab\<Tag>_h.png` / `_c.png`; `play2.ps1` (scripted keys) and `mash2.ps1` (random keys) only send input; they
  post window messages, so they never take over your keyboard. `wizard-ui.ps1` clicks the launcher's buttons.
- **`netplay.dll`:** `tools/dev/build-dll.sh` rebuilds it with mingw-w64 gcc (MSYS2). The DLL is part of the build
  id, so commit the rebuilt DLL.
- **Release:** push a tag such as `v1.0.0`; GitHub Actions builds the exe, attests it and creates the release.

Generated and game-derived files (`work/`, `labgame/`, `wizard/bin`, downloaded tools) are ignored by git. Never
commit game files or decompiled game code.

## Credits and licenses

- This project's code is under the MIT license (`LICENSE`).
- `netplay.dll` contains parts of the MinGW-w64 runtime; their notices are in `THIRD-PARTY-NOTICES.txt` (also shown
  in the launcher under Settings > Licenses).
- [UndertaleModTool](https://github.com/UnderminersTeam/UndertaleModTool) (GPL-3.0) decompiles and rebuilds the game
  code. The launcher downloads it from its official release; it is not included here.
- [Ponyvania: Order of Equestria](https://ziggylung.itch.io/ponyvania) is made by Ziggylung Studios; get the game on itch.io. This is a fan-made
  mod, not affiliated with or endorsed by its creators.
