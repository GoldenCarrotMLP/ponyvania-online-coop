// netplay.dll - minimal blocking TCP message channel for GameMaker (external_call).
// All functions use GameMaker's external ABI: double / char* args, double / char* returns (cdecl).
// Messages are framed as uint32 little-endian length + bytes.
#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <stdarg.h>

#define EXPORT __declspec(dllexport)

static SOCKET g_listen = INVALID_SOCKET;
static SOCKET g_sock = INVALID_SOCKET;
static int g_wsa = 0;
static int g_err = 0;            // 0 ok, 1 timeout, 2 disconnected/error
static char *g_rbuf = NULL;      // receive accumulation buffer
static size_t g_rlen = 0, g_rcap = 0;
static char *g_msg = NULL;       // last returned message (owned)
static FILE *g_log = NULL;

static void logf_(const char *fmt, ...) {
    if (!g_log) return;
    SYSTEMTIME t; GetLocalTime(&t);
    fprintf(g_log, "%02d:%02d:%02d.%03d ", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds);
    va_list a; va_start(a, fmt); vfprintf(g_log, fmt, a); va_end(a);
    fputc('\n', g_log); fflush(g_log);
}

static int wsa_init(void) {
    if (g_wsa) return 1;
    WSADATA d;
    if (WSAStartup(MAKEWORD(2, 2), &d) != 0) return 0;
    g_wsa = 1; return 1;
}

// Logs say what kind of address connected, never the address (players may share logs in bug reports).
static const char *addr_kind(const struct in_addr *a) {
    unsigned long ip = ntohl(a->s_addr);
    if ((ip >> 24) == 127) return "loopback";
    if ((ip >> 24) == 10 || (ip >> 20) == 0xAC1 || (ip >> 16) == 0xC0A8 || (ip >> 16) == 0xA9FE) return "LAN";
    return "internet";
}

static void tune(SOCKET s) {
    int one = 1;
    setsockopt(s, IPPROTO_TCP, TCP_NODELAY, (const char *)&one, sizeof one);
}

// GameMaker passes UTF-8 strings: convert them for the wide Windows APIs (user names, paths and text may be non-ASCII).
static wchar_t *wide(const char *s) {
    if (!s) s = "";
    int n = MultiByteToWideChar(CP_UTF8, 0, s, -1, NULL, 0);
    if (n <= 0) n = 1;
    wchar_t *w = (wchar_t *)malloc(sizeof(wchar_t) * n);
    if (!w) return NULL;
    if (!MultiByteToWideChar(CP_UTF8, 0, s, -1, w, n)) w[0] = 0;
    return w;
}

// Keep Windows from marking the game "Not Responding" during long waits (no dispatch, just a peek).
static DWORD g_lastpeek = 0;
static void keep_alive(void) {
    DWORD now = GetTickCount();
    if (now - g_lastpeek < 200) return;
    g_lastpeek = now;
    MSG m; PeekMessageA(&m, NULL, 0, 0, PM_NOREMOVE);
}

static HWND g_win = NULL;
static wchar_t g_caption[512] = { 0 };
static int g_caption_saved = 0;
static BOOL CALLBACK find_win(HWND h, LPARAM lp) {
    DWORD pid = 0; GetWindowThreadProcessId(h, &pid);
    char cls[64] = { 0 }; GetClassNameA(h, cls, sizeof cls);
    if (pid == GetCurrentProcessId() && strcmp(cls, "YYGameMakerYY") == 0) { g_win = h; return FALSE; }
    (void)lp; return TRUE;
}
static HWND game_window(void) {
    if (!g_win || !IsWindow(g_win)) { g_win = NULL; EnumWindows(find_win, 0); }
    return g_win;
}

// While the game waits to host or join: Esc (window focused) cancels; the close button or Alt+F4 asks to quit.
// Returns 0 = keep waiting, 1 = cancel, 2 = quit.
static int user_cancel(void) {
    HWND h = game_window();
    if (!h) return 0;
    MSG m;
    while (PeekMessageW(&m, h, WM_NCLBUTTONDOWN, WM_NCLBUTTONDOWN, PM_REMOVE))
        if (m.wParam == HTCLOSE) return 2;
    if (GetForegroundWindow() == h) {
        if (GetAsyncKeyState(VK_ESCAPE) & 0x8000) return 1;
        if ((GetAsyncKeyState(VK_MENU) & 0x8000) && (GetAsyncKeyState(VK_F4) & 0x8000)) return 2;
    }
    return 0;
}

