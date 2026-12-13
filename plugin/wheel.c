#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdlib.h>
#include <stdio.h>
#include <string.h>
#include <stdarg.h>
#include <stddef.h>
#include "vise.h"
#include "drive.h"
#include "wheel_pad.h"

#define VIEW(s) (vise_str_view_t){s, sizeof(s)-1}
#define VERSION_STRING "0.10.0-head-look"
#ifdef GTA6WHEEL_MOCK
#define BRIDGE "Local\\GTA6Wheel.Mock.S2.v1"
#define TELEMETRY "Local\\GTA6Wheel.Mock.S3.v1"
#define PLUGIN_MUTEX L"Local\\GTA6Wheel.Mock.S2.plugin"
#else
#define BRIDGE "Local\\GTA6Wheel.S2.v1"
#define TELEMETRY "Local\\GTA6Wheel.S3.v1"
#define PLUGIN_MUTEX L"Local\\GTA6Wheel.S2.plugin"
#endif
#define STEERING 0x74D5E091
#define THROTTLE 0xEA0151DC
#define BRAKE 0x0E83633C
#define SET_FLOAT 0x67ECBD982B3D09A5ULL
#define GET_FLOAT 0x2FB102F52A8CC950ULL

static const vise_host_api_v1 *host;
static vise_handle_t handle;
static HANDLE instance;
static Drive drive;
static int64_t frequency;

static int64_t clock_now(void)
{
    LARGE_INTEGER q;
    return QueryPerformanceCounter(&q) ? q.QuadPart : 0;
}

// The original 80-byte packet stays readable by existing S3 bridges.
typedef struct {
    uint32_t magic;
    float forward[3], velocity[3];
    int32_t all_wheels;
} Motion;
static Motion sample_motion(Entity vehicle);
typedef struct {
    uint32_t magic;
    int32_t collision;
    float health;
    int32_t tyres; // FL, FR, RL, RR in bits 0..3. -1 means unavailable.
} Damage;
static Damage sample_damage(Entity vehicle);

// DriveTelemetry.cs reads this independent, single-writer mapping. A new
// plugin lifetime gets its own QPC epoch, even on reload in the same process.
typedef struct {
    uint64_t sequence;
    uint32_t magic, version;
    int64_t game;
    uint64_t bridge;
    int64_t trip, stamp, frequency;
    uint32_t frame, profile;
    float mps;
    uint32_t active, pid, reserved;
    Motion motion;
    Damage damage;
    uint32_t pose_magic;
    int32_t pose_status;
} Telemetry;
_Static_assert(offsetof(Telemetry, motion) == 80 && offsetof(Telemetry, damage) == 112 &&
               offsetof(Telemetry, pose_magic) == 128 && sizeof(Telemetry) == 136, "S3T1 + MOT1 + DMG1 + POS1");
static int32_t pose_status;
static HANDLE channel;
static Telemetry *telemetry;
static int64_t game;

static void close_telemetry(void)
{
    if (telemetry) UnmapViewOfFile(telemetry);
    if (channel) CloseHandle(channel);
    telemetry = NULL;
    channel = NULL;
}

static bool open_telemetry(const char *name)
{
    game = clock_now();
    if (!game) return false;
    channel = CreateFileMappingA(INVALID_HANDLE_VALUE, NULL, PAGE_READWRITE, 0, sizeof(Telemetry), name);
    if (!channel) return false;
    if (GetLastError() != ERROR_ALREADY_EXISTS)
        telemetry = MapViewOfFile(channel, FILE_MAP_WRITE, 0, 0, sizeof(Telemetry));
    if (!telemetry) close_telemetry();
    return telemetry != NULL;
}

static void publish(const Drive *d, int64_t measured, float mps)
{
    if (!telemetry) return;
    // Repeated "active" callbacks must not renew an old frame.
    if (d && d->active && !d->applied_frame) return;
    if (d && !d->active && d->eligible_since && d->trip.started && !d->feedback_frame) return;
    bool active = d && (d->active || d->feedback_frame) && isfinite(mps) && mps >= 0;
    Telemetry value = {.magic=0x31543353, .version=1, .game=game, .frequency=frequency,
        .pid=GetCurrentProcessId(), .active=active, .pose_magic=POSE_MAGIC,
        .pose_status=d ? pose_status : 0};
    if (active) {
        value.bridge = d->trip.session;
        value.trip = d->trip.started;
        value.profile = d->trip.profile;
        value.frame = d->frame;
        value.stamp = measured;
        value.mps = mps;
        value.motion = sample_motion(d->trip.vehicle);
        value.damage = sample_damage(d->trip.vehicle);
    }
    InterlockedIncrement64((volatile LONG64 *)&telemetry->sequence);
    memcpy(&telemetry->magic, &value.magic, sizeof value - sizeof value.sequence);
    InterlockedIncrement64((volatile LONG64 *)&telemetry->sequence);
}

