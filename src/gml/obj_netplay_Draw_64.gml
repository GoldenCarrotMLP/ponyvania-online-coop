if (global.net_on || global.net_status != "")
{
    var oh = draw_get_halign();
    var ov = draw_get_valign();
    var oc = draw_get_color();
    var oa = draw_get_alpha();
    draw_set_halign(fa_left);
    draw_set_valign(fa_top);
    draw_set_alpha(1);
    var s = global.net_status;
    if (global.net_on)
    {
        s = "NET P" + string(global.net_local + 1) + " f" + string(global.net_frame) + " d" + string(global.net_delay) + " w" + string(global.net_waitms) + "ms";
        if (global.net_desync >= 0)
        {
            s += "  DESYNC @" + string(global.net_desync);
        }
    }
    draw_set_color(c_black);
    draw_text(3, 3, s);
    if (global.net_desync >= 0)
    {
        draw_set_color(c_red);
    }
    else
    {
        draw_set_color(c_yellow);
    }
    draw_text(2, 2, s);
    draw_set_halign(oh);
    draw_set_valign(ov);
    draw_set_color(oc);
    draw_set_alpha(oa);
}
