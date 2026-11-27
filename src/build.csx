// Ponyvania online co-op: patches the game's code for lockstep netplay.
// Run by the launcher (wizard/Patcher.cs):  UndertaleModCli load <original data.win> -s src/build.csx -o <out.win>
// Environment: NETPLAY_ROOT (repo root), NETPLAY_DECOMP (decompiled CodeEntries of the ORIGINAL data.win),
//              NETPLAY_WORK (scratch folder for logs). Reads src/gml/*, patches the decompiled GML, imports it.
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UndertaleModLib.Compiler;

const string ModVersion = "1.0.0";
string Env(string k) { var v = Environment.GetEnvironmentVariable(k); return string.IsNullOrEmpty(v) ? null : v; }
string root = Env("NETPLAY_ROOT") ?? Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(ScriptPath)));
string work = Env("NETPLAY_WORK") ?? Path.Combine(root, "work");
string decomp = Env("NETPLAY_DECOMP") ?? Path.Combine(work, "decomp", "CodeEntries");
string gml = Path.Combine(root, "src", "gml");
if (!Directory.Exists(decomp)) throw new Exception("Decompiled code not found: " + decomp);
Directory.CreateDirectory(work);
string ReadText(string p) => File.ReadAllText(p).Replace("\r\n", "\n");   // same text whatever git did to line endings
var log = new StringBuilder();
var counts = new SortedDictionary<string, int>();
void Count(string k, int n = 1) { counts[k] = (counts.TryGetValue(k, out var v) ? v : 0) + n; }
var runtime = new List<(string Name, string Text)> {
    ("gml_GlobalScript_net", ReadText(Path.Combine(gml, "net.gml"))),
    ("gml_Object_obj_netplay_Create_0", ReadText(Path.Combine(gml, "obj_netplay_Create_0.gml"))),
    ("gml_Object_obj_netplay_Step_1", ReadText(Path.Combine(gml, "obj_netplay_Step_1.gml"))),
    ("gml_Object_obj_netplay_Draw_64", ReadText(Path.Combine(gml, "obj_netplay_Draw_64.gml"))),
};
var patched = new List<(string Name, string Text)>();

string[] btnNames = { "Up", "Down", "Left", "Right", "Jump", "Attack", "SubA", "SubB", "Special", "ShiftL", "ShiftR", "Start" };
string btnAlt = string.Join("|", btnNames);
const string IDX = @"((?:[^\[\]]|\[[^\[\]]*\])+)";          // array index, one level of nested [] allowed
const string PFX = @"(?:[A-Za-z_][A-Za-z0-9_]*\.)*";         // optional obj_settings. / creator. prefix
var reBtn = new Regex(@"keyboard_check(_pressed|_released|_direct)?\(\s*" + PFX + @"key(" + btnAlt + @")\[" + IDX + @"\]\s*\)");
var reRaw = new Regex(@"\bkeyboard_check(_pressed|_released|_direct)?\(");
var reInject = new Regex(@"\bkeyboard_key_(press|release)\(\s*" + PFX + @"key(" + btnAlt + @")\[" + IDX + @"\]\s*\)");
var reKeyEvent = new Regex(@"^gml_Object_.+_(KeyPress|Keyboard|KeyRelease)_\d+$");
var reDraw = new Regex(@"_Draw_\d+$");
var keepKeyEvents = new HashSet<string> {
    "gml_Object_obj_settings_KeyPress_112", // F1 show fps (local display)
    "gml_Object_obj_settings_KeyPress_114", // F3 borderless (local window)
    "gml_Object_obj_settings_KeyPress_115", // F4 window size (local window)
};
// Device-level scripts keep talking to the real hardware (local input only).
var skip = new HashSet<string> {
    "gml_GlobalScript_joystick_support_new", "gml_GlobalScript_joystick_support_old",
    "gml_GlobalScript_joystick_process_events", "gml_GlobalScript___joystick_2_gamepad",
    "gml_GlobalScript_joystick_check_button", "gml_GlobalScript___init_joystick",
    "gml_GlobalScript_joystick_xpos", "gml_GlobalScript_joystick_ypos", "gml_GlobalScript_joystick_direction",
    "gml_GlobalScript_joystick_exists", "gml_GlobalScript_joystick_has_pov", "gml_GlobalScript_joystick_name",
    "gml_GlobalScript_joystick_pov",
    "gml_Object_obj_settings_Step_1", // inert touch overlay
};
var playerMouse = new HashSet<string> {
    "gml_Object_obj_player_Step_0", "gml_Object_obj_player_Create_0", "gml_Object_obj_changeling_Alarm_5",
};
string[] fileFns = { "file_exists", "ini_open", "file_delete", "ds_map_secure_load", "ds_map_secure_save", "buffer_load", "buffer_save", "file_rename", "file_bin_open" };
var reFile = new Regex(@"\b(" + string.Join("|", fileFns) + @")\(");

