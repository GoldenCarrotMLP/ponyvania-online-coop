# Ponyvania lockstep determinism audit

> **Read this first.** This is the audit made *before* the netplay patch was written: the sources of
> non-determinism found in the original game, and the fix planned for each. The implementation sometimes took
> another route (for example, joystick_support_new stays enabled and local key bindings are kept, because every key
> check reads synced per-player buttons; unlocks are synced by sending the host's os_id). Where this file and the
> code differ, `MODLOG.md` and `src/build.csx` are authoritative.

Source: decompiled CodeEntries of the original v3.12 data.win (generated locally by the launcher, never committed; GMS 2.3, bc17). Read-only audit, 2026-11-27.
Paths below drop the `gml_Object_` / `gml_GlobalScript_` prefix where it is obvious.

## 0. Wrong assumptions found during the audit

| Assumed | Actually so | Consequence |
|---|---|---|
| "The game never calls randomize()" | `obj_settings_Create_0.gml:393` calls `randomize();` once at startup (no `random_set_seed` anywhere) | Harmless only if the netplay layer calls `random_set_seed(synced)` **after** obj_settings Create (e.g. at connect / session start). Seeding before Create is overwritten. |
| "All gameplay input is via keyboard_check* on obj_settings.key*" | Mostly true, but the player also reads `mouse_check_button(mb_left)`, `mouse_x/mouse_y` (Rapid Fire, The Creator), gates movement on `window_has_focus()`, and raw KeyPress events (Esc, Home, F2) change sim state. See 1, 2, 6. | These must be patched or synced in addition to the key arrays. |
| `keyboard_check_direct` behaves like the other checks | On Windows it reads the hardware key state directly (works unfocused, which is why the game pairs it with `window_has_focus()`). Virtual presses from `keyboard_key_press` may not be seen by it. 139 calls on 92 lines in obj_player Step_0, 2 in Step_2, 1 in playerWhip Step_1, 1 in script_movement. | **Verify in lab**: inject a key with `keyboard_key_press` and test `keyboard_check_direct`. If it is not seen, rewrite every `keyboard_check_direct(` to `keyboard_check(` (or a net wrapper). In any case the peer's real keyboard must never leak in through it. |

## 1. Mouse

| File:line | What | Sim? | Fix |
|---|---|---|---|
| obj_player_Step_0:163, 394, 399 | `mouse_check_button(mb_left)` fires **Rapid Fire** | **SIM** | Replace with net-synced per-player button (`global.net_mb[num]`) or `false` |
| obj_player_Step_0:360-368 | Rapid Fire bullet `direction = point_direction(..., mouse_x, mouse_y)` | **SIM** | Use synced `net_mx[num]/net_my[num]` (send room coordinates, 1 sample per frame per peer), or aim from facing |
| obj_player_Step_0:456, 462 | **The Creator**: `mouse_check_button(mb_left)` + `collision_circle(mouse_x, mouse_y, ...)` | **SIM** | same |
| obj_player_Step_0:728-739, 772-773; obj_player_Create_0:286-287 | `oldMouseX/Y` paint-trail state, written **every step unconditionally** | **SIM** (instance var; affects later paints) | same (all `mouse_x/y` in obj_player -> synced values) |
| obj_changeling_Alarm_5:4919 | enemy copy of Rapid Fire aims at mouse when no obj_player exists | SIM (edge case) | same synced value, or player 0's |
| obj_cozyGlow_Step_0:948-950 | `goToMouse` homing | dead code (`goToMouse` only ever set false) | none |
| obj_shopMenu_Step_0:56,70,84-90 | wheel + click to buy | **SIM** (in-game shop changes inventory/money) | force mouse off, or sync |
| obj_pauseMenu_Step_0 (200 refs on 88 lines), obj_questMenu_Step_0:207 | pause/quest menus, click/wheel | **SIM** (pause menu runs during lockstep, changes equipment/settings) | force mouse off |
| obj_titleScreen_Step_0:84-94,404-408; obj_loadGame_Step_0 (68 refs on 34 lines); obj_creationMenu_Step_0 (153 refs on 84 lines); obj_ziggylungLogo_new_Step_0:49 | pre-game menus | menu (sim if lockstep starts before them) | force mouse off, or start lockstep after load |
| obj_settings_Step_1 (Begin Step) | `device_mouse_*` touch overlay | inert: gated by `androidOverride` which is always false (Create:4,7) | none |
| obj_settings_Draw_0:1412 | reticle drawn at mouse | presentation | none |
| obj_settings_Mouse_53 (global left press) | debug spawner; `room_language` test tool | debug only (`debug_mode` / dev room) | none |
| obj_fmv_Mouse_53, obj_testDisc_Mouse_54 | test objects, never created in normal play | none | none |
| GlobalScript nsp_variable_global_get | debug console | debug | none |

Simplest safe route: wrap all `mouse_check_button*`, `mouse_wheel_*`, `mouse_x/mouse_y` reads to return synced values (or false/0). Note: `mouse_x` is one global, so in local co-op both players' Creator/Rapid Fire already share one mouse. In netplay, give each `num` its own synced mouse.

## 2. Focus / OS / machine-dependent

| File:line | What | Sim? | Fix |
|---|---|---|---|
| script_movement:7, 45, 84 | `window_has_focus()` gates walk L/R and jump for obj_player | **SIM, HIGH** (an unfocused peer stops simulating movement for both players) | replace with `true` |
| obj_player_Step_0:7287, 7295, 12585, 18489 | `keyboard_check_direct(...) && window_has_focus()` (walk, duck) | **SIM, HIGH** | replace with `true` (and the direct fix from section 0) |
| obj_settings_Create_0:283-310 | `os_id` = first 8 digits of the first value of `os_get_info()` (order of ds_map iteration, machine-specific) | feeds unlocks | see 5: the host sends decoded unlock flags, or force `os_id` to the host's value |
| scrip_saveLoadUnlocks | `unlocks` stored in settings.ini as `os_id + 21/24/32` | **SIM-ish** (Foal/BatPony/Alicorn availability, character creation) | the host sends `unlockFoal/BatPony/Alicorn` |
| obj_settings_Create_0:941-951 `joysticks`, obj_creationMenu_Step_0:5250, 5305, 5564 | **2-player mode requires `joystick_exists(1) or (2)`** locally; otherwise players is forced back to 1 | **SIM / setup** | force `joystick_exists` true in those checks (or set `players=2` from netplay) |
| script_saveSettings:3-6, pauseMenu/titleScreen `window_get_*` | stores window size into settings | presentation | none |
| loadSettings:68-76 `display_set_timing_method` | vsync method from ini | pacing only | none (netplay governs pacing) |
| obj_settings_Step_0:5178-5186 clipboard | debug spawner | debug | none |
| steam_*, os_is_*, environment_*, parameter_* | **none present** | — | — |

## 3. Time sources

| File:line | What | Sim? | Fix |
|---|---|---|---|
| obj_player_Step_0:1261-1280, 1489-1500, 4686-4720, 19230-19241, 19516-19527 | **Celestial Brooch / Lunarian Brooch** stat bonus by `current_hour` (6-18 = day) | **SIM, HIGH** (time zones differ; the hour boundary is crossed on different frames) | replace `current_hour` with a synced `global.net_hour` (the host sends it at connect, held constant or advanced by frame count) |
| script_weaponSTR:64,75 / CON:48,59 / INT:416,427 / LCK:41,52 | same brooch formulas | **SIM** | same |
| obj_pauseMenu_Step_0:1334-1345, 1597-1608, 4188-4199, 4372-4383, 5281-5292, 5541-5552 | equip-screen brooch stat apply | **SIM** | same |
| obj_clockHands_Step_0 | wall clock hands from `current_hour/minute` | presentation (only drawn) | ok, or the same synced hour |
| obj_holo_Draw_0:4, obj_drawBossTrophies_Draw_0:52 | `current_time` shimmer | presentation | none |
| edgefmv_play (delta_time) | FMV extension, used only by obj_fmv (test object) | none | none |
| script_crashReports | timestamp in crash.txt | none | none |
| **fps** in Step: obj_backgroundGears/Snow/tilePerspective_Step_0 (set `obj_settings.dontDrawPart`), obj_invisible/poisonShade/shadowfright/slime/windigoSurface_Step_0 (set `dontDrawSurf` **and `instance_destroy()`**) | auto-quality when `fps < 45` | **SIM risk**: instance counts differ, particle emitters stop (see 9, particle RNG). The flags are read in Create of later effect objects and reset in settings_Alarm_1/chatMessage | replace `fps` with constant 60 in these Step events |
| obj_pauseMenu_Step_0:124-521 | menu key-repeat speed scaled by `fps` | **SIM** (menu cursor in lockstep) | `fps` -> 60 |
| obj_settings_Draw_0:964-974 | FPS display | presentation | none |
| playtime `playerTimeSeconds/Minutes/SHours` | counted by obj_settings_Alarm_0 (frame alarm) | deterministic; loaded from the save. Used by the Hourglass item and filthyStory | the save sync covers it |
| get_timer, date_current_* (except the crash log), current_second/day/... | **none** | — | — |

## 4. Audio-driven logic

`dontLoadMusic` is always false (Create:400, 418), so its many checks are constant.

| File:line | What | Sim? | Fix |
|---|---|---|---|
| obj_creditsText_Step_0:227, 239 | can only skip credits `if !audio_is_playing(msc_endingTheme)` | **SIM** (room transition timing) | replace with a frame timer or the same check against a synced flag; low priority |
| obj_badEnding_Step_0:197 | game-over input accepted only after `msc_gameOver` stops | **SIM** | same |
| obj_nightmareMoon_Step_0:1017-1029 | `audio_sound_get_track_position` -> `timerC` | presentation (only seeks music) | none |
| obj_tantabusStormKingThunder_Step_0:173 | `extraSound += 1` only when `!audio_is_playing(snd_electricity)` | **SIM-ish** (instance var, only controls replay) | low; replace with `true` |
| obj_discordA_Step_0:668 | `spoken[0] = true` only when the voice line is not already playing | **SIM-ish** (flag only gates the voice) | low |
| par_enemy_Collision_par_subWeapon:58 | block sfx only if not playing | presentation | none |
| obj_arenaAi_Step_0:290-317, obj_playMusic_*, obj_playBossMusic_*, obj_playEndlessMusic_*, boss-death `audio_stop` blocks | music sequencing, gated by `musicGlobalVolume > 0` (per-machine ini) | presentation, but they create/destroy music-controller instances | keep volumes > 0 on both (force e.g. 0.0001 instead of 0), or ignore: instance-id offsets alone don't break logic |
| `audio_emitter_pitch(..., random(...))` e.g. script_movement:323 (Whoopie Cushion), obj_chrysalis_Step_0:2525-2542, obj_gildaCage_Step_0:494-511, obj_player_Collision_obj_cockatriceBullet:48 (14 files) | random() inside sfx code | deterministic **as long as** the gate (`audio_emitter_exists`) is the same on both, which it is (emitters are created in settings Create) | none; just never gate RNG on volume |

## 5. File I/O, saves, settings

Save dir: `%LOCALAPPDATA%\Ponyvania\` (GMS sandbox; on the test PC it contains `settings.ini`, `savePonyFile1`, `saveData.ini`, `crash.txt`, `cache\`). Language files are read from the install dir.

| File | Format | Written / read by | Gameplay-relevant content |
|---|---|---|---|
| `settings.ini` | plain INI | `script_saveSettings(0)` / `script_loadSettings(0)`, `scrip_saveLoadUnlocks` | key/joy bindings p1/p2, `inputTiming` (=`buttonDelay`, **used in obj_player_Step_0:14395**), `commandType` (=`commandInputType`, **used in player command inputs 12936, 13290, script_movement, obj_noobMode**), `language`, volumes, window, `skipIntro`, `unlocks` (os_id-keyed) |
| `ponySaveFile<N>` | `ds_map_secure_save` (new format, `mumboJumbo == true`) | `script_saveSettings(1/3)` / `script_loadSettings(1/3)`; obj_loadGame | full save: stats, inventory, `numberOfPlayers`, story flags, playtime, bindings copy |
| `savePonyFile<N>` | legacy INI encrypted with `fast_file_key_crypt` (key `ab+cd+ef+gh`); decrypted to a temp **`saveData.ini`** then read with ini_* | same scripts (`mumboJumbo == false`); obj_loadGame converts it to ponySaveFile on load (Step_0:1497-1513, 2296-2322) | same |
| `saveData.ini` | plaintext temp of the above (left behind on disk) | load/save | transient |
| `language<Lang>.ini` | INI in the install dir | `script_getLanguageText` (called at runtime by NPC/chat Step events), obj_settings_Create:1202 | dialogue text; **text length can drive chat/cutscene timing**, so both peers must use the same language |
| `crash.txt`, `cache\fmv` | logs / FMV cache | crash handler / edgefmv | none |

Entry points: `script_loadSettings(arg0, file)` (0=settings.ini, 1=full save, 3=partial/copy, 2=alt), `script_saveSettings(arg0, file)`, `scrip_saveLoadUnlocks(0 save | 1 load)`, `script_clearSettings` (new game defaults), obj_loadGame Create_0 (enumerates slots for the menu) / Step_0:1505, 2322-2742 (actual load + creation of obj_player per `players`).

**Hazard: settings.ini is re-read mid-game.** `script_loadSettings(0,0)` runs at obj_settings_Step_0:284, 292 (savepoint music reload), 4730, obj_playMusic_Alarm_0:8 (on any room with obj_savePoint), obj_arenaAi_Create_0:17, obj_startingLogo_Alarm_4, obj_creationMenu/loadGame/createName Create. Each call overwrites bindings, `buttonDelay`, `commandInputType`, language and unlocks with the **local** ini. Writes (`script_saveSettings(0)`) happen from the pause menu, the F3/F4 handlers and save points.

What the host must send so both start identically:
1. RNG seed (apply after obj_settings Create; see 0).
2. The chosen save file bytes (`ponySaveFile<N>` or `savePonyFile<N>`) -> the client writes them to the same slot name, or loads from a buffer.
3. The gameplay-relevant settings.ini values: `inputTiming`, `commandType`, `language`, `skipIntro`, unlock flags (decoded booleans, since `unlocks` is keyed to os_id), and **fixed canonical key bindings** for both players (the netplay layer injects logical buttons into those keycodes).
4. Patch `script_loadSettings(0)` (or the ini reads) so that mid-game reloads re-apply the synced values instead of the local file; at least for those keys plus bindings.
5. A synced `current_hour` (see 3).

## 6. Input outside the keyboard_check family

| File:line | What | Sim? | Fix |
|---|---|---|---|
| joystick_support_new (called from obj_settings_Step_0:251 every step when `noJoy == false`, obj_stopEverything_Step_0:1, obj_badEnding_Step_0:1) | reads `gamepad_*` and converts it to `keyboard_key_press/release` on keys `key*[controllerPlayer]` | **SIM**: local pads inject into the sim. Also runs **mid-Step** (inside obj_settings Step), not Begin Step | disable (force `noJoy = true`, or stub the script); read pads in the netplay layer and inject before any Begin Step |
| obj_settings_KeyPress_113 (F2) | swaps `obj_settings.joyNum[0/1]` (gamepad<->player map) | local mapping only once joystick_support is disabled | block or ignore |
| obj_pauseMenu_Step_1:6-173 | key rebinding via `keyboard_lastkey` and `joystick_check_button` | **SIM** (rebinds both peers' key arrays from one peer's raw key) | disable rebinding in netplay |
| obj_settings_Step_0:5176-5246 | `keyboard_lastkey/lastchar` debug spawner | debug only | none |
| obj_shopMenu_Alarm_0 | self-generated `keyboard_key_release/press(keyStart[0])` | deterministic (runs in sim) | OK, but the injection layer must not overwrite it within the frame |
| obj_settings_Step_1 | `keyboard_key_press` from the touch overlay | inert (`androidOverride` false) | none |
| obj_pauseMenu_Step_0:1933, 1958, 5011; obj_stopEverything_Step_0:29, 105 | `io_clear()` | deterministic in sim, but it wipes injected key state mid-frame | the injection layer must treat io_clear as "all released", same on both |
| obj_startingLogo_Step_0:5 | `joystick_check_button(0, n)` skip logo | menu (pre-session) | none |
| **Raw keyboard events (KeyPress_N)** | obj_settings_KeyPress_27 (**Esc** -> quit dialog obj_stopEverything, `instance_deactivate_all`), obj_stopEverything_Step_0:103 `vk_escape`, obj_settings_KeyPress_36 (**Home**: `randomizeChaosA/B = round(random(2))` **outside debug**, consumes RNG), KeyPress_112 F1 showFPS, 114 F3 / 115 F4 window and save settings, obj_holo_KeyPress_32 (Space toggles `holo`) | **SIM**: Esc and Home definitely (Home desyncs RNG instantly) | do not deliver raw OS key events for these keys to the runner (filter them, or route them through netplay as synced inputs). Map pause and quit to synced keyStart |
| Other KeyPress/Keyboard events (cozyGlow, luna, rulerSword, nightmareMoon, ursaMinor, player 49-56, treant, batCompany, vampire, creditsText, questMenu numpad...) | all gated by `debug_mode`, `obj_settings.debug` or `testAnimation` (always false) | none in release | none |

## 7. Instance deactivation

Uses only `instance_deactivate_all(true)`, `instance_deactivate_object` and `instance_activate_*`. **No region deactivation.**
- **Pause**: obj_settings_Step_0 ~1403-1440 (and the P1 branch above it): either player's Start -> `instance_deactivate_all(true)` (keeps obj_settings), re-activates obj_playMusic/obj_playBossMusic/obj_arenaAi, creates `obj_pauseMenu` with `num` = pausing player, and sets the view to 256x192. Unpause in obj_pauseMenu_Step_0:5100, 5124 -> `instance_activate_all()`.
- **Esc quit dialog**: obj_settings_KeyPress_27:74 creates obj_stopEverything, which deactivates everything (:106, `with (newStop) instance_deactivate_all(true)`).
- **Freeze-frame effects**: level-up/level-name messages (settings Step_0:3788, 4092, 4158 after drawing to `psurf`), item pickups (obj_itemDrops_Collision_obj_player, 7 sites), boss intros/transformations (chrysalis:547, cozyGlow:9730, discordA:4909, nightmareMoon:1000, crashFourHolyBeasts_Alarm_0:20), player death/cutscene (player_Step_0:18735), settings Alarm_1/6/7/8/9 (room transitions), chatMessage. Activated again by the message objects (levelUpMessage_Step_0:43, levelNameMessage_Step_0:66, ...).
- **Per-object**: script_passiveAdd/Remove(+Alicorn) and obj_worldMap_Create deactivate familiar/weapon segments; doors deactivate/reactivate.

Implication for stalling: the game itself calls `instance_activate_all()` from many places, so a netplay "deactivate everything to stall" would be undone or would collide with the game's own freeze logic. Worse, during a stall Draw still runs (random() in 184 Draw files, Draw-side `instance_destroy` in obj_uneVine/obj_thunder_fork_complex/obj_aluraUneDeath) and particle systems keep updating, so peers that stall a different number of frames desync. **Recommended: stall by blocking inside the netplay DLL call at the start of the frame (the whole runner frame waits), not by deactivation.**

## 8. Video / async / network

- `video_*` (native): only obj_ziggylungLogo_new (intro `PonyvaniaIntro.mp4`, ends on `video_get_position/status`), titleScreen Create `video_close`. Pre-game only. Fix: start lockstep after the title, or force `skipIntro`.
- edgefmv_* / obj_fmv: a test object, never instantiated.
- **No async events** (no Other_6x/7x files), no `http_*`, `network_*`, `buffer_*_async`, `steam_*`. Only `show_message_async` in error paths.

## 9. Other nondeterminism

| Item | Where | Sim? | Fix |
|---|---|---|---|
| Particle RNG | 41 Step/Create/Alarm/script files (44 with Collision/Destroy) call `part_emitter_*`; none calls `part_particles_create`, 150 files use `effect_create_*` | GM particles likely draw from the same RNG as random(), **verify in lab**. They are deterministic if emitted identically, which breaks when gated by `fps` (section 3) or when stalls let systems update extra frames | constant fps (section 3); stall by blocking (section 7) |
| RNG in Draw | 184 Draw files call random/choose | fine only if Draw runs exactly once per sim frame on both peers (no minimize skip, no extra frames during a stall) | keep both windows drawing; block-style stall |
| State changes in Draw | obj_uneVine_Draw_0:32,42, obj_thunder_fork_complex_Draw_0:56, obj_aluraUneDeath_Draw_0:45 `instance_destroy()` | SIM via Draw | same condition |
| Camera | only view 0 is used; obj_visionCenter_Step_0:1915-1923 positions it from sim state; W/H set by game code (256x192 * `viewScale`), never from window size | **shared single camera** -> the 95 Step files (133 non-Draw files) using `__view_get(XView/YView)` (on-screen spawns, culling) are deterministic | none |
| Surfaces | `surface_exists(psurf)` etc. in a few Step events (pause snapshot), no `surface_getpixel`/`draw_getpixel` | presentation (a surface can be lost on one machine) | none expected |
| ds_map iteration | only os_get_info (os_id, see 2) | — | — |
| game_set_speed / room_speed writes | none (room_speed only read in edgefmv) | — | — |
| get_integer/get_string/show_question | none | — | — |
| `debug_mode` | many debug key handlers | same on both if both run the same exe | run a release runner on both |

## 10. Frame order, global controller, 2-player setup

- **Global controller: `obj_settings`**. Persistence is not visible in CodeEntries (no object metadata), but it is effectively persistent: it holds all player/stats arrays, survives `instance_deactivate_all(true)` (notme), and `playerID[]` references persist across rooms. obj_player instances are also persistent (created once in creationMenu/loadGame).
  - Begin Step `obj_settings_Step_1` (270 lines): Android touch overlay only (inert).
  - Step `obj_settings_Step_0` (5642 lines): blackFade/doom, `persistentRoomAlarm`, mid-game `script_loadSettings(0,0)` (284/292/4730), demon mail, **`joystick_support_new()` at 249-252**, HP/MP clamps, LUCK calc, **pause handling (~1400-1440)**, music updates (~2508), level-up freeze (~3788, 4092, 4158), debug spawner (~5110-5246).
  - End Step `obj_settings_Step_2` (33 lines): HP limit clamp in roomTb.
  - Other: Alarm_0 (playtime seconds), Alarm_1/2/6-9 (room transitions, boss music stops), Draw_0/72/75, Other_3/4, KeyPress 16/27/35/36/45/49-52/107/109/112-116, Keyboard 33/107, Mouse_53.
- **Player objects**: `obj_player` Create_0:272-273 sets `num = 0; joyNum = 0`. Player 1 is created in obj_creationMenu_Step_0:108-110 / 897-899 (`playerID[0]`, num 0, joyNum 0); **player 2 at obj_creationMenu_Step_0:1500-1502** (`obj_settings.playerID[1] = instance_create(...)`, `num = 1`, `joyNum = 1`). On load: obj_loadGame_Step_0:2740-2744 loops `num < obj_settings.players` and sets `num = joyNum = num`. `obj_settings.players` comes from the save (`numberOfPlayers`) or creationMenu (5254/5310, which **requires a local gamepad**, see 2); obj_pauseMenu_Step_0:6 also sets players from `realControlNum` on room_title.
- **joyNum -> keys**: the player reads `obj_settings.key<Action>[joyNum]` (keyLeft/Up/Right/Down/Attack/Jump/Special/SubA/SubB/ShiftL/ShiftR/Start), loaded from settings.ini `p1Key*` (index 0) / `p2Key*` (index 1) in script_loadSettings(0) lines 6-50. Gamepads are mapped separately: `obj_settings.joyNum[controllerPlayer]` (device index, joystick_support_new:14-79, swapped by F2) -> `keyboard_key_press(key*[controllerPlayer])`. Many menus and cutscene skips read only `key*[0]` (player 1).
- Per-player stats live in obj_settings arrays indexed by `num` (`playerHP[num]`, `playerSubA[num]`, `playerAccessory[num]`...).

## Priority fix list

1. `random_set_seed(sync)` after obj_settings Create.
2. `window_has_focus()` -> `true` (script_movement and 4 sites in player Step_0).
3. `keyboard_check_direct` -> injected state (verify; 96 lines / 143 calls).
4. Mouse in obj_player (Rapid Fire / The Creator / oldMouse) -> synced per-player values, or disabled; disable mouse in shop and pause menus.
5. `current_hour` -> synced value (player Step_0, weapon STR/CON/INT/LCK scripts, pauseMenu).
6. `fps` -> 60 in the 8 effect objects (section 3) and the pause menu.
7. Disable joystick_support_new (`noJoy`) and inject pads from netplay before Begin Step; filter raw Esc/Home/F-keys/Space.
8. Sync the save file plus gameplay settings (inputTiming, commandType, language, unlocks, bindings); neutralise mid-game `script_loadSettings(0)` overwrites.
9. Remove the gamepad requirement for 2P in creationMenu.
10. Stall by blocking the frame, not by deactivation. Ensure Draw runs exactly once per frame on both peers.
11. Low: credits/badEnding audio gates, tantabus `extraSound`, discord `spoken`.