static void log_line(vise_log_level_t level, const char *format, ...)
{
    char text[1200];
    va_list args;
    va_start(args, format);
    vsnprintf(text, sizeof text, format, args);
    va_end(args);
    host->log(host->ctx, level, (vise_str_view_t){text, strlen(text)});
}

static void record(const Trip *t, const char *reason)
{
    // reset() calls record synchronously. Revoke before any potentially blocking I/O.
    publish(NULL, 0, 0);
    if (wheel_pad.gas || wheel_pad.brake) pad_pedals(0, 0);
    SYSTEMTIME time;
    GetSystemTime(&time);
    char line[512];
    snprintf(line, sizeof line,
        "GTA6Wheel %04u-%02u-%02uT%02u:%02u:%02u.%03uZ game=1.0.2.1 mod=" VERSION_STRING " "
        "trip=%lld session=%llx profile=%08x vehicle=%llx/%llx model=%llx "
        "route=direct steering=[%.4f,%.4f] gas=[0,%.4f] brake=[0,%.4f] exit=%s",
        time.wYear, time.wMonth, time.wDay, time.wHour, time.wMinute, time.wSecond,
        time.wMilliseconds, t->started, t->session, t->profile, t->vehicle.a, t->vehicle.b,
        t->model, t->left, t->right, t->gas, t->brake, reason);
    log_line(VISE_LOG_INFO, "%s", line);
    wchar_t path[MAX_PATH];
    DWORD n = GetEnvironmentVariableW(L"LOCALAPPDATA", path, MAX_PATH);
    FILE *file = NULL;
    if (n && n < MAX_PATH-32) {
        wcscat(path, L"\\GTA6Wheel\\drives.log");
        file = _wfopen(path, L"ab");
    }
    bool written = file && fprintf(file, "%s\r\n", line) > 0;
    if (file && fclose(file)) written = false;
    if (!written) log_line(VISE_LOG_ERROR, "GTA6Wheel write failed: LOCALAPPDATA/GTA6Wheel/drives.log");
}

// Reopen each tick. Keeping a view would pin a dead publisher's mapping.
// Retry a collision briefly within the same view. Never reuse an earlier packet.
static Packet read_packet(const char *name)
{
    Packet p = {0};
    HANDLE file = OpenFileMappingA(FILE_MAP_READ, FALSE, name);
    if (!file) return p;
    size_t bytes = sizeof p;
    const Packet *view = MapViewOfFile(file, FILE_MAP_READ, 0, 0, bytes);
    if (!view) {
        bytes = offsetof(Packet, pose_magic); // PAD1 and PAD2 before absolute tracking
        view = MapViewOfFile(file, FILE_MAP_READ, 0, 0, bytes);
    }
    if (!view) {
        bytes = offsetof(Packet, pad_magic); // legacy axis-only publisher
        view = MapViewOfFile(file, FILE_MAP_READ, 0, 0, bytes);
    }
    if (view) {
        const volatile uint64_t *seq = &view->sequence;
        // A managed publisher writes several fields between its sequence
        // stores. Allow a short collision to clear without dropping the trip.
        for (int attempt = 0; attempt < 128; attempt++) {
            uint64_t before = *seq;
            MemoryBarrier();
            memcpy(&p, view, bytes);
            MemoryBarrier();
            if (!(before & 1) && before == p.sequence && before == *seq) break;
            p = (Packet){0};
            YieldProcessor();
        }
        UnmapViewOfFile(view);
    }
    CloseHandle(file);
    return p;
}

// Only the public VISE 1.5 ABI. Each entity occupies TWO 64-bit slots.
// These hashes are pinned to profiles/natives.1.0.2.1.json.
static bool invoke(uint64_t hash, unsigned count, const uint64_t *args, unsigned slots, void *out)
{
    vise_native_ctx_v1 c = {.size=sizeof c, .arg_count=count};
    if (count) memcpy(c.args, args, count * sizeof(*args));
    if (host->invoke_native(host->ctx, hash, &c) != VISE_OK ||
        c.return_count < slots || c.return_count > VISE_NATIVE_MAX_RETURNS) return false;
    if (slots) memcpy(out, c.returns, slots * sizeof(uint64_t));
    return true;
}

static int scalar(uint64_t hash, unsigned count, const uint64_t *args)
{
    uint64_t value;
    return invoke(hash, count, args, 1, &value) ? (int)value : -1;
}

