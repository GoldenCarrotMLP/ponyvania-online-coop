// ---- Ponyvania lockstep netplay runtime (gml_GlobalScript_net) ----
// Buttons: 0 Up 1 Down 2 Left 3 Right 4 Jump 5 Attack 6 SubA 7 SubB 8 Special 9 ShiftL 10 ShiftR 11 Start
//          12 Escape 13 Shift 14 Space   (raw keys, shared by both players)
// Packet per frame: "I,frame,bits,mouseX,mouseY,mouseButtons,hour,audioDone"
// Host = slot 0 (player 1), client = slot 1 (player 2).
if (!variable_global_exists("net_init"))
{
    global.net_init = true;
    global.net_build = "__BUILD__";
    global.net_started = false;
    global.net_on = false;
    global.net_mirror = false;
    global.net_nofocus = false;
    global.net_delay_fixed = false;
    global.net_rtt = 0;
    global.net_frame = 0;
    global.net_delay = 3;
    global.net_local = 0;
    global.net_seed = 0;
    global.net_os_id = 0;
    global.net_hour = current_hour;
    global.net_aud = 3;
    global.net_mp = 0;
    global.net_desync = -1;
    global.net_status = "";
    global.net_waitms = 0;
    global.net_ring = 512;
    global.net_cur = array_create(2, 0);
    global.net_prev = array_create(2, 0);
    global.net_mask = array_create(2, 0);
    global.net_mx = array_create(2, -100000);
    global.net_my = array_create(2, -100000);
    global.net_mbc = array_create(2, 0);
    global.net_mbp = array_create(2, 0);
    global.net_hostkeys = array_create(12, -1);
    global.net_keys = array_create(24, -1);
    global.net_drng = 12345;
    global.net_lf = array_create(512, -1);
    global.net_lv = array_create(512, 0);
    global.net_lx = array_create(512, 0);
    global.net_ly = array_create(512, 0);
    global.net_lb = array_create(512, 0);
    global.net_lh = array_create(512, 0);
    global.net_la = array_create(512, 3);
    global.net_rf = array_create(512, -1);
    global.net_rv = array_create(512, 0);
    global.net_rx = array_create(512, 0);
    global.net_ry = array_create(512, 0);
    global.net_rb = array_create(512, 0);
    global.net_rh = array_create(512, 0);
    global.net_ra = array_create(512, 3);
    global.net_hmf = array_create(512, -1);
    global.net_hmv = array_create(512, 0);
    global.net_htf = array_create(512, -1);
    global.net_htv = array_create(512, 0);
}

// ---------------------------------------------------------------- keys / buttons
// Key code of button b in binding set slot. obj_settings is deactivated during the game's freeze-frames (item
// pickups, level-ups, the quit dialog), so the last known codes are cached; objects that copied the key arrays
// (like the quit dialog) are the fallback.
function net_keyarr(b, slot)
{
    var k = -1;
    var ci = b * 2 + slot;
    if (!instance_exists(obj_settings))
    {
        if (ci >= 0 && ci < 24 && global.net_keys[ci] != -1)
        {
            return global.net_keys[ci];
        }
        if (variable_instance_exists(id, "keyUp") && is_array(keyUp))
        {
            switch (b)
            {
                case 0: k = keyUp[slot]; break;
                case 1: k = keyDown[slot]; break;
                case 2: k = keyLeft[slot]; break;
                case 3: k = keyRight[slot]; break;
                case 4: k = keyJump[slot]; break;
                case 5: k = keyAttack[slot]; break;
                case 6: k = keySubA[slot]; break;
                case 7: k = keySubB[slot]; break;
                case 8: k = keySpecial[slot]; break;
                case 9: k = keyShiftL[slot]; break;
                case 10: k = keyShiftR[slot]; break;
                case 11: k = keyStart[slot]; break;
            }
        }
        return k;
    }
    if (instance_exists(obj_settings))
    {
        with (obj_settings)
        {
            switch (b)
            {
                case 0: k = keyUp[slot]; break;
                case 1: k = keyDown[slot]; break;
                case 2: k = keyLeft[slot]; break;
                case 3: k = keyRight[slot]; break;
                case 4: k = keyJump[slot]; break;
                case 5: k = keyAttack[slot]; break;
                case 6: k = keySubA[slot]; break;
                case 7: k = keySubB[slot]; break;
                case 8: k = keySpecial[slot]; break;
                case 9: k = keyShiftL[slot]; break;
                case 10: k = keyShiftR[slot]; break;
                case 11: k = keyStart[slot]; break;
            }
        }
        if (ci >= 0 && ci < 24)
        {
            global.net_keys[ci] = k;
        }
    }
    return k;
}