// Set the game window title; "" restores the original title.
EXPORT double np_caption(const char *text) {
    HWND h = game_window();
    if (!h) return 0;
    if (!g_caption_saved) { GetWindowTextW(h, g_caption, sizeof g_caption / sizeof g_caption[0]); g_caption_saved = 1; }
    if (text && *text) {
        wchar_t *w = wide(text);
        if (w) { SetWindowTextW(h, w); free(w); }
    } else {
        SetWindowTextW(h, g_caption);
    }
    return 1;
}

// Paint a simple status screen on the game window (used before the game draws its first frame).
// Lines are separated by "|". Shows the window if GameMaker has not shown it yet.
EXPORT double np_screen(const char *text) {
    HWND h = game_window();
    if (!h) return 0;
    if (!IsWindowVisible(h)) ShowWindow(h, SW_SHOWNORMAL);
    char buf[2048];
    snprintf(buf, sizeof buf, "%s", text ? text : "");
    for (char *c = buf; *c; c++) if (*c == 0x7C) *c = 10;
    wchar_t *wbuf = wide(buf);
    if (!wbuf) return 0;
    HDC dc = GetDC(h);
    if (!dc) { free(wbuf); return 0; }
    RECT r; GetClientRect(h, &r);
    HBRUSH b = CreateSolidBrush(RGB(20, 10, 30));
    FillRect(dc, &r, b); DeleteObject(b);
    HFONT f = CreateFontA(-20, 0, 0, 0, FW_BOLD, 0, 0, 0, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH, "Segoe UI");
    HGDIOBJ old = SelectObject(dc, f);
    SetBkMode(dc, TRANSPARENT);
    SetTextColor(dc, RGB(255, 214, 120));
    RECT m = r; m.left += 16; m.right -= 16;
    RECT calc = m;
    DrawTextW(dc, wbuf, -1, &calc, DT_CENTER | DT_WORDBREAK | DT_CALCRECT);
    int hgt = calc.bottom - calc.top;
    m.top = r.top + ((r.bottom - r.top) - hgt) / 2; m.bottom = m.top + hgt + 4;
    DrawTextW(dc, wbuf, -1, &m, DT_CENTER | DT_WORDBREAK);
    SelectObject(dc, old); DeleteObject(f);
    ReleaseDC(h, dc);
    free(wbuf);
    return 1;
}

// Comma-separated IPv4 addresses of this PC (no loopback).
EXPORT char *np_local_ips(void) {
    static char out[512];
    out[0] = 0;
    if (!wsa_init()) return out;
    char name[256];
    if (gethostname(name, sizeof name) != 0) return out;
    struct addrinfo hints, *res = NULL, *r; memset(&hints, 0, sizeof hints);
    hints.ai_family = AF_INET;
    if (getaddrinfo(name, NULL, &hints, &res) != 0) return out;
    for (r = res; r; r = r->ai_next) {
        char ip[64];
        inet_ntop(AF_INET, &((struct sockaddr_in *)r->ai_addr)->sin_addr, ip, sizeof ip);
        if (strncmp(ip, "127.", 4) == 0 || strstr(out, ip)) continue;
        if (strlen(out) + strlen(ip) + 3 >= sizeof out) break;
        if (out[0]) strcat(out, ", ");
        strcat(out, ip);
    }
    freeaddrinfo(res);
    return out;
}

EXPORT double np_log_open(const char *path) {
    if (g_log) fclose(g_log);
    // Create the folder if needed (a new player's save folder may not exist yet when the game starts).
    g_log = NULL;
    wchar_t *w = wide(path);
    if (w) {
        wchar_t *slash = wcsrchr(w, L'\\');
        wchar_t *fwd = wcsrchr(w, L'/');
        if (fwd > slash) slash = fwd;
        if (slash) { wchar_t keep = *slash; *slash = 0; CreateDirectoryW(w, NULL); *slash = keep; }
        g_log = _wfopen(w, L"a");
        free(w);
    }
    logf_("---- log opened ----");
    return g_log ? 1 : 0;
}

EXPORT double np_log(const char *s) { logf_("%s", s); return 1; }

EXPORT double np_error(void) { return g_err; }