// Read-only game telemetry. Treat unknown channels as missing, never as damage.
static Damage sample_damage(Entity vehicle)
{
    if (!exists(vehicle)) return (Damage){0};
    uint64_t args[] = {vehicle.a, vehicle.b, 0, 0}, value;
    Damage d = {.magic=0x31474D44, .health=-1}; // DMG1
    d.collision = scalar(0x38B06F0020E78AE1ULL, 2, args); // HAS_ENTITY_COLLIDED_WITH_ANYTHING
    if (d.collision != 0 && d.collision != 1) d.collision = -1;
    if (invoke(0x81CC3E91BDEEC47AULL, 2, args, 1, &value)) { // GET_VEHICLE_BODY_HEALTH
        memcpy(&d.health, &value, sizeof d.health);
        if (!(d.health >= 0 && d.health <= 1)) d.health = -1;
    }
    const uint64_t index[] = {0, 1, 4, 5};
    for (unsigned i = 0; i < 4; ++i) {
        args[2] = index[i];
        int flat = scalar(0x0522993D57192214ULL, 4, args); // IS_VEHICLE_TYRE_BURST
        if (flat != 0 && flat != 1) { d.tyres = -1; break; }
        d.tyres |= flat << i;
    }
    return d;
}

// VISE's return_vec3 packs X/Y into one cell and Z into the next.
// Both vectors must be in world coordinates, including when reversing.
static Motion sample_motion(Entity vehicle)
{
    Motion m = {0};
    if (!exists(vehicle)) return m;
    uint64_t args[] = {vehicle.a, vehicle.b, 0}, forward[2], velocity[2];
    if (!invoke(0xA44F6468DBED263FULL, 2, args, 2, forward) ||
        !invoke(0x95BE623A0D24F67EULL, 3, args, 2, velocity)) return m;
    memcpy(m.forward, forward, sizeof m.forward);
    memcpy(m.velocity, velocity, sizeof m.velocity);
    for (int i = 0; i < 3; i++)
        if (!isfinite(m.forward[i]) || !isfinite(m.velocity[i])) return (Motion){0};
    m.all_wheels = scalar(0xD69AB11FF2A2EE6AULL, 2, args);
    if (m.all_wheels != 0 && m.all_wheels != 1) m.all_wheels = -1;
    m.magic = 0x31544F4D; // MOT1
    return m;
}

static float input(Entity v, uint32_t key)
{
    uint64_t value = 0;
    uint64_t args[] = {v.a, v.b, key, (uintptr_t)&value};
    if (scalar(GET_FLOAT, 4, args) != 1) return NAN;
    float result;
    memcpy(&result, &value, sizeof result);
    return result;
}

static bool set_axis(Entity v, uint32_t key, float value)
{
    uint64_t args[] = {v.a, v.b, key, 0, 0};
    memcpy(&args[3], &value, sizeof value);
    return invoke(SET_FLOAT, 5, args, 0, NULL);
}

static Applied direct(Entity v, float steer, float gas, float brake)
{
    if (!set_axis(v, STEERING, steer)) return NO_AXES;
    // Let the game resolve engine start, drive and reverse from RT and LT.
    // Never overwrite a stock trigger with a direct throttle on the same frame.
    if (wheel_pad.host_open && pad_pedals(gas, brake)) return STEERING_WITH_PAD_TRIGGERS;
    if (wheel_pad.gas || wheel_pad.brake) pad_pedals(0, 0);
    if (brake > 0) {
        // Old bridge or no SDL gamepad slot: brake only, never force reverse.
        return set_axis(v, THROTTLE, 0) && set_axis(v, BRAKE, brake) ? BOTH_AXES : STEERING_ONLY;
    }
    if (gas == 0 && wheel_pad.ready && (wheel_pad.sent & (3u << 15)))
        return STEERING_WITH_PAD_TRIGGERS;
    return set_axis(v, THROTTLE, gas) ? BOTH_AXES : STEERING_ONLY;
}

typedef struct {
    int focus, overlay, pause, loading, switching, cutscene, visible, gameplay;
    int online, networked, character, playing, avatar, seated, entering, inside, vehicle_class, model_is_car;
    Entity ped, driver, vehicle;
    uint64_t model;
} Signals;

typedef struct {
    Signals s;
    uint32_t frame;
    float speed, stock_steer, stock_throttle, stock_brake;
    bool valid_frame;
} Observation;

// Vehicle classes in 1.0.2.1 are not a contiguous range of road vehicles.
// Only query the model predicate for classes without a known category.
static bool needs_model_check(int id)
{
    return id >= 24 && id <= 27;
}

static bool supported_car(const Signals *s)
{
    int id = s->vehicle_class;
    if (!s->model) return false;
    return (id >= 0 && id <= 7) ||   // compact through super
           (id >= 9 && id <= 12) ||  // off-road, industrial, utility, van
           (id >= 17 && id <= 20) || // service, emergency, military, commercial
           id == 22 || id == 23 ||   // buggy, cart
           id == 28 || id == 29 ||   // industrial vehicle, pickup
           (needs_model_check(id) && s->model_is_car == 1);
}