function net_raw(k, mode)
{
    switch (mode)
    {
        case 0: return keyboard_check(k);
        case 1: return keyboard_check_pressed(k);
        case 2: return keyboard_check_released(k);
        case 3: return keyboard_check_direct(k);
    }
    return false;
}

function net_bit(slot, b, mode)
{
    var m = global.net_mask[slot];
    var c = ((global.net_cur[slot] & ~m) >> b) & 1;
    var p = ((global.net_prev[slot] & ~m) >> b) & 1;
    switch (mode)
    {
        case 1: return c && !p;
        case 2: return !c && p;
    }
    return c;
}

// keyboard_check*(obj_settings.keyX[slot])  ->  net_btn(slot, b, mode)
function net_btn(slot, b, mode)
{
    if (!global.net_on)
    {
        return net_raw(net_keyarr(b, slot), mode);
    }
    if (slot != 0 && slot != 1)
    {
        return false;
    }
    return net_bit(slot, b, mode);
}

// keyboard_check*(<raw key>)
function net_key(k, mode)
{
    if (!global.net_on)
    {
        return net_raw(k, mode);
    }
    var b = -1;
    if (k == vk_escape) b = 12;
    else if (k == vk_shift) b = 13;
    else if (k == vk_space) b = 14;
    if (b < 0)
    {
        return false;
    }
    return net_bit(0, b, mode) || net_bit(1, b, mode);
}
function net_kc(k) { return net_key(k, 0); }
function net_kp(k) { return net_key(k, 1); }
function net_kr(k) { return net_key(k, 2); }
function net_kd(k) { return net_key(k, 3); }

// keyboard_key_press/release(obj_settings.keyX[slot]) inside game logic
function net_inject(slot, b, down)
{
    if (!global.net_on)
    {
        if (down)
        {
            keyboard_key_press(net_keyarr(b, slot));
        }
        else
        {
            keyboard_key_release(net_keyarr(b, slot));
        }
        return;
    }
    if (slot != 0 && slot != 1)
    {
        return;
    }
    var bit = 1 << b;
    if (down)
    {
        global.net_cur[slot] |= bit;
        global.net_prev[slot] &= ~bit;
        global.net_mask[slot] &= ~bit;
    }
    else
    {
        global.net_cur[slot] &= ~bit;
    }
}

function net_io_clear()
{
    io_clear();
    if (global.net_on)
    {
        global.net_mask[0] |= global.net_cur[0];
        global.net_mask[1] |= global.net_cur[1];
    }
}

// obj_settings.X_press[i] (local gamepad state written by joystick_support_new)
function net_padpress(v)
{
    if (global.net_on)
    {
        return false;
    }
    return v;
}

function net_ctype(v)
{
    if (global.net_on)
    {
        return 0;
    }
    return v;
}

// Host's player-1 key codes, for text that names keys ("Press X").
function net_hostkey(b)
{
    if (global.net_on && global.net_hostkeys[b] >= 0)
    {
        return global.net_hostkeys[b];
    }
    return net_keyarr(b, 0);
}

function net_focus()
{
    if (global.net_on)
    {
        return true;
    }
    return window_has_focus();
}

function net_joy_exists(j)
{
    if (global.net_on)
    {
        return true;
    }
    return joystick_exists(j);
}

function net_pad_connected(j)
{
    if (global.net_on)
    {
        return true;
    }
    return gamepad_is_connected(j);
}

function net_randomize()
{
    if (global.net_on)
    {
        random_set_seed(global.net_seed);
    }
    else
    {
        randomize();
    }
}

function net_hour()
{
    if (global.net_on)
    {
        return global.net_hour;
    }
    return current_hour;
}

function net_fps()
{
    if (global.net_on)
    {
        return room_speed;
    }
    return fps;
}

// Fixed timestep in netplay (delta_time is wall-clock and differs per PC).
function net_dt()
{
    if (global.net_on)
    {
        return 1000000 / room_speed;
    }
    return delta_time;
}

// !audio_is_playing(snd) for sounds that gate game logic: true only when finished on BOTH PCs.
function net_snd_done(snd)
{
    if (!global.net_on)
    {
        return !audio_is_playing(snd);
    }
    var i = -1;
    if (snd == msc_gameOver) i = 0;
    else if (snd == msc_endingTheme) i = 1;
    if (i < 0)
    {
        return !audio_is_playing(snd);
    }
    return (global.net_aud >> i) & 1;
}