EXPORT double np_close(void) {
    if (g_sock != INVALID_SOCKET) { closesocket(g_sock); g_sock = INVALID_SOCKET; }
    if (g_listen != INVALID_SOCKET) { closesocket(g_listen); g_listen = INVALID_SOCKET; }
    g_rlen = 0;
    logf_("closed");
    return 1;
}

// Host: listen on port (all interfaces).
EXPORT double np_listen(double port) {
    if (!wsa_init()) return 0;
    np_close();
    g_listen = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    if (g_listen == INVALID_SOCKET) return 0;
    int one = 1;   // exclusive: a second host on a busy port gets "could not listen" instead of sharing it
    setsockopt(g_listen, SOL_SOCKET, SO_EXCLUSIVEADDRUSE, (const char *)&one, sizeof one);
    struct sockaddr_in a; memset(&a, 0, sizeof a);
    a.sin_family = AF_INET; a.sin_addr.s_addr = htonl(INADDR_ANY); a.sin_port = htons((u_short)port);
    if (bind(g_listen, (struct sockaddr *)&a, sizeof a) != 0 || listen(g_listen, 1) != 0) {
        logf_("listen failed on %d: %d", (int)port, WSAGetLastError());
        closesocket(g_listen); g_listen = INVALID_SOCKET; return 0;
    }
    logf_("listening on %d", (int)port);
    return 1;
}

// Host: wait up to timeout_ms for a client. 1 = connected, 0 = nobody yet, -1 = cancelled (Esc), -2 = quit.
EXPORT double np_accept(double timeout_ms) {
    if (g_listen == INVALID_SOCKET) return 0;
    DWORD until = GetTickCount() + (DWORD)timeout_ms;
    for (;;) {
        keep_alive();
        int c = user_cancel();
        if (c) { logf_(c == 2 ? "hosting cancelled (window closed)" : "hosting cancelled (Esc)"); return -c; }
        int left = (int)(until - GetTickCount());
        if (left < 0) left = 0;
        int slice = left > 100 ? 100 : left;
        fd_set rs; FD_ZERO(&rs); FD_SET(g_listen, &rs);
        struct timeval tv = { 0, slice * 1000 };
        int r = select(0, &rs, NULL, NULL, &tv);
        if (r > 0) break;
        if (r < 0 || left == 0) return 0;
    }
    struct sockaddr_in peer; int pl = sizeof peer;
    SOCKET s = accept(g_listen, (struct sockaddr *)&peer, &pl);
    if (s == INVALID_SOCKET) return 0;
    tune(s); g_sock = s; g_rlen = 0; g_err = 0;
    logf_("accepted a connection (%s)", addr_kind(&peer.sin_addr));   // the address itself is never logged
    closesocket(g_listen); g_listen = INVALID_SOCKET;
    return 1;
}

// Client: connect to host (name or IP), waiting up to timeout_ms. 1 = connected, 0 = failed, -1 = cancelled (Esc), -2 = quit.
EXPORT double np_connect(const char *host, double port, double timeout_ms) {
    if (!wsa_init()) return 0;
    np_close();
    char ps[16]; snprintf(ps, sizeof ps, "%d", (int)port);
    struct addrinfo hints, *res = NULL; memset(&hints, 0, sizeof hints);
    hints.ai_family = AF_INET; hints.ai_socktype = SOCK_STREAM;
    if (getaddrinfo(host, ps, &hints, &res) != 0 || !res) { logf_("could not resolve the host address"); return 0; }
    const char *kind = addr_kind(&((struct sockaddr_in *)res->ai_addr)->sin_addr);
    DWORD until = GetTickCount() + (DWORD)timeout_ms;
    int ok = 0;
    while (!ok && (int)(until - GetTickCount()) > 0) {
        keep_alive();
        int c = user_cancel();
        if (c) { freeaddrinfo(res); g_err = 2; logf_(c == 2 ? "joining cancelled (window closed)" : "joining cancelled (Esc)"); return -c; }
        SOCKET s = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        u_long nb = 1; ioctlsocket(s, FIONBIO, &nb);
        connect(s, res->ai_addr, (int)res->ai_addrlen);
        fd_set ws, es; FD_ZERO(&ws); FD_ZERO(&es); FD_SET(s, &ws); FD_SET(s, &es);
        struct timeval tv = { 1, 0 };
        if (select(0, NULL, &ws, &es, &tv) > 0 && FD_ISSET(s, &ws)) {
            nb = 0; ioctlsocket(s, FIONBIO, &nb);
            tune(s); g_sock = s; ok = 1;
        } else {
            closesocket(s); Sleep(250);
        }
    }
    freeaddrinfo(res);
    g_rlen = 0; g_err = ok ? 0 : 2;
    logf_(ok ? "connected (%s host, port %d)" : "could not connect (%s host, port %d)", kind, (int)port);
    return ok;
}