static Observation observe(void)
{
    Observation o = {.speed=NAN, .stock_steer=NAN, .stock_throttle=NAN, .stock_brake=NAN};
    Signals *s = &o.s;
    s->networked = s->character = s->playing = s->avatar = s->seated = s->entering = s->inside = s->vehicle_class = -1;
    DWORD pid = 0;
    HWND foreground = GetForegroundWindow();
    s->focus = foreground && GetWindowThreadProcessId(foreground, &pid) && pid == GetCurrentProcessId();
    if (host->is_menu_open(host->ctx, &s->overlay) != VISE_OK) s->overlay = -1;
    uint64_t frame;
    o.valid_frame = invoke(0x030EFF3E882056A7, 0, NULL, 1, &frame); // GET_FRAME_COUNT
    if (o.valid_frame) o.frame = (uint32_t)frame;
    s->pause = scalar(0x720E1FEEB8C2F549, 0, NULL); // _GET_PAUSE_STATE_FLAGS
    s->loading = scalar(0x6F9A64F38E2B40A7, 0, NULL); // GET_IS_LOADING_SCREEN_ACTIVE
    s->switching = scalar(0xAD6886E212DF34E0, 0, NULL); // IS_PLAYER_SWITCH_IN_PROGRESS
    s->cutscene = scalar(0x5729033625EDA6F2, 0, NULL); // _IS_CUTSCENE_PLAYING
    s->visible = scalar(0x0430B50DC8065BD9, 0, NULL); // IS_SCREEN_FADED_IN
    s->gameplay = scalar(0xB7CB1BED799F158E, 0, NULL); // IS_GAMEPLAY_CAM_RENDERING
    s->online = scalar(0x68F3A3FA45CE9514, 0, NULL); // NETWORK_IS_SIGNED_ONLINE
    if (s->loading != 0 || s->switching != 0 || s->online != 0) return o;
    if (!invoke(0x6471F11FF69D8A77, 0, NULL, 2, &s->ped) || !exists(s->ped)) return o;
    uint64_t ped[] = {s->ped.a, s->ped.b, 0, 0, 0};
    s->networked = scalar(0xB8623387387D86A6, 2, ped); // NETWORK_GET_ENTITY_IS_NETWORKED
    if (s->networked != 0) return o;
    // The local story slot in the VISE game API is 0. PLAYER_ID isn't a slot here.
    uint64_t id = 0;
    s->playing = scalar(0x93551A734004CA67, 1, &id); // IS_PLAYER_PLAYING
    s->character = scalar(0x6BB683FC651CCE47, 1, &id); // _GET_PLAYER_CHARACTER_HASH
    s->avatar = scalar(0xE77C20FCE7C8AA9F, 0, NULL); // _IS_CURRENT_GAME_MODE_USING_AVATAR
    s->inside = scalar(0xE2DA35F466854298, 5, ped); // IS_PED_IN_ANY_VEHICLE
    s->entering = scalar(0xA8DDB87144F9D4D4, 2, ped); // IS_PED_GETTING_INTO_A_VEHICLE
    if (s->inside != 1) return o;
    s->seated = scalar(0x124601077D955A79, 2, ped); // IS_PED_SITTING_IN_ANY_VEHICLE
    if (!invoke(0xE5D157829F6B52FE, 3, ped, 2, &s->vehicle) || !exists(s->vehicle)) return o;
    uint64_t veh[] = {s->vehicle.a, s->vehicle.b, UINT64_MAX};
    if (scalar(0xD1F0E9882BD42914, 2, veh) != 1) return o; // DOES_ENTITY_EXIST
    if (!invoke(0x8F49AC9944BF22DD, 3, veh, 2, &s->driver)) return o; // seat -1
    s->vehicle_class = scalar(0xB9A1D69F41F0839E, 2, veh); // GET_VEHICLE_CLASS
    invoke(0x6DEF2C9A2589560C, 2, veh, 1, &s->model); // GET_ENTITY_MODEL
    if (s->model && needs_model_check(s->vehicle_class))
        s->model_is_car = scalar(0x53852E42645E00E9ULL, 1, &s->model); // IS_THIS_MODEL_A_CAR
    uint64_t speed;
    if (invoke(0x5ACC207E04945AEF, 2, veh, 1, &speed)) memcpy(&o.speed, &speed, sizeof(float));
    if (exists(s->driver) && equal(s->ped, s->driver) && s->entering == 0 && s->seated == 1) {
        o.stock_steer = input(s->vehicle, STEERING);
        o.stock_throttle = input(s->vehicle, THROTTLE);
        o.stock_brake = input(s->vehicle, BRAKE);
    }
    return o;
}

