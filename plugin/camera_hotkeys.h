#pragma once

// Same bit order as the wheel D-pad. Ignore OS auto-repeat and pair a
// consumed arrow press with its release even if Ctrl was released first.
static unsigned arrow_bit(DWORD vk)
{
    switch (vk) {
    case VK_UP: return 1;
    case VK_DOWN: return 2;
    case VK_LEFT: return 4;
    case VK_RIGHT: return 8;
    default: return 0;
    }
}

typedef struct { unsigned held, consumed; } Arrows;

static bool arrow_event(Arrows *keys, unsigned bit, bool press, bool chord, unsigned *command)
{
    *command = 0;
    if (!bit) return false;
    bool consumed = (keys->consumed & bit) != 0;
    if (!press) {
        keys->held &= ~bit;
        keys->consumed &= ~bit;
        return consumed;
    }
    if (keys->held & bit) return consumed;
    keys->held |= bit;
    if (chord) {
        keys->consumed |= bit;
        *command = bit;
    }
    return chord;
}

#ifndef GTA6WHEEL_MOCK
// Vodka polls GetAsyncKeyState for the phone and D-pad. A window message
// alone is too late. Filter Ctrl/Share + arrow in the foreground cockpit.
// Never call the game or do disk I/O from the keyboard callback.
static HANDLE arrow_thread, arrow_stop;
static volatile LONG64 arrow_deadline;
static volatile LONG arrow_commands, arrow_share;
static Arrows arrows;

static bool arrow_active(void)
{
    return (LONG64)GetTickCount64() < InterlockedCompareExchange64(&arrow_deadline,0,0);
}

static LRESULT CALLBACK arrow_filter(int code, WPARAM msg, LPARAM data)
{
    if (code == HC_ACTION) {
        unsigned bit = arrow_bit(((const KBDLLHOOKSTRUCT *)data)->vkCode);
        if (bit) {
            DWORD pid = 0;
            GetWindowThreadProcessId(GetForegroundWindow(),&pid);
            if (pid == GetCurrentProcessId() && arrow_active()) {
                bool chord = (down(VK_CONTROL) || InterlockedCompareExchange(&arrow_share,0,0)) &&
                            !down(VK_MENU) && !down(VK_SHIFT) &&
                            !down(VK_LWIN) && !down(VK_RWIN);
                unsigned command;
                if (arrow_event(&arrows,bit,msg==WM_KEYDOWN || msg==WM_SYSKEYDOWN,chord,&command)) {
                    if (command) InterlockedOr(&arrow_commands,(LONG)command);
                    return 1;
                }
            } else arrows = (Arrows){0};
        }
    }
    return CallNextHookEx(NULL,code,msg,data);
}

static DWORD WINAPI arrow_loop(void *unused)
{
    (void)unused;
    HHOOK filter = NULL;
    HMODULE module;
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS |
                            GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                            (LPCWSTR)arrow_filter,&module)) return 1;
    for (;;) {
        if (arrow_active()) {
            if (!filter) {
                arrows = (Arrows){0};
                for (int vk=VK_LEFT; vk<=VK_DOWN; vk++)
                    if (down(vk)) arrows.held |= arrow_bit(vk);
                filter = SetWindowsHookExW(WH_KEYBOARD_LL,arrow_filter,module,0);
                if (!filter) return 1;
            }
        } else if (filter) {
            UnhookWindowsHookEx(filter);
            filter = NULL;
        }
        DWORD result = MsgWaitForMultipleObjects(1,&arrow_stop,FALSE,40,QS_ALLINPUT);
        if (result == WAIT_OBJECT_0 || result == WAIT_FAILED) break;
        MSG msg;
        while (PeekMessageW(&msg,NULL,0,0,PM_REMOVE)) DispatchMessageW(&msg);
    }
    if (filter) UnhookWindowsHookEx(filter);
    return 0;
}
#endif

static bool cockpit_hotkeys(Fov *f, const Packet *p, bool enabled, bool share_held)
{
#ifdef GTA6WHEEL_MOCK
    (void)f; (void)p; (void)enabled; (void)share_held;
    (void)arrow_bit; (void)arrow_event;
    return false;
#else
    if (enabled && !arrow_stop) {
        arrow_stop = CreateEventW(NULL,TRUE,FALSE,NULL);
        if (arrow_stop) arrow_thread = CreateThread(NULL,0,arrow_loop,NULL,0,NULL);
    }
    InterlockedExchange(&arrow_share,enabled && share_held);
    InterlockedExchange64(&arrow_deadline,enabled ? (LONG64)GetTickCount64()+100 : 0);
    unsigned command = (unsigned)InterlockedExchange(&arrow_commands,0);
    if (enabled && command) camera_direction(f,p,command);
    return command != 0;
#endif
}

static void stop_cockpit_hotkeys(void)
{
#ifndef GTA6WHEEL_MOCK
    InterlockedExchange64(&arrow_deadline,0);
    InterlockedExchange(&arrow_share,0);
    if (arrow_stop) SetEvent(arrow_stop);
    if (arrow_thread) {
        WaitForSingleObject(arrow_thread,INFINITE);
        CloseHandle(arrow_thread);
        arrow_thread = NULL;
    }
    if (arrow_stop) CloseHandle(arrow_stop);
    arrow_stop = NULL;
    InterlockedExchange(&arrow_commands,0);
#endif
}