// ---------------------------------------------------------------- mouse
// _p = player context (uses the player slot set at the top of obj_player Step), _m = menus (no mouse in netplay)
function net_mx_p()
{
    if (!global.net_on) return mouse_x;
    return global.net_mx[global.net_mp];
}
function net_my_p()
{
    if (!global.net_on) return mouse_y;
    return global.net_my[global.net_mp];
}
function net_mouse_raw(btn, mode)
{
    switch (mode)
    {
        case 1: return mouse_check_button_pressed(btn);
        case 2: return mouse_check_button_released(btn);
    }
    return mouse_check_button(btn);
}
function net_mb_p(btn, mode)
{
    if (!global.net_on)
    {
        return net_mouse_raw(btn, mode);
    }
    var s = global.net_mp;
    var c = global.net_mbc[s];
    var p = global.net_mbp[s];
    if (btn == mb_any)
    {
        c = (c != 0);
        p = (p != 0);
    }
    else if (btn == mb_none)
    {
        c = (c == 0);
        p = (p == 0);
    }
    else
    {
        var bit = 0;
        if (btn == mb_right) bit = 1;
        else if (btn == mb_middle) bit = 2;
        c = (c >> bit) & 1;
        p = (p >> bit) & 1;
    }
    switch (mode)
    {
        case 1: return c && !p;
        case 2: return !c && p;
    }
    return c;
}
function net_mx_m()
{
    if (!global.net_on) return mouse_x;
    return -100000;
}
function net_my_m()
{
    if (!global.net_on) return mouse_y;
    return -100000;
}
function net_mb_m(btn, mode)
{
    if (!global.net_on) return net_mouse_raw(btn, mode);
    return false;
}
function net_wheel_m(dir)
{
    if (!global.net_on)
    {
        if (dir == 0) return mouse_wheel_up();
        return mouse_wheel_down();
    }
    return false;
}

// ---------------------------------------------------------------- draw-event RNG (kept apart from game RNG)
function net_d01()
{
    global.net_drng = (global.net_drng * 48271) mod 2147483647;
    return global.net_drng / 2147483647;
}
function net_drandom(n)
{
    if (!global.net_on) return random(n);
    return net_d01() * n;
}
function net_dirandom(n)
{
    if (!global.net_on) return irandom(n);
    return floor(net_d01() * (floor(n) + 1));
}
function net_drandom_range(a, b)
{
    if (!global.net_on) return random_range(a, b);
    return a + net_d01() * (b - a);
}
function net_dirandom_range(a, b)
{
    if (!global.net_on) return irandom_range(a, b);
    var lo = floor(min(a, b));
    var hi = floor(max(a, b));
    return lo + floor(net_d01() * (hi - lo + 1));
}
function net_dchoose()
{
    if (argument_count <= 0) return 0;
    if (!global.net_on) return argument[irandom(argument_count - 1)];
    return argument[floor(net_d01() * argument_count)];
}

// ---------------------------------------------------------------- client file mirror
function net_is_save_name(n)
{
    var l = string_lower(n);
    return (string_pos("settings.ini", l) == 1 || string_pos("savedata.ini", l) == 1 || string_pos("ponysavefile", l) == 1 || string_pos("saveponyfile", l) == 1);
}

// On the client, save/settings files live in netplay_client\ (a copy of the host's).
function net_path(p)
{
    if (!global.net_mirror)
    {
        return p;
    }
    var pre = "";
    var name = p;
    var wd = working_directory;
    if (wd != "" && string_pos(wd, name) == 1)
    {
        pre = wd;
        name = string_delete(name, 1, string_length(wd));
    }
    while (string_length(name) > 0 && (string_char_at(name, 1) == "\\" || string_char_at(name, 1) == "/"))
    {
        name = string_delete(name, 1, 1);
    }
    if (!net_is_save_name(name))
    {
        return p;
    }
    return pre + "netplay_client_" + name;
}
function net_file_exists(p) { return file_exists(net_path(p)); }
function net_ini_open(p) { return ini_open(net_path(p)); }
function net_file_delete(p) { return file_delete(net_path(p)); }
function net_ds_map_secure_load(p) { return ds_map_secure_load(net_path(p)); }
function net_ds_map_secure_save(m, p) { return ds_map_secure_save(m, net_path(p)); }
function net_buffer_load(p) { return buffer_load(net_path(p)); }
function net_buffer_save(b, p) { return buffer_save(b, net_path(p)); }
function net_file_rename(a, b) { return file_rename(net_path(a), net_path(b)); }
function net_file_bin_open(p, m) { return file_bin_open(net_path(p), m); }

// ---------------------------------------------------------------- sync
function net_sample()
{
    if (!global.net_nofocus && !window_has_focus())
    {
        return 0;
    }
    var bits = 0;
    for (var b = 0; b < 12; b++)
    {
        for (var s = 0; s < 2; s++)
        {
            var k = net_keyarr(b, s);
            if (k > 0 && keyboard_check(k))
            {
                bits |= (1 << b);
            }
        }
    }
    if (keyboard_check(vk_escape)) bits |= (1 << 12);
    if (keyboard_check(vk_shift)) bits |= (1 << 13);
    if (keyboard_check(vk_space)) bits |= (1 << 14);
    return bits;
}