static const char *gate(const Observation *o)
{
    const Signals *s = &o->s;
    if (!o->valid_frame) return "unknown-frame";
    if (s->focus != 1) return "no-game-focus";
    if (s->overlay != 0) return "VISE-menu-or-unknown";
    if (s->pause != 0) return "paused-or-unknown";
    if (s->loading != 0 || s->switching != 0) return "loading-switch-or-unknown";
    if (s->cutscene != 0 || s->visible != 1 || s->gameplay != 1) return "cutscene-menu-or-unknown";
    if (s->online != 0 || s->networked != 0) return "online-or-unknown";
    if (s->avatar != 0 || (s->character != 0x072B3FF4 && (uint32_t)s->character != 0xD058819F))
        return "offline-story-unverified";
    if (s->playing != 1) return "player-inactive-or-unknown";
    if (!exists(s->ped) || s->inside != 1 || s->entering != 0 || s->seated != 1)
        return "not-seated-or-unknown";
    if (!exists(s->vehicle) || !equal(s->ped, s->driver)) return "not-driver-or-unknown";
    if (!supported_car(s)) return "unsupported-car";
    if (!isfinite(o->speed) || o->speed < 0) return "unknown-speed";
    if (!(fabsf(o->stock_steer) <= 1 && fabsf(o->stock_throttle) <= 1 && fabsf(o->stock_brake) <= 1))
        return "unknown-stock-input";
    return NULL;
}

// Vehicle steering is a processed value. It moves even when the wheel is
// centered (e.g. -0.024 at 2 m/s). Only check actual competing controls.
// The wheel's own button pad must not compete with steering and pedals.
typedef struct {
    void (*lock)(void), (*unlock)(void), (*release)(void *);
    uint32_t *(*list)(int *);
    void *(*lookup)(uint32_t);
    int16_t (*axis)(void *, int);
    bool (*connected)(void *);
} Pads;

static const char *check_pads(const Pads *api)
{
    wheel_pad.host_open = false;
    if (!api->lock || !api->unlock || !api->list || !api->release ||
        !api->lookup || !api->axis || !api->connected) return "pad-api-unavailable";
    api->lock();
    int count = 0;
    uint32_t *ids = api->list(&count);
    const char *reason = ids && count >= 0 ? NULL : "pad-list-unknown";
    for (int i = 0; !reason && i < count; ++i) {
        void *pad = api->lookup(ids[i]);
        if (ids[i] == wheel_pad.id) {
            // We only open SDL_Joystick. A gamepad handle means Vodka is reading it.
            wheel_pad.host_open = pad && api->connected(pad);
            continue;
        }
        if (!pad || !api->connected(pad)) {
            reason = "pad-state-unknown";
            break;
        }
        // SDL_GAMEPAD_AXIS_LEFTX, LEFT_TRIGGER, RIGHT_TRIGGER. Ignore camera stick.
        int x = api->axis(pad, 0);
        if (x < -7849 || x > 7849 || api->axis(pad, 4) > 3855 || api->axis(pad, 5) > 3855)
            reason = "gamepad-driving";
    }
    if (ids) api->release(ids);
    api->unlock();
    return reason;
}

static const char *host_pads(void)
{
    HMODULE sdl = GetModuleHandleW(L"SDL3.dll");
    if (!sdl) return "pad-api-unavailable";
    Pads api = {
        .lock = (void *)GetProcAddress(sdl, "SDL_LockJoysticks"),
        .unlock = (void *)GetProcAddress(sdl, "SDL_UnlockJoysticks"),
        .list = (void *)GetProcAddress(sdl, "SDL_GetGamepads"),
        .release = (void *)GetProcAddress(sdl, "SDL_free"),
        .lookup = (void *)GetProcAddress(sdl, "SDL_GetGamepadFromID"),
        .connected = (void *)GetProcAddress(sdl, "SDL_GamepadConnected"),
        .axis = (void *)GetProcAddress(sdl, "SDL_GetGamepadAxis")
    };
    return check_pads(&api);
}

static bool down(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }

// Vodka polls VK_F7 with GetAsyncKeyState every 8 ms. A window message
// or the gamepad's View button cannot toggle its first-person setting.
typedef struct {
    uint64_t session;
    uint32_t presses;
    bool armed;
} ShareKey;
static ShareKey share;
static HANDLE key_thread;

static bool share_pressed(ShareKey *key, const Packet *p, bool allowed)
{
    bool changed = ((p->presses ^ key->presses) & SHARE_BIT) != 0;
    bool fire = allowed && key->armed && p->session == key->session && changed;
    *key = (ShareKey){p->session, p->presses, allowed && !(p->held & SHARE_BIT)};
    return fire;
}

static DWORD WINAPI tap_f7(void *window)
{
    DWORD pid = 0;
    if (!window || GetForegroundWindow() != window ||
        !GetWindowThreadProcessId((HWND)window, &pid) || pid != GetCurrentProcessId() ||
        down(VK_F7) || down(VK_CONTROL) || down(VK_MENU) || down(VK_SHIFT) ||
        down(VK_LWIN) || down(VK_RWIN)) return 0;
    INPUT input = {.type=INPUT_KEYBOARD, .ki={.wVk=VK_F7}};
    if (SendInput(1, &input, sizeof input) != 1) return 0;
    // Independent of the next game callback, even if the frame loop stalls.
    Sleep(32);
    input.ki.dwFlags = KEYEVENTF_KEYUP;
    if (SendInput(1, &input, sizeof input) != 1) SendInput(1, &input, sizeof input);
    return 0;
}