string Mode(string suffix) => suffix switch { "_pressed" => "1", "_released" => "2", "_direct" => "3", _ => "0" };
string Rep(string s, Regex re, string key, MatchEvaluator ev)
{
    // Never rewrite a function definition (the game ships compatibility scripts such as `function joystick_exists(`).
    return re.Replace(s, m => {
        if (m.Index >= 9 && s.Substring(m.Index - 9, 9) == "function ") return m.Value;
        Count(key);
        return ev(m);
    });
}

foreach (var path in Directory.GetFiles(decomp, "*.gml").OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal))
{
    string name = Path.GetFileNameWithoutExtension(path);
    if (skip.Contains(name)) continue;
    bool isDraw = reDraw.IsMatch(name);
    string src = ReadText(path);
    string s = src;

    // Input
    s = Rep(s, reBtn, "btn", m => "net_btn(" + m.Groups[3].Value + ", " + Array.IndexOf(btnNames, m.Groups[2].Value) + ", " + Mode(m.Groups[1].Value) + ")");
    s = Rep(s, reRaw, "rawkey", m => m.Groups[1].Value switch { "_pressed" => "net_kp(", "_released" => "net_kr(", "_direct" => "net_kd(", _ => "net_kc(" });
    s = Rep(s, reInject, "inject", m => "net_inject(" + m.Groups[3].Value + ", " + Array.IndexOf(btnNames, m.Groups[2].Value) + ", " + (m.Groups[1].Value == "press" ? "1" : "0") + ")");
    s = Rep(s, new Regex(@"\bio_clear\(\)"), "io_clear", m => "net_io_clear()");
    s = Rep(s, new Regex(@"\bjoystick_exists\("), "joy_exists", m => "net_joy_exists(");
    s = Rep(s, new Regex(@"\bgamepad_is_connected\("), "pad_connected", m => "net_pad_connected(");
    s = Rep(s, new Regex(@"obj_settings\.([A-Za-z]+_press)\[" + IDX + @"\](?!\s*=(?!=))"), "padpress", m => "net_padpress(obj_settings." + m.Groups[1].Value + "[" + m.Groups[2].Value + "])");
    if (name == "gml_Object_obj_pauseMenu_Step_0")
        s = Rep(s, new Regex(@"obj_settings\.controllerType\[" + IDX + @"\](?!\s*=(?!=))"), "ctype", m => "net_ctype(obj_settings.controllerType[" + m.Groups[1].Value + "])");
    if (name == "gml_Object_obj_gaurdStory_Step_0" || name == "gml_Object_obj_noobMode_Step_0")
        s = Rep(s, new Regex(@"script_keyMaps\(obj_settings\.key(" + btnAlt + @")\[0\]\)"), "hostkey", m => "script_keyMaps(net_hostkey(" + Array.IndexOf(btnNames, m.Groups[1].Value) + "))");

    // Mouse (Draw events keep the local mouse: presentation only)
    if (!isDraw)
    {
        string sfx = playerMouse.Contains(name) ? "_p" : "_m";
        s = Rep(s, new Regex(@"\bmouse_check_button(_pressed|_released)?\(([^()]*)\)"), "mouse_btn", m => "net_mb" + sfx + "(" + m.Groups[2].Value + ", " + Mode(m.Groups[1].Value) + ")");
        s = Rep(s, new Regex(@"\bmouse_wheel_(up|down)\(\)"), "mouse_wheel", m => "net_wheel_m(" + (m.Groups[1].Value == "up" ? "0" : "1") + ")");
        s = Rep(s, new Regex(@"\bmouse_x\b"), "mouse_xy", m => "net_mx" + sfx + "()");
        s = Rep(s, new Regex(@"\bmouse_y\b"), "mouse_xy", m => "net_my" + sfx + "()");
    }

    // Machine-dependent values
    s = Rep(s, new Regex(@"\bwindow_has_focus\(\)"), "focus", m => "net_focus()");
    s = Rep(s, new Regex(@"\bdelta_time\b"), "delta_time", m => "net_dt()");
    s = Rep(s, new Regex(@"\brandomize\(\)"), "randomize", m => "net_randomize()");
    if (!isDraw)
    {
        s = Rep(s, new Regex(@"\bcurrent_hour\b"), "hour", m => "net_hour()");
        s = Rep(s, new Regex(@"(?<![\w.])fps(?!\w)"), "fps", m => "net_fps()");
    }
    s = Rep(s, new Regex(@"!audio_is_playing\((msc_gameOver|msc_endingTheme)\)"), "snd_done", m => "net_snd_done(" + m.Groups[1].Value + ")");
    if (isDraw)
        s = Rep(s, new Regex(@"\b(irandom_range|random_range|irandom|random|choose)\("), "draw_rng", m => "net_d" + m.Groups[1].Value + "(");

    // Files: the client keeps the host's saves/settings in netplay_client\
    s = Rep(s, reFile, "file_io", m => "net_" + m.Groups[1].Value + "(");

    // Keep obj_netplay alive through the game's freeze-frames
    s = Rep(s, new Regex(@"instance_deactivate_all\(([^()]*)\);"), "deactivate_all", m => "instance_deactivate_all(" + m.Groups[1].Value + "); instance_activate_object(obj_netplay);");

    // Raw keyboard events only exist on one PC: skip them in netplay
    if (reKeyEvent.IsMatch(name) && !keepKeyEvents.Contains(name))
    {
        Count("key_event_guard");
        s = "if (global.net_on)\n{\n    exit;\n}\n" + s;
    }

    // Per-file hooks
    if (name == "gml_Object_obj_settings_Create_0")
    {
        s = "if (!variable_global_exists(\"net_obj\") || !instance_exists(global.net_obj))\n{\n    instance_create_depth(0, 0, 0, obj_netplay);\n}\n" + s;
        s = Rep(s, new Regex(@"(?m)^unlocks = os_id;"), "os_id", m => "if (global.net_on)\n{\n    os_id = global.net_os_id;\n}\nunlocks = os_id;");
    }
    if (name == "gml_Object_obj_player_Step_0")
    {
        s = "global.net_mp = joyNum;\n" + s;
    }
    if (name == "gml_Object_obj_ziggylungLogo_new_Step_0")
    {
        s = "if (global.net_on)\n{\n    skipFMV = true;\n}\n" + s;
    }
    if (name == "gml_Object_obj_pauseMenu_Step_1")
    {
        // Key rebinding waits for a key on one PC only: in netplay finish it immediately with no change.
        s = "if (global.net_on)\n{\n    if (currentMenu == \"config\" && newInput == true && wait == false)\n    {\n        noJoy = false;\n        wait = true;\n        alarm[0] = 30;\n        newInput = false;\n    }\n    exit;\n}\n" + s;
    }

    if (s != src)
    {
        log.AppendLine(name);
        patched.Add((name, s));
    }
}