function net_hash()
{
    global.net_h = instance_count;
    with (all)
    {
        global.net_h = (global.net_h * 31 + floor(real(x) * 16) + floor(real(y) * 16) * 7 + real(object_index)) mod 2147483647;
    }
    return (global.net_h * 31 + real(room)) mod 2147483647;
}

function net_log(s)
{
    if (variable_global_exists("np_log"))
    {
        external_call(global.np_log, s);
    }
}

function net_fail(why)
{
    net_log("FAIL: " + why);
    global.net_on = false;
    global.net_status = "NETPLAY: " + why + " (now offline)";
    external_call(global.np_close);
}

function net_desync_check(f, mine, theirs)
{
    if (mine != theirs && global.net_desync < 0)
    {
        global.net_desync = f;
        net_log("DESYNC at frame " + string(f) + " mine=" + string(mine) + " theirs=" + string(theirs) + " room=" + room_get_name(room) + " inst=" + string(instance_count));
    }
}

function net_handle(msg)
{
    var parts = string_split(msg, ",");
    var t = parts[0];
    var R = global.net_ring;
    if (t == "I")
    {
        var f = real(parts[1]);
        var i = f mod R;
        global.net_rf[i] = f;
        global.net_rv[i] = real(parts[2]);
        global.net_rx[i] = real(parts[3]);
        global.net_ry[i] = real(parts[4]);
        global.net_rb[i] = real(parts[5]);
        global.net_rh[i] = real(parts[6]);
        global.net_ra[i] = real(parts[7]);
    }
    else if (t == "H")
    {
        var hf = real(parts[1]);
        var theirs = real(parts[2]);
        var j = (hf div 60) mod R;
        if (global.net_hmf[j] == hf)
        {
            net_desync_check(hf, global.net_hmv[j], theirs);
            global.net_hmf[j] = -1;
        }
        else
        {
            global.net_htf[j] = hf;
            global.net_htv[j] = theirs;
        }
    }
    else if (t == "Q")
    {
        net_fail("peer quit");
    }
}

// Called once per frame from obj_netplay Begin Step. Blocks until the peer's input for this frame arrives.
function net_sync()
{
    if (!global.net_on)
    {
        return;
    }
    var R = global.net_ring;
    var f = global.net_frame;
    var tf = f + global.net_delay;
    var li = tf mod R;
    var bits = net_sample();
    var mb = 0;
    var mx = -100000;
    var my = -100000;
    if (global.net_nofocus || window_has_focus())
    {
        mx = floor(mouse_x);
        my = floor(mouse_y);
        if (mouse_check_button(mb_left)) mb |= 1;
        if (mouse_check_button(mb_right)) mb |= 2;
        if (mouse_check_button(mb_middle)) mb |= 4;
    }
    var aud = 0;
    if (!audio_is_playing(msc_gameOver)) aud |= 1;
    if (!audio_is_playing(msc_endingTheme)) aud |= 2;
    var hr = current_hour;
    global.net_lf[li] = tf;
    global.net_lv[li] = bits;
    global.net_lx[li] = mx;
    global.net_ly[li] = my;
    global.net_lb[li] = mb;
    global.net_lh[li] = hr;
    global.net_la[li] = aud;
    external_call(global.np_send, "I," + string(tf) + "," + string(bits) + "," + string(mx) + "," + string(my) + "," + string(mb) + "," + string(hr) + "," + string(aud));
    if (f mod 60 == 0)
    {
        var h = net_hash();
        var j = (f div 60) mod R;
        if (global.net_htf[j] == f)
        {
            net_desync_check(f, h, global.net_htv[j]);
            global.net_htf[j] = -1;
        }
        else
        {
            global.net_hmf[j] = f;
            global.net_hmv[j] = h;
        }
        external_call(global.np_send, "H," + string(f) + "," + string(h));
        if (f mod 600 == 0)
        {
            net_log("frame " + string(f) + " hash " + string(h) + " room " + room_get_name(room) + " inst " + string(instance_count));
        }
    }
    var i = f mod R;
    var t0 = external_call(global.np_ticks);
    while (global.net_rf[i] != f)
    {
        var m = external_call(global.np_recv, 20000);
        if (m == "")
        {
            if (external_call(global.np_error) == 1)
            {
                net_fail("peer timed out");
            }
            else
            {
                net_fail("peer disconnected");
            }
            return;
        }
        net_handle(m);
        if (!global.net_on)
        {
            return;
        }
    }
    global.net_waitms = external_call(global.np_ticks) - t0;
    if (global.net_lf[i] != f)
    {
        net_fail("local input missing for frame " + string(f));
        return;
    }
    var me = global.net_local;
    var you = 1 - me;
    global.net_prev[0] = global.net_cur[0];
    global.net_prev[1] = global.net_cur[1];
    global.net_cur[me] = global.net_lv[i];
    global.net_cur[you] = global.net_rv[i];
    global.net_mask[0] &= global.net_cur[0];
    global.net_mask[1] &= global.net_cur[1];
    global.net_mbp[0] = global.net_mbc[0];
    global.net_mbp[1] = global.net_mbc[1];
    global.net_mx[me] = global.net_lx[i];
    global.net_my[me] = global.net_ly[i];
    global.net_mbc[me] = global.net_lb[i];
    global.net_mx[you] = global.net_rx[i];
    global.net_my[you] = global.net_ry[i];
    global.net_mbc[you] = global.net_rb[i];
    if (me == 0)
    {
        global.net_hour = global.net_lh[i];
    }
    else
    {
        global.net_hour = global.net_rh[i];
    }
    global.net_aud = global.net_la[i] & global.net_ra[i];
    global.net_frame = f + 1;
}