static void share_camera(void)
{
    if (key_thread) {
        if (WaitForSingleObject(key_thread, 0) != WAIT_OBJECT_0) return;
        CloseHandle(key_thread);
    }
    key_thread = CreateThread(NULL, 0, tap_f7, GetForegroundWindow(), 0, NULL);
}

static const char *authorize(const Observation *o, const Packet *p, const char *bridge,
                             bool keyboard, const char *(*pads)(void))
{
    const char *reason = gate(o);
    if (reason) return reason;
    if (bridge) return bridge;
    if (p->magic != DRIVING_MAGIC) return "diagnostic-only";
    if (keyboard) return "keyboard-driving";
    return pads();
}

static Signals previous;
static const char *last_state, *last_bridge;
static int64_t last_log;
static uint64_t last_session;

static bool buttons_allowed(const Signals *s, const Packet *p, const char *bridge)
{
    return !bridge && p->magic == DRIVING_MAGIC &&
        ((p->pad_magic == PAD_MAGIC && !p->reserved) || p->pad_magic == LOOK_MAGIC) &&
        !((p->held | p->presses) & ~0x1fffffu) &&
        s->focus == 1 && s->overlay == 0 && s->online == 0 && s->networked == 0 &&
        s->loading == 0 && s->switching == 0 && s->cutscene == 0 && s->avatar == 0 &&
        s->pause >= 0 && (s->playing == 1 || s->pause > 0) &&
        (s->character == 0x072B3FF4 || (uint32_t)s->character == 0xD058819F);
}

// VISE's pad poll selects a single controller. Share the SDL button state
// with scripts for one tick at a time, even when another pad is selected.
static void publish_buttons(const vise_host_api_v1 *api, uint32_t sent)
{
    uint32_t buttons = sent & 0x7fffu;
    if (!buttons || !api->emit_event) return;
    char json[6];
    int len = snprintf(json, sizeof json, "%u", (unsigned)buttons);
    api->emit_event(api->ctx, VIEW("GTA6Wheel.buttons.v1"),
                    (vise_str_view_t){json, (size_t)len}, 0);
}

static bool on_foot(const Signals *s)
{
    return exists(s->ped) && s->inside == 0 && s->entering == 0 && s->playing == 1 &&
        s->visible == 1 && s->gameplay == 1 && s->pause == 0;
}

// fresh includes buttons_allowed, valid frame and timing. Camera input is
// independent of pedal arming and WASD, just like manual POV.
static bool look_allowed(const Observation *o, bool fresh)
{
    return fresh && gate(o) == NULL;
}

// GTA VI 1.0.2.1 gameplay camera, relative to the vehicle. Heading is
// positive to the left, pitch positive up. Never accumulate stick velocity.
#define GET_LOOK_YAW 0xFB7667553B540AC9ULL
#define GET_LOOK_PITCH 0x57FC07D866552144ULL
#define SET_LOOK_POSE 0x9DE5429C2D9AB686ULL

static bool read_angle(uint64_t hash, float *angle)
{
    uint64_t cell;
    if (!invoke(hash, 0, NULL, 1, &cell)) return false;
    memcpy(angle, &cell, sizeof *angle);
    return isfinite(*angle) && fabsf(*angle) <= 6.284f;
}

static bool pose_enabled(const Packet *p, bool allowed)
{
    return allowed && p->pad_magic == PAD_MAGIC && p->pose_magic == POSE_MAGIC &&
        !(p->held & ((1u << 5) | (15u << 11))) && !(p->held >> 17) &&
        abs(p->yaw_cd) <= 11000 && abs(p->pitch_cd) <= 4500;
}

static bool apply_pose(const Packet *p, float dt)
{
    float yaw, pitch;
    if (!read_angle(GET_LOOK_YAW, &yaw) || !read_angle(GET_LOOK_PITCH, &pitch)) return false;
    const float rad = 0.0001745329252f; // pi / 18000
    // Limit catch-up after manual look, refocus or a lost face. Read the
    // actual angle each frame, so the turn stops at the requested position.
    float step = fminf(.05f, fmaxf(.001f, dt)) * 6.283185307f;
    // Crossing from one mirror to the other must pass through forward,
    // even when both user limits exceed 90 degrees.
    yaw = remainderf(yaw, 6.283185307f);
    float dx = -p->yaw_cd * rad - yaw;
    float dy = -p->pitch_cd * rad - pitch;
    yaw += fminf(step, fmaxf(-step, dx));
    pitch += fminf(step, fmaxf(-step, dy));
    uint64_t args[3] = {0}; // blend = 0; filtering is in the tracker
    memcpy(&args[0], &yaw, sizeof yaw);
    memcpy(&args[1], &pitch, sizeof pitch);
    return invoke(SET_LOOK_POSE, 3, args, 0, NULL);
}