static int send_all(const char *p, int n) {
    while (n > 0) {
        int k = send(g_sock, p, n, 0);
        if (k <= 0) return 0;
        p += k; n -= k;
    }
    return 1;
}

EXPORT double np_send(const char *msg) {
    if (g_sock == INVALID_SOCKET) { g_err = 2; return 0; }
    unsigned int n = (unsigned int)strlen(msg);
    unsigned char h[4] = { n & 255, (n >> 8) & 255, (n >> 16) & 255, (n >> 24) & 255 };
    if (!send_all((const char *)h, 4) || !send_all(msg, (int)n)) {
        g_err = 2; logf_("send failed: %d", WSAGetLastError()); return 0;
    }
    return 1;
}

// Try to pop one complete message from g_rbuf into g_msg.
static int pop_msg(void) {
    if (g_rlen < 4) return 0;
    unsigned char *b = (unsigned char *)g_rbuf;
    size_t n = b[0] | (b[1] << 8) | (b[2] << 16) | ((size_t)b[3] << 24);
    if (g_rlen < 4 + n) return 0;
    free(g_msg);
    g_msg = (char *)malloc(n + 1);
    memcpy(g_msg, g_rbuf + 4, n); g_msg[n] = 0;
    memmove(g_rbuf, g_rbuf + 4 + n, g_rlen - 4 - n);
    g_rlen -= 4 + n;
    return 1;
}

// Block up to timeout_ms for the next message. Returns "" on timeout/error (see np_error).
EXPORT char *np_recv(double timeout_ms) {
    static char empty[1] = { 0 };
    g_err = 0;
    if (pop_msg()) return g_msg;
    if (g_sock == INVALID_SOCKET) { g_err = 2; return empty; }
    DWORD until = GetTickCount() + (DWORD)timeout_ms;
    for (;;) {
        int left = (int)(until - GetTickCount());
        if (left < 0) left = 0;
        int slice = left > 250 ? 250 : left;
        keep_alive();
        fd_set rs; FD_ZERO(&rs); FD_SET(g_sock, &rs);
        struct timeval tv = { slice / 1000, (slice % 1000) * 1000 };
        int r = select(0, &rs, NULL, NULL, &tv);
        if (r < 0) { g_err = 2; return empty; }
        if (r == 0) { if (left == 0) { g_err = 1; return empty; } continue; }
        if (g_rcap - g_rlen < 65536) {
            g_rcap = g_rcap * 2 + 65536;
            g_rbuf = (char *)realloc(g_rbuf, g_rcap);
        }
        int k = recv(g_sock, g_rbuf + g_rlen, (int)(g_rcap - g_rlen), 0);
        if (k <= 0) { g_err = 2; logf_("peer disconnected (%d)", WSAGetLastError()); return empty; }
        g_rlen += k;
        if (pop_msg()) return g_msg;
    }
}

// Non-blocking: 1 if a full message is already buffered or data is waiting.
EXPORT double np_poll(void) {
    if (g_rlen >= 4) {
        unsigned char *b = (unsigned char *)g_rbuf;
        size_t n = b[0] | (b[1] << 8) | (b[2] << 16) | ((size_t)b[3] << 24);
        if (g_rlen >= 4 + n) return 1;
    }
    if (g_sock == INVALID_SOCKET) return 0;
    fd_set rs; FD_ZERO(&rs); FD_SET(g_sock, &rs);
    struct timeval tv = { 0, 0 };
    return select(0, &rs, NULL, NULL, &tv) > 0 ? 1 : 0;
}

// Wall clock in ms (for stats only - never feed into game state).
EXPORT double np_ticks(void) {
    static LARGE_INTEGER f = { 0 };
    LARGE_INTEGER c;
    if (!f.QuadPart) QueryPerformanceFrequency(&f);
    QueryPerformanceCounter(&c);
    return (double)c.QuadPart * 1000.0 / (double)f.QuadPart;
}

BOOL WINAPI DllMain(HINSTANCE h, DWORD r, LPVOID p) { (void)h; (void)r; (void)p; return TRUE; }