// ---------------------------------------------------------------- setup
function net_bind()
{
    var d = program_directory + "netplay.dll";   // absolute path: only the copy next to the game is loaded
    global.np_log_open = external_define(d, "np_log_open", dll_cdecl, ty_real, 1, ty_string);
    global.np_log = external_define(d, "np_log", dll_cdecl, ty_real, 1, ty_string);
    global.np_error = external_define(d, "np_error", dll_cdecl, ty_real, 0);
    global.np_close = external_define(d, "np_close", dll_cdecl, ty_real, 0);
    global.np_listen = external_define(d, "np_listen", dll_cdecl, ty_real, 1, ty_real);
    global.np_accept = external_define(d, "np_accept", dll_cdecl, ty_real, 1, ty_real);
    global.np_connect = external_define(d, "np_connect", dll_cdecl, ty_real, 3, ty_string, ty_real, ty_real);
    global.np_send = external_define(d, "np_send", dll_cdecl, ty_real, 1, ty_string);
    global.np_recv = external_define(d, "np_recv", dll_cdecl, ty_string, 1, ty_real);
    global.np_poll = external_define(d, "np_poll", dll_cdecl, ty_real, 0);
    global.np_ticks = external_define(d, "np_ticks", dll_cdecl, ty_real, 0);
    global.np_caption = external_define(d, "np_caption", dll_cdecl, ty_real, 1, ty_string);
    global.np_local_ips = external_define(d, "np_local_ips", dll_cdecl, ty_string, 0);
    global.np_screen = external_define(d, "np_screen", dll_cdecl, ty_real, 1, ty_string);
}

// Same algorithm as obj_settings Create (machine-specific id that keys the unlock flags).
function net_compute_os_id()
{
    var oid = 0;
    var m = os_get_info();
    if (m != -1)
    {
        var k = ds_map_find_first(m);
        var v = ds_map_find_value(m, k);
        var dg = string_digits(string_copy(string(v), 0, 8));
        if (dg != "")
        {
            oid = real(dg);
        }
        ds_map_destroy(m);
    }
    if (oid <= 0)
    {
        oid = 123456;
    }
    return oid;
}

// Every save slot the host has (ponySaveFile<N> / savePonyFile<N>, any N) plus saveData.ini.
function net_save_names()
{
    var a = [];
    var masks = ["ponySaveFile", "savePonyFile"];
    for (var m = 0; m < array_length(masks); m++)
    {
        var f = file_find_first(masks[m] + "*", 0);
        while (f != "")
        {
            var rest = string_delete(f, 1, string_length(masks[m]));
            if (rest != "" && string_digits(rest) == rest)
            {
                array_push(a, f);
            }
            f = file_find_next();
        }
        file_find_close();
    }
    array_push(a, "saveData.ini");
    return a;
}

// Gameplay-relevant settings.ini keys the client takes from the host.
function net_setting_keys()
{
    return ["inputTiming", "commandType", "language", "skipIntro", "skipIntroOnce", "unlocks", "musicVolume", "soundVolume"];
}