static void VISE_CALL tick(void *user, double dt)
{
    (void)user;
    (void)dt;
    int64_t start = clock_now();
    Observation o = observe();
    Signals s = o.s;
    Packet p = read_packet(BRIDGE);
    const char *bridge = validate(&p, clock_now(), frequency);
    bool allowed = buttons_allowed(&s, &p, bridge);
    if (!pad_update(&p, allowed, gate(&o) == NULL) && !wheel_pad.failed) {
        wheel_pad.failed = true;
        log_line(VISE_LOG_ERROR, "GTA6Wheel: SDL wheel buttons unavailable, axes unaffected");
    }
    if (allowed && wheel_pad.ready) publish_buttons(host, wheel_pad.sent);
    bool keyboard = !bridge && p.magic == DRIVING_MAGIC && s.focus == 1 &&
        (down('A') || down('D') || down('W') || down('S'));
    const char *blocked = authorize(&o, &p, bridge, keyboard, host_pads);
    bool walking = allowed && o.valid_frame && on_foot(&s) && !keyboard &&
        wheel_pad.stick && !host_pads() && wheel_pad.host_open;
    // Include controller polling time in the same 100 ms freshness budget.
    int64_t now = clock_now();
    bridge = validate(&p, now, frequency);
    Frame frame = {.now=now, .measured=start, .frequency=frequency, .frame=o.frame,
        .vehicle=s.vehicle, .player=s.ped, .model=s.model, .character=s.character,
        .sample=p, .blocked=blocked};
    int64_t tick_interval = drive.previous ? now - drive.previous : 0;
    int64_t frame_interval = drive.previous ? now - drive.last_change : 0;
    bool new_frame = o.frame != drive.frame;
    const char *prior_timing = drive.timing;
    const char *state = step(&drive, &frame, direct, record);
    bool fresh = allowed && !bridge && o.valid_frame && !strcmp(drive.timing, "ok");
    bool can_look = look_allowed(&o, fresh);
    bool tracking = p.pad_magic == LOOK_MAGIC && can_look;
    if (!pad_look(&p, tracking))
        log_line(VISE_LOG_ERROR, "GTA6Wheel: camera axis unavailable");
    bool pose = pose_enabled(&p, can_look) && !(wheel_pad.sent >> 17);
    if (!pose) pose_status = 0;
    if (pose && new_frame && frame_interval > 0) {
        bool ok = apply_pose(&p, (float)frame_interval / frequency);
        if (!ok && pose_status != -1) log_line(VISE_LOG_ERROR, "GTA6Wheel: relative camera unavailable");
        pose_status = ok ? 1 : -1;
    }
    if (share_pressed(&share, &p, fresh && s.pause == 0 && s.playing == 1 &&
                      s.visible == 1 && s.gameplay == 1)) share_camera();
    if (!pad_walk(&p, s.ped, walking && fresh)) {
        log_line(VISE_LOG_ERROR, "GTA6Wheel: SDL walking unavailable");
    }
    if (walking && fresh) state = wheel_pad.walk_ready ? "on-foot" : "release-pedals-on-foot";
    publish(&drive, start, o.speed);
    if (!bridge) bridge = "fresh";
    if (last_state && !strcmp(drive.timing, prior_timing) && tick_interval <= frequency / 10 &&
        !strcmp(state, last_state) && !strcmp(bridge, last_bridge) &&
        p.session == last_session && !memcmp(&s, &previous, sizeof s) &&
        now - last_log < frequency) return;
    previous = s;
    last_state = state;
    last_bridge = bridge;
    last_session = p.session;
    last_log = now;
    log_line(VISE_LOG_INFO,
        "GTA6Wheel diagnostic qpc=%lld frame=%u state=%s timing=%s tickMs=%.1f frameMs=%.1f "
        "gate=%s focus=%d VISE=%d pause=%d loading=%d "
        "switch=%d cutscene=%d visible=%d gameplay=%d signedOnline=%d networked=%d "
        "character=%08x playing=%d avatar=%d inside=%d entering=%d seated=%d "
        "ped=%llx/%llx driver=%llx/%llx match=%d/%d vehicle=%llx/%llx model=%llx class=%d "
        "mps=%.3f stockSteer/Throttle/Brake=%.3f/%.3f/%.3f "
        "bridge=%s session=%llx profile=v%u-%08x deg=%u usb=%u ageMs=%.1f axes=%.3f/%.3f/%.3f "
        "sentSteer/Throttle=%.3f/%.3f padId=%u buttons=%06x brakeRoute=%s pedalLT=%.3f "
        "gasRoute=%s pedalRT=%.3f walk=%d/%d tracking=%d look=%d/%d pose=%d targetCd=%d/%d",
        now, o.frame, state, drive.timing, tick_interval*1000.0/frequency,
        frame_interval*1000.0/frequency, blocked ? blocked : "open",
        s.focus, s.overlay, s.pause, s.loading, s.switching, s.cutscene,
        s.visible, s.gameplay, s.online, s.networked, (unsigned)s.character, s.playing, s.avatar,
        s.inside, s.entering, s.seated, s.ped.a, s.ped.b, s.driver.a, s.driver.b,
        exists(s.ped) && exists(s.driver) && s.ped.a == s.driver.a,
        exists(s.ped) && exists(s.driver) && s.ped.b == s.driver.b,
        s.vehicle.a, s.vehicle.b, s.model, s.vehicle_class, o.speed,
        o.stock_steer, o.stock_throttle, o.stock_brake, bridge, p.session, p.version,
        p.fingerprint, p.degrees, p.usb, p.stamp > 0 ? (now - p.stamp)*1000.0/frequency : -1,
        p.steering, p.gas, p.brake, drive.active ? drive.last_steer : NAN,
        drive.active ? drive.last_throttle : NAN, wheel_pad.id, wheel_pad.sent,
        !drive.active || !drive.last_brake ? "idle" : wheel_pad.brake ? "L2" : "brake-axis",
        wheel_pad.brake, !drive.active ? "idle" : isnan(drive.last_throttle) ? "R2" : "direct",
        wheel_pad.gas, wheel_pad.walk_x, wheel_pad.walk_y, tracking || pose, wheel_pad.look_x, wheel_pad.look_y,
        pose, p.yaw_cd, p.pitch_cd);
}

