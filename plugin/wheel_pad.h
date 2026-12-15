#pragma once

// Only the public SDL3 functions already present in Vodka's process.
// The vehicle and walking axes stay inside Vodka. Share is handled in wheel.c.
#define SHARE_BIT (1u << 4)
typedef struct {
    uint32_t version;
    uint16_t type, padding, vendor, product, axes, buttons, balls, hats, touchpads, sensors, pad[2];
    uint32_t button_mask, axis_mask;
    const char *name;
    void *unused[11]; // no touchpads, sensors, userdata or callbacks
} VirtualDesc;
_Static_assert(sizeof(VirtualDesc) == 136 && offsetof(VirtualDesc, name) == 40, "SDL3 x64 virtual descriptor");

typedef struct {
    uint32_t (*attach)(const VirtualDesc *);
    bool (*detach)(uint32_t);
    void *(*open)(uint32_t);
    void (*close)(void *);
    bool (*button)(void *, int, bool);
    bool (*axis)(void *, int, int16_t);
    void *stick;
    uint32_t id, sent, presses;
    uint64_t session;
    bool ready, failed, host_open;
    float gas, brake;
    int16_t lt, rt, walk_x, walk_y, look_x, look_y;
    Entity walker;
    bool walk_ready;
} WheelPad;
static WheelPad wheel_pad;

static void pad_close(void)
{
    WheelPad *w = &wheel_pad;
    if (w->stick) w->close(w->stick);
    if (w->id) w->detach(w->id);
    *w = (WheelPad){0};
}

// SDL converts the virtual signed joystick range to gamepad triggers [0,32767].
// Digital L2/R2 select full travel. Braking always wins over acceleration.
static bool pad_triggers(uint32_t bits, float gas, float brake)
{
    WheelPad *w = &wheel_pad;
    int16_t lt = bits & (1u << 15) ? INT16_MAX : (int16_t)(INT16_MIN + lroundf(brake * 65535.f));
    if (lt != INT16_MIN) gas = 0;
    int16_t rt = lt != INT16_MIN ? INT16_MIN : bits & (1u << 16) ? INT16_MAX :
        (int16_t)(INT16_MIN + lroundf(gas * 65535.f));
    if (rt != w->rt && !w->axis(w->stick, 5, rt)) return false;
    if (lt != w->lt && !w->axis(w->stick, 4, lt)) return false;
    w->lt = lt;
    w->rt = rt;
    w->gas = gas;
    w->brake = brake;
    return true;
}

static bool pad_pedals(float gas, float brake)
{
    WheelPad *w = &wheel_pad;
    if (!w->stick) return false;
    if (pad_triggers(w->sent, gas, brake)) return true;
    // A failed release must not leave a latched trigger in the host.
    pad_close();
    return false;
}

static bool pad_write(uint32_t bits)
{
    WheelPad *w = &wheel_pad;
    uint32_t delta = w->sent ^ bits;
    for (int i = 0; i < 15; ++i) {
        uint32_t mask = 1u << i;
        if ((delta & mask) && !w->button(w->stick, i, !!(bits & mask))) return false;
    }
    if (!pad_triggers(bits, w->gas, w->brake)) return false;
    if (delta >> 17) {
        w->look_x = w->look_y = 0;
        uint32_t pov = bits >> 17;
        int x = !!(pov & 8) - !!(pov & 4), y = !!(pov & 2) - !!(pov & 1);
        int scale = x && y ? 23170 : INT16_MAX;
        if (!w->axis(w->stick, 2, x * scale) || !w->axis(w->stick, 3, y * scale)) return false;
    }
    w->sent = bits;
    return true;
}

// Manual POV owns the stick until pad_write releases it. Always neutralise
// tracking on exit, stale samples, pause or a change of publisher.
static bool pad_look(const Packet *p, bool active)
{
    WheelPad *w = &wheel_pad;
    if (!w->stick || w->sent >> 17) return true;
    uint32_t axes = active && w->ready && p->pad_magic == LOOK_MAGIC ? p->reserved : 0;
    int16_t x = (int16_t)axes, y = (int16_t)(axes >> 16);
    if ((x != w->look_x && !w->axis(w->stick, 2, x)) ||
        (y != w->look_y && !w->axis(w->stick, 3, y))) {
        pad_close();
        return false;
    }
    w->look_x = x;
    w->look_y = y;
    return true;
}