function net_host_send_setup(seed)
{
    external_call(global.np_send, "S," + global.net_build + "," + string(seed) + "," + string(global.net_delay) + "," + string(global.net_os_id) + "," + string(current_hour));
    ini_open("settings.ini");
    var keys = net_setting_keys();
    for (var i = 0; i < array_length(keys); i++)
    {
        if (ini_key_exists("Settings", keys[i]))
        {
            external_call(global.np_send, "C," + keys[i] + "," + ini_read_string("Settings", keys[i], ""));
        }
    }
    var kn = ["p1KeyUp", "p1KeyDown", "p1KeyLeft", "p1KeyRight", "p1KeyJump", "p1KeyAttack", "p1KeySubA", "p1KeySubB", "p1KeySpecial", "p1KeyShiftL", "p1KeyShiftR", "p1KeyStart"];
    var kd = [38, 40, 37, 39, 88, 90, 67, 86, 32, 83, 68, 13];
    for (var b = 0; b < 12; b++)
    {
        external_call(global.np_send, "K," + string(b) + "," + string(ini_read_real("Keyboard", kn[b], kd[b])));
    }
    ini_close();
    var names = net_save_names();
    var sent = 0;
    for (var n = 0; n < array_length(names); n++)
    {
        if (file_exists(names[n]))
        {
            if (string_pos("ponySaveFile", names[n]) == 1)
            {
                // ds_map_secure_save files may be tied to the PC that wrote them: send the decoded map instead.
                var mp = ds_map_secure_load(names[n]);
                if (mp >= 0 && ds_exists(mp, ds_type_map))
                {
                    external_call(global.np_send, "M," + names[n] + "," + ds_map_write(mp));
                    ds_map_destroy(mp);
                    sent++;
                }
            }
            else
            {
                var buf = buffer_load(names[n]);
                if (buf >= 0)
                {
                    external_call(global.np_send, "F," + names[n] + "," + buffer_base64_encode(buf, 0, buffer_get_size(buf)));
                    buffer_delete(buf);
                    sent++;
                }
            }
        }
    }
    external_call(global.np_send, "E");
    net_log("sent setup: " + string(sent) + " files");
}

// Returns "" on success or an error message.
// The canonical save-file name for a name sent by the host, or "" when it is not a save file this mod mirrors.
// Only "saveData.ini", "ponySaveFile<digits>" and "savePonyFile<digits>" are accepted: never a path.
function net_safe_save_name(n)
{
    if (n == "saveData.ini")
    {
        return n;
    }
    var pre = ["ponySaveFile", "savePonyFile"];
    for (var i = 0; i < array_length(pre); i++)
    {
        var len = string_length(pre[i]);
        if (string_copy(n, 1, len) == pre[i])
        {
            var rest = string_delete(n, 1, len);
            if (rest != "" && string_length(rest) <= 4 && string_digits(rest) == rest)
            {
                return pre[i] + rest;
            }
        }
    }
    return "";
}

function net_is_number(t)
{
    return (t != "" && string_length(t) <= 9 && string_digits(t) == t);
}

function net_clear_mirror()
{
    var old = [];
    var of = file_find_first("netplay_client_*", 0);
    while (of != "")
    {
        array_push(old, of);
        of = file_find_next();
    }
    file_find_close();
    for (var n = 0; n < array_length(old); n++)
    {
        file_delete(old[n]);
    }
}