VISE_PLUGIN_ENTRY(const vise_host_api_v1 *api, vise_plugin_info_v1 *info)
{
    if (!vise_host_compatible(api)) return VISE_ERR_ABI_MISMATCH;
    if (!info || (info->size && info->size < sizeof *info) || !api->log || !api->target_image ||
        !api->register_tick || !api->unregister_tick || !api->invoke_native || !api->is_menu_open)
        return VISE_ERR_INVALID_ARG;
    *info = (vise_plugin_info_v1){sizeof *info, VISE_ABI_MAJOR, VISE_ABI_MINOR,
                                 VIEW("GTA6Wheel"), VIEW(VERSION_STRING), VIEW("GTA6Wheel")};
    if (instance) return VISE_ERR_ALREADY_REGISTERED;
    host = api;
    vise_target_image_info_v1 image = {.size=sizeof image};
    if (api->target_image(api->ctx, &image) != VISE_OK ||
        !image.build.data || image.build.len != 7 || memcmp(image.build.data, "1.0.2.1", 7) ||
        !image.base_address || image.image_size != 184995840 || image.coff_timestamp != 0x6AF783D4) {
        log_line(VISE_LOG_ERROR, "GTA6Wheel blocked: unknown target, require 1.0.2.1");
        return VISE_ERR_NOT_SUPPORTED;
    }
    LARGE_INTEGER hz;
    if (!QueryPerformanceFrequency(&hz) || hz.QuadPart <= 0) return VISE_ERR_UNAVAILABLE;
    frequency = hz.QuadPart;
    HANDLE lock = CreateMutexW(NULL, FALSE, PLUGIN_MUTEX);
    if (!lock || GetLastError() == ERROR_ALREADY_EXISTS) {
        if (lock) CloseHandle(lock);
        log_line(VISE_LOG_ERROR, "GTA6Wheel blocked: plugin conflict");
        return VISE_ERR_ALREADY_REGISTERED;
    }
    instance = lock;
    drive = (Drive){0};
    share = (ShareKey){0};
    last_state = NULL;
    if (!open_telemetry(TELEMETRY))
        log_line(VISE_LOG_ERROR, "GTA6Wheel S3 telemetry unavailable, input only");
    vise_status_t status = api->register_tick(api->ctx, tick, NULL, &handle);
    if (status != VISE_OK || !vise_handle_valid(handle)) {
        close_telemetry();
        CloseHandle(instance);
        instance = NULL;
        log_line(VISE_LOG_ERROR, "GTA6Wheel blocked: registration failed");
        return status == VISE_OK ? VISE_ERR_UNAVAILABLE : status;
    }
    log_line(VISE_LOG_INFO, "GTA6Wheel " VERSION_STRING " ABI=%u.%u SDK=a3437279 game=1.0.2.1 QPC=%lld "
             "Diagnostics by default. Offline --drive starts with pedals released at any steering angle.",
             api->abi_major, api->abi_minor, frequency);
    return VISE_OK;
}

VISE_PLUGIN_SHUTDOWN(const vise_host_api_v1 *api)
{
    if (api != host || !instance) return;
    api->unregister_tick(api->ctx, handle);
    if (key_thread) {
        WaitForSingleObject(key_thread, INFINITE);
        CloseHandle(key_thread);
        key_thread = NULL;
    }
    pad_close();
    handle = (vise_handle_t){0};
    reset(&drive, "shutdown", record);
    close_telemetry();
    CloseHandle(instance);
    instance = NULL;
    host = NULL;
}
