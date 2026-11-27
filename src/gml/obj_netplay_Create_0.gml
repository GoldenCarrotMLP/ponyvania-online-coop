persistent = true;
global.net_obj = id;
if (!global.net_started)
{
    global.net_started = true;
    net_start();
}