// Returns "" on success or an error message. Everything the host sends is checked before it is used.
function net_client_recv_setup()
{
    var m = external_call(global.np_recv, 30000);
    while (string_char_at(m, 1) == "P")
    {
        external_call(global.np_send, "p" + string_delete(m, 1, 1));
        m = external_call(global.np_recv, 30000);
    }
    var p = string_split(m, ",");
    if (array_length(p) < 6 || p[0] != "S")
    {
        return "bad handshake";
    }
    if (p[1] != global.net_build)
    {
        return "different netplay builds (host " + p[1] + ", you " + global.net_build + ")";
    }
    if (!net_is_number(p[2]) || !net_is_number(p[3]) || !net_is_number(p[4]) || !net_is_number(p[5]))
    {
        return "bad handshake";
    }
    global.net_seed = real(p[2]);
    global.net_delay = clamp(real(p[3]), 1, 30);
    global.net_os_id = real(p[4]);
    global.net_hour = real(p[5]) mod 24;
    // Remove every mirror file from the previous session (the host may have fewer saves now).
    net_clear_mirror();
    // Start from this PC's own settings (key bindings, window), then apply the host's gameplay values.
    if (file_exists("settings.ini"))
    {
        var own = buffer_load("settings.ini");
        if (own >= 0)
        {
            buffer_save(own, "netplay_client_settings.ini");
            buffer_delete(own);
        }
    }
    var keys = net_setting_keys();
    var files = 0;
    var err = "";
    ini_open("netplay_client_settings.ini");
    // A key the host does not have must not keep this PC's value: both games then use the game's default.
    for (var k = 0; k < array_length(keys); k++)
    {
        ini_key_delete("Settings", keys[k]);
    }
    while (err == "")
    {
        var msg = external_call(global.np_recv, 30000);
        if (msg == "")
        {
            err = "setup interrupted";
            break;
        }
        var t = string_char_at(msg, 1);
        if (t == "E")
        {
            break;
        }
        var c1 = string_pos(",", msg);
        var rest = string_delete(msg, 1, c1);
        var c2 = string_pos(",", rest);
        if (c1 != 2 || c2 < 2)
        {
            err = "bad handshake";
            break;
        }
        var a = string_copy(rest, 1, c2 - 1);
        var v = string_delete(rest, 1, c2);
        if (t == "C")
        {
            var known = false;
            for (var q = 0; q < array_length(keys); q++)
            {
                if (keys[q] == a) known = true;
            }
            if (!known || string_pos(chr(10), v) > 0 || string_pos(chr(13), v) > 0)
            {
                err = "bad handshake";
                break;
            }
            ini_write_string("Settings", a, v);
        }
        else if (t == "K")
        {
            if (!net_is_number(a) || !net_is_number(v) || real(a) >= 12 || real(v) >= 256)
            {
                err = "bad handshake";
                break;
            }
            global.net_hostkeys[real(a)] = real(v);
        }
        else if (t == "M" || t == "F")
        {
            var name = net_safe_save_name(a);
            var secure = (string_copy(name, 1, 12) == "ponySaveFile");
            if (name == "" || (t == "M") != secure)
            {
                err = "bad handshake";
                break;
            }
            if (t == "M")
            {
                var mp2 = ds_map_create();
                ds_map_read(mp2, v);
                if (ds_map_size(mp2) == 0)
                {
                    ds_map_destroy(mp2);
                    err = "bad handshake";
                    break;
                }
                ds_map_secure_save(mp2, "netplay_client_" + name);
                ds_map_destroy(mp2);
            }
            else
            {
                var buf = buffer_base64_decode(v);
                if (buf < 0)
                {
                    err = "bad handshake";
                    break;
                }
                buffer_save(buf, "netplay_client_" + name);
                buffer_delete(buf);
            }
            files++;
        }
        else
        {
            err = "bad handshake";
            break;
        }
    }
    ini_close();
    if (err != "")
    {
        net_clear_mirror();
        return err;
    }
    net_log("received setup: " + string(files) + " files");
    return "";
}