static bool pad_open(void)
{
    HMODULE sdl = GetModuleHandleW(L"SDL3.dll");
    if (!sdl) return false;
    WheelPad *w = &wheel_pad;
    w->attach = (void *)GetProcAddress(sdl, "SDL_AttachVirtualJoystick");
    w->detach = (void *)GetProcAddress(sdl, "SDL_DetachVirtualJoystick");
    w->open = (void *)GetProcAddress(sdl, "SDL_OpenJoystick");
    w->close = (void *)GetProcAddress(sdl, "SDL_CloseJoystick");
    w->button = (void *)GetProcAddress(sdl, "SDL_SetJoystickVirtualButton");
    w->axis = (void *)GetProcAddress(sdl, "SDL_SetJoystickVirtualAxis");
    if (!w->attach || !w->detach || !w->open || !w->close || !w->button || !w->axis) return false;
    VirtualDesc d = {.version=sizeof d, .type=1, .axes=6, .buttons=15,
        .button_mask=0x7fff, .axis_mask=0x3f, .name="GTA6Wheel T300 Buttons"};
    w->id = w->attach(&d);
    if (w->id) w->stick = w->open(w->id);
    w->sent = UINT32_MAX;
    if (!w->stick || !pad_write(0)) { pad_close(); return false; }
    return true;
}

// The bridge encodes plain POV as SDL buttons and PS + POV as stick directions.
// Swap the two four-bit fields only after reconstructing short presses.
static uint32_t driver_pov(uint32_t bits)
{
    uint32_t dpad = (bits >> 11) & 15u, camera = (bits >> 17) & 15u;
    return (bits & ~((15u << 11) | (15u << 17))) | (dpad << 17) | (camera << 11);
}

static bool pad_update(const Packet *p, bool allowed, bool driving, uint32_t suppress)
{
    WheelPad *w = &wheel_pad;
    if (w->failed) {
        if (p->session == w->session) return true;
        pad_close();
    }
    if (!allowed) {
        w->ready = false;
        w->gas = w->brake = 0;
        w->walk_ready = false;
        if (!w->stick || pad_write(0)) return true;
    } else {
        if (!w->stick && !pad_open()) {
            w->session = p->session;
            return false;
        }
        uint32_t bits = 0;
        if (!w->ready || p->session != w->session) {
            // Avoid replaying an action held across Alt+Tab or a reconnect.
            if (p->session != w->session) {
                w->gas = w->brake = 0;
                w->walk_ready = false;
            }
            w->ready = !p->held;
        } else {
            bits = (p->held | (w->presses ^ p->presses)) & ~suppress;
            if (driving) bits = driver_pov(bits);
        }
        w->session = p->session;
        w->presses = p->presses;
        // The raw Share bit is not also a View press.
        if (pad_write(bits & ~SHARE_BIT)) return true;
    }
    pad_close();
    wheel_pad.session = p->session;
    return false;
}

// Use the left stick only for a verified pedestrian. Pedal travel controls
// speed. At rest an off-centre wheel never makes the character drift.
static bool pad_walk(const Packet *p, Entity ped, bool allowed)
{
    WheelPad *w = &wheel_pad;
    if (!w->stick) return true;
    int16_t x = 0, y = 0;
    if (!allowed || !equal(w->walker, ped)) w->walk_ready = false;
    w->walker = allowed ? ped : (Entity){0};
    if (allowed) {
        if (!w->walk_ready) w->walk_ready = p->gas <= .02f && p->brake <= .02f;
        if (w->walk_ready) {
            float forward = p->brake > .02f ? -travel(p->brake) : travel(p->gas);
            // S2 packets invert physical steering. Full strafe at 90 degrees
            // (or the calibrated lock on a wheel with less travel).
            float lock = fminf(90.f, p->degrees * .5f);
            float angle = -p->steering * (p->degrees * .5f);
            float amount = fminf(1, fmaxf(0, fabsf(angle) - 5) / (lock - 5));
            float turn = copysignf(amount * 1.570796327f, angle);
            x = (int16_t)lroundf(INT16_MAX * fabsf(forward) * sinf(turn));
            y = (int16_t)lroundf(-INT16_MAX * forward * cosf(turn));
        }
    }
    if ((x != w->walk_x && !w->axis(w->stick, 0, x)) ||
        (y != w->walk_y && !w->axis(w->stick, 1, y))) {
        pad_close();
        return false;
    }
    w->walk_x = x;
    w->walk_y = y;
    return true;
}