// Build id = fingerprint of everything this build adds or changes (plus the DLL). Two players who patch the same
// game version with the same mod version get the same id on any PC; the game refuses to connect different builds.
string build;
{
    var all = new StringBuilder();
    foreach (var (n, t) in runtime) all.Append(n).Append('\n').Append(t).Append('\n');
    foreach (var (n, t) in patched) all.Append(n).Append('\n').Append(t).Append('\n');
    byte[] bytes = Encoding.UTF8.GetBytes(all.ToString());
    string dll = Path.Combine(root, "bin", "netplay.dll");
    if (File.Exists(dll)) bytes = bytes.Concat(File.ReadAllBytes(dll)).ToArray();
    using var sha = System.Security.Cryptography.SHA256.Create();
    build = ModVersion + "-" + string.Concat(sha.ComputeHash(bytes).Take(6).Select(b => b.ToString("x2")));
}

// 1) Runtime script + obj_netplay (own group, so the patched code can reference obj_netplay).
{
    CodeImportGroup g = new(Data);
    foreach (var (n, t) in runtime) g.QueueReplace(n, t.Replace("__BUILD__", build));
    g.Import();
    var o = Data.GameObjects.ByName("obj_netplay");
    o.Persistent = true;
    o.Visible = true;
}
// 2) Patched game code.
{
    CodeImportGroup g2 = new(Data);
    foreach (var (n, t) in patched) g2.QueueReplace(n, t);
    g2.Import();
}
File.WriteAllText(Path.Combine(work, "patched_files.txt"), log.ToString());
Console.WriteLine("build " + build + ": patched files=" + patched.Count);
foreach (var kv in counts) Console.WriteLine("  " + kv.Key + " = " + kv.Value);