// Called from obj_netplay Create. Reads -nphost <port> or -npjoin <ip:port> [-npdelay n].
function net_start()
{
    var mode = "";
    var host = "";
    var port = 7777;
    var bad = "";
    for (var i = 0; i < parameter_count(); i++)
    {
        var p = parameter_string(i);
        if (p == "-nphost")
        {
            mode = "host";
            var hp = "";
            if (i + 1 < parameter_count()) hp = parameter_string(i + 1);
            if (hp == "") bad = "-nphost needs a port number";
            else if (!net_is_number(hp)) bad = "the port must be a number";
            else port = real(hp);
        }
        else if (p == "-npjoin" && i + 1 >= parameter_count())
        {
            mode = "join";
            bad = "-npjoin needs the host's address";
        }
        else if (p == "-npjoin")
        {
            mode = "join";
            var a = string_split(parameter_string(i + 1), ":");
            if (array_length(a) > 2)
            {
                bad = "IPv6 addresses are not supported, use the host's IPv4 address";
            }
            else
            {
                host = a[0];
                if (array_length(a) == 2)
                {
                    if (!net_is_number(a[1])) bad = "the port must be a number";
                    else port = real(a[1]);
                }
                if (host == "") bad = "no host address was given";
            }
        }
        else if (p == "-npnofocus")
        {
            global.net_nofocus = true;
        }
        else if (p == "-npdelay" && i + 1 < parameter_count())
        {
            var d = parameter_string(i + 1);
            if (net_is_number(d))
            {
                global.net_delay = clamp(real(d), 1, 30);
                global.net_delay_fixed = true;
            }
        }
    }
    if (mode == "")
    {
        return;
    }
    if (bad == "" && (port < 1 || port > 65535)) bad = "the port must be between 1 and 65535";
    if (bad != "")
    {
        global.net_status = "NETPLAY: " + bad + " (playing offline)";
        return;
    }
    net_bind();
    // Log into the save folder: the game folder is often not writable (Program Files).
    if (!external_call(global.np_log_open, game_save_id + "netplay_" + mode + ".log"))
    {
        external_call(global.np_log_open, program_directory + "netplay_" + mode + ".log");
    }
    net_log("build " + global.net_build);
    if (mode == "host")
    {
        global.net_local = 0;
        if (!external_call(global.np_listen, port))
        {
            global.net_status = "NETPLAY: could not listen on port " + string(port);
            return;
        }
        var ips = external_call(global.np_local_ips);   // shown on the waiting screen, never logged
        var ok = false;
        var cancel = 0;
        for (var j = 0; j < 600 && !ok; j++)
        {
            external_call(global.np_caption, "Ponyvania ONLINE - waiting for player 2 on port " + string(port));
            external_call(global.np_screen, "ONLINE CO-OP: waiting for player 2...||Port " + string(port) + "||Your friend joins with one of this PC's addresses:|" + ips + "||Over the internet: use your public IP|and forward TCP port " + string(port) + " on your router.||" + string(600 - j) + " seconds left  (Esc: cancel)");
            var r = external_call(global.np_accept, 1000);
            if (r < 0)
            {
                cancel = -r;
                break;
            }
            ok = (r == 1);
        }
        if (cancel != 0)
        {
            external_call(global.np_caption, "");
            external_call(global.np_close);
            if (cancel == 2)
            {
                game_end();
                return;
            }
            global.net_status = "NETPLAY: hosting cancelled";
            return;
        }
        if (!ok)
        {
            global.net_status = "NETPLAY: nobody joined";
            external_call(global.np_caption, "");
            external_call(global.np_close);
            return;
        }
        external_call(global.np_caption, "Ponyvania ONLINE - player 2 joined, syncing...");
        external_call(global.np_screen, "Player 2 joined!||Syncing...");
        var worst = 0;
        for (var q = 0; q < 6; q++)
        {
            var t0 = external_call(global.np_ticks);
            external_call(global.np_send, "P," + string(q));
            var e = external_call(global.np_recv, 5000);
            if (e == "")
            {
                global.net_status = "NETPLAY: player 2 stopped answering";
                external_call(global.np_caption, "");
                external_call(global.np_close);
                return;
            }
            if (q > 0)
            {
                worst = max(worst, external_call(global.np_ticks) - t0);
            }
        }
        global.net_rtt = worst;
        if (!global.net_delay_fixed)
        {
            global.net_delay = clamp(ceil((worst / 2 + 8) / (1000 / 60)) + 1, 2, 12);
        }
        net_log("ping " + string(worst) + " ms -> input delay " + string(global.net_delay) + " frames");
        global.net_seed = floor(external_call(global.np_ticks)) mod 1000000;
        global.net_os_id = net_compute_os_id();
        global.net_hour = current_hour;
        net_host_send_setup(global.net_seed);
    }
    else
    {
        global.net_local = 1;
        external_call(global.np_caption, "Ponyvania ONLINE - connecting to " + host + ":" + string(port) + " ...");
        external_call(global.np_screen, "ONLINE CO-OP||Connecting to " + host + ":" + string(port) + " ...||(gives up after 30 seconds, Esc: cancel)");
        var cr = external_call(global.np_connect, host, port, 30000);
        if (cr != 1)
        {
            external_call(global.np_caption, "");
            if (cr == -2)
            {
                game_end();
                return;
            }
            if (cr == -1) global.net_status = "NETPLAY: joining cancelled";
            else global.net_status = "NETPLAY: could not reach " + host + ":" + string(port);
            return;
        }
        external_call(global.np_caption, "Ponyvania ONLINE - connected, receiving the host's save...");
        external_call(global.np_screen, "Connected!||Receiving the host's save...");
        var err = net_client_recv_setup();
        if (err != "")
        {
            global.net_status = "NETPLAY: " + err;
            external_call(global.np_caption, "");
            net_log("setup failed: " + err);
            external_call(global.np_close);
            return;
        }
        global.net_mirror = true;
    }
    var R = global.net_ring;
    for (var k = 0; k < global.net_delay; k++)
    {
        global.net_lf[k mod R] = k;
        global.net_lv[k mod R] = 0;
        global.net_lx[k mod R] = -100000;
        global.net_ly[k mod R] = -100000;
        global.net_lb[k mod R] = 0;
        global.net_lh[k mod R] = global.net_hour;
        global.net_la[k mod R] = 3;
        global.net_rf[k mod R] = k;
        global.net_rv[k mod R] = 0;
        global.net_rx[k mod R] = -100000;
        global.net_ry[k mod R] = -100000;
        global.net_rb[k mod R] = 0;
        global.net_rh[k mod R] = global.net_hour;
        global.net_ra[k mod R] = 3;
    }
    random_set_seed(global.net_seed);
    global.net_drng = (global.net_seed mod 2147483646) + 1;
    global.net_on = true;
    global.net_frame = 0;
    global.net_status = "";
    external_call(global.np_caption, "Ponyvania: Order of Equestria - ONLINE as Player " + string(global.net_local + 1));
    net_log("started as " + mode + " seed=" + string(global.net_seed) + " delay=" + string(global.net_delay));
}
