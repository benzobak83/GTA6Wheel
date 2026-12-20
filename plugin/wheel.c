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
#define VERSION_STRING "0.13.0.2"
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
typedef struct {
    uint32_t magic;
    float rpm; // 0 when stopped. Missing data clears the entire extension.
} Engine;
static Engine sample_engine(Entity vehicle);
typedef struct {
    uint32_t magic;
    float value;
} Traction;
static Traction sample_traction(Entity vehicle);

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
    Engine engine;
    Traction traction;
} Telemetry;
_Static_assert(offsetof(Telemetry, motion) == 80 && offsetof(Telemetry, damage) == 112 &&
               offsetof(Telemetry, pose_magic) == 128 && offsetof(Telemetry, engine) == 136 &&
               offsetof(Telemetry, traction) == 144 && sizeof(Telemetry) == 152,
               "S3T1 + MOT1 + DMG1 + POS1 + RPM1 + TRC1");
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
    bool active = d && d->active && isfinite(mps) && mps >= 0;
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
        value.engine = sample_engine(d->trip.vehicle);
        value.traction = sample_traction(d->trip.vehicle);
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
static Packet snapshot(const Packet *view, size_t bytes, const Packet *previous)
{
    const volatile uint64_t *seq = &view->sequence;
    for (int attempt = 0; attempt < 128; attempt++) {
        uint64_t before = *seq;
        if (!before) return (Packet){0}; // explicitly revoked
        if (!(before & 1)) {
            Packet p = {0};
            MemoryBarrier();
            memcpy(&p, view, bytes);
            MemoryBarrier();
            if (before == p.sequence && before == *seq) return p;
        }
        YieldProcessor();
    }
    // A write is still in progress. Never extend the original 100 ms lifetime.
    uint64_t busy = *seq;
    if (previous && (busy & 1) && busy > previous->sequence &&
        *(const volatile uint64_t *)&view->session == previous->session && *seq == busy)
        return *previous;
    return (Packet){0};
}

static Packet read_packet(const char *name, const Packet *previous)
{
    Packet p = {0};
    HANDLE file = OpenFileMappingA(FILE_MAP_READ, FALSE, name);
    if (!file) return p;
    size_t bytes = sizeof p;
    const Packet *view = MapViewOfFile(file, FILE_MAP_READ, 0, 0, bytes);
    if (!view) {
        bytes = offsetof(Packet, fov_magic); // POS1 without FOV1
        view = MapViewOfFile(file, FILE_MAP_READ, 0, 0, bytes);
    }
    if (!view) {
        bytes = offsetof(Packet, pose_magic); // PAD1 and PAD2 before absolute tracking
        view = MapViewOfFile(file, FILE_MAP_READ, 0, 0, bytes);
    }
    if (!view) {
        bytes = offsetof(Packet, pad_magic); // legacy axis-only publisher
        view = MapViewOfFile(file, FILE_MAP_READ, 0, 0, bytes);
    }
    if (view) {
        p = snapshot(view, bytes, previous);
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

#include "fov.h"

// _GET_VEHICLE_WHEEL_TRACTION on 1.0.2.1 aggregates the whole vehicle.
// Log it for comparison only. Zero is ambiguous, even with a valid handle.
static Traction sample_traction(Entity vehicle)
{
    uint64_t args[] = {vehicle.a, vehicle.b}, value;
    if (!exists(vehicle) || !invoke(0x44D7211106D733B8ULL, 2, args, 1, &value)) return (Traction){0};
    Traction t = {.magic=0x31435254}; // TRC1
    memcpy(&t.value, &value, sizeof t.value);
    return t.value >= 0 && t.value <= 1 ? t : (Traction){0};
}

// VISE v0.9.1 engine_audio.hpp: on 1.0.2.1 GET_VEHICLE_ENVEFF_SCALE
// returns average engine speed in RPM. Gate it even during spin-down.
static Engine sample_engine(Entity vehicle)
{
    if (!exists(vehicle)) return (Engine){0};
    uint64_t args[] = {vehicle.a, vehicle.b}, value;
    int running = scalar(0xD33613CFE552CF8AULL, 2, args); // GET_IS_VEHICLE_ENGINE_RUNNING
    Engine engine = {.magic=0x314D5052}; // RPM1
    if (running == 0) return engine;
    if (running != 1 || !invoke(0xC69FD0AC27EBDCDCULL, 2, args, 1, &value)) return (Engine){0};
    memcpy(&engine.rpm, &value, sizeof engine.rpm);
    if (!(engine.rpm >= 0 && engine.rpm <= 20000)) return (Engine){0};
    return engine;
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

// Only walking yields to other controllers. Driving uses the wheel pad directly.
typedef struct {
    void (*lock)(void), (*unlock)(void), (*release)(void *);
    uint32_t *(*list)(int *);
    void *(*lookup)(uint32_t);
    int16_t (*axis)(void *, int);
    bool (*connected)(void *);
} Pads;

static const char *check_pads(const Pads *api, bool driving)
{
    wheel_pad.host_open = false;
    if (!api->lock || !api->unlock || !api->list || !api->release ||
        !api->lookup || !api->axis || !api->connected) return "pad-api-unavailable";
    api->lock();
    if (driving) {
        void *pad = wheel_pad.id ? api->lookup(wheel_pad.id) : NULL;
        wheel_pad.host_open = pad && api->connected(pad);
        api->unlock();
        return NULL;
    }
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

static const char *host_pads(bool driving)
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
    return check_pads(&api, driving);
}

static bool down(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }

// Vodka polls VK_F7 with GetAsyncKeyState every 8 ms. A window message
// or the gamepad's View button cannot toggle its first-person setting.
typedef struct {
    uint64_t session;
    uint32_t presses;
    bool armed, pending, used;
    int64_t pressed_at;
    uint32_t arrows, suppress;
} ShareKey;
static ShareKey share;
static HANDLE key_thread;

static bool share_pressed(ShareKey *key, const Packet *p, bool allowed)
{
    bool changed = ((p->presses ^ key->presses) & SHARE_BIT) != 0;
    bool fire = allowed && key->armed && p->session == key->session && changed;
    key->session = p->session;
    key->presses = p->presses;
    key->armed = allowed && !(p->held & SHARE_BIT);
    return fire;
}

static void camera_direction(Fov *f, const Packet *p, unsigned direction)
{
    switch (direction) {
    case 1: f->trim = min(f->trim + 2, 120 - p->base); f->stock = false; break;
    case 2: f->trim = max(f->trim - 2, 70 - p->base); f->stock = false; break;
    case 4: f->stock = true; break;
    case 8: f->stock = false; f->failed = false; f->trim = 0; break;
    }
}

#include "camera_hotkeys.h"

// Decide on release even while entering first person. A hold or chord
// must never turn into F7 if the cockpit is temporarily unavailable.
static bool camera_keys(ShareKey *key, Fov *f, const Packet *p, bool allowed, bool cockpit)
{
    const uint32_t mask = 15u << 11;
    bool same = key->session == p->session;
    uint32_t edge = (key->presses ^ p->presses) & mask;
    bool pressed = share_pressed(key, p, allowed);
    if (!same || !allowed) key->pending = false;
    key->suppress = same ? key->arrows & p->held : 0;
    if (pressed) {
        key->pending = true;
        key->used = false;
        key->pressed_at = p->stamp;
    }
    if (key->pending) {
        key->suppress |= (p->held & mask) | edge;
        if (key->suppress) key->used = true;
        if (cockpit) camera_direction(f, p, edge >> 11);
    }
    key->arrows = key->suppress & p->held;
    if (!key->pending || (p->held & SHARE_BIT)) return false;
    key->pending = false;
    return !key->used && p->stamp >= key->pressed_at &&
           p->stamp - key->pressed_at < p->frequency * 2 / 5;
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
#define SET_COCKPIT_POSE 0xE18B647351886512ULL
#define FIRST_PERSON_ACTIVE 0xE391F2AC5DB3E2CBULL

static bool direct_look;
static bool mouse_look, invert_mouse_y;
static float mouse_sensitivity;
static unsigned camera_trace_left;

// Vodka uses a flat bindings file next to the executable.
static bool mouse_config(void)
{
    wchar_t path[MAX_PATH];
    DWORD size = GetModuleFileNameW(NULL, path, MAX_PATH);
    if (!size || size >= MAX_PATH) return false;
    wchar_t *tail = wcsrchr(path, L'\\');
    if (!tail || tail - path + 1 + (sizeof L"bindings.ini" / sizeof(wchar_t)) > MAX_PATH) return false;
    wcscpy(tail + 1, L"bindings.ini");
    FILE *file = _wfopen(path, L"r");
    if (!file) return false;
    int native = 0, invert = 0;
    float sensitivity = 0;
    char line[512];
    while (fgets(line, sizeof line, file)) {
        if (sscanf(line, " NativeAim = %d", &native) == 1) continue;
        if (sscanf(line, " AimSensitivity = %f", &sensitivity) == 1) continue;
        sscanf(line, " InvertY = %d", &invert);
    }
    fclose(file);
    invert_mouse_y = invert != 0;
    mouse_sensitivity = sensitivity;
    return native == 1 && sensitivity >= .00005f && sensitivity <= .05f;
}

static struct {
    bool active;
    bool resting;
    int first;
    float yaw, pitch, measured;
    float yaw_rate, pitch_rate;
    Entity vehicle;
    uint64_t session;
    int16_t stick_x, stick_y;
    bool vertical;
    float return_time, return_duration, start_yaw, start_pitch;
    int mouse_x, mouse_y;
    bool predicting, horizontal;
    float predicted_yaw, smooth_yaw;
} view;

// The bridge drops pose packets while PS is held and during calibration.
// Only an explicit reset may take ownership from a manual camera on resume.
static struct {
    uint64_t session;
    float held;
    bool pending;
} mouse_reset;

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

// Exact critically damped response over one game frame. Carry velocity
// between samples so a repeated webcam target doesn't stop a pan abruptly.
static float follow_angle(float current, float target, float *rate, float dt)
{
    const float omega = 40.f;
    const float max_rate = 7.85398163f; // 450 degrees/s
    float error = current - target;
    float decay = expf(-omega * dt);
    float impulse = (*rate + omega * error) * dt;
    float next = target + (error + impulse) * decay;
    float speed = (*rate - omega * impulse) * decay;
    float step = max_rate * dt;
    next = current + fminf(step, fmaxf(-step, next - current));
    if ((next - target) * error <= 0.f || fabsf(next - target) < .00017f) {
        *rate = 0.f;
        return target;
    }
    *rate = fminf(max_rate, fmaxf(-max_rate, speed));
    return next;
}

static bool apply_pose(const Packet *p, Entity vehicle, float dt)
{
    float yaw, pitch;
    if (!read_angle(GET_LOOK_YAW, &yaw) || !read_angle(GET_LOOK_PITCH, &pitch)) return false;
    const float rad = 0.0001745329252f; // pi / 18000
    int first = scalar(FIRST_PERSON_ACTIVE, 0, NULL);
    if (first != 0 && first != 1) return false;
    if (!exists(vehicle)) return false;
    yaw = remainderf(yaw, 6.283185307f);
    view.measured = yaw;
    // Slew the last command, not the game's moving camera. A rear-facing
    // readback (including +/- pi wrap) must never seed a forward look.
    if (view.active && view.first == first && view.vehicle.a == vehicle.a && view.vehicle.b == vehicle.b) {
        // After one centred write let the cockpit follow the car naturally.
        // Reasserting zero every tick fights the game's steering motion.
        if (view.resting && !p->yaw_cd && !p->pitch_cd) return true;
        yaw = view.yaw;
        pitch = view.pitch;
    } else {
        view.yaw_rate = view.pitch_rate = 0;
        if (first || fabsf(yaw) > 11000 * rad) yaw = pitch = 0;
    }
    float elapsed = fminf(.05f, fmaxf(.001f, dt));
    // Crossing from one mirror to the other must pass through forward,
    // even when both user limits exceed 90 degrees.
    yaw = follow_angle(yaw, -p->yaw_cd * rad, &view.yaw_rate, elapsed);
    pitch = follow_angle(pitch, -p->pitch_cd * rad, &view.pitch_rate, elapsed);
    uint64_t args[3] = {0}; // No additional native blend.
    // On this build the cockpit native takes the offset directly. Adding
    // vehicle heading reproduced the course-dependent drift in vise.log.
    memcpy(&args[0], &yaw, sizeof yaw);
    memcpy(&args[1], &pitch, sizeof pitch);
    view.active = invoke(first ? SET_COCKPIT_POSE : SET_LOOK_POSE, 3, args, 0, NULL);
    view.resting = view.active && first && !p->yaw_cd && !p->pitch_cd && yaw == 0 && pitch == 0;
    view.first = first;
    view.vehicle = vehicle;
    view.yaw = yaw;
    view.pitch = pitch;
    return view.active;
}

// SDL right/down are positive. Game relative heading/pitch are left/up.
// Slow down before reaching the target, allowing one frame of stick latency.
static float stick_demand(float error, float motion, float dt, bool moving)
{
    const float degree = .01745329252f;
    if (fabsf(error) < (moving ? .8f : 2.f) * degree) return 0;
    float closing = fmaxf(0, copysignf(1.f, error) * motion);
    float remaining = fabsf(error) - closing * fminf(1.5f, .045f / dt);
    return copysignf(fmaxf(0, remaining - .6f * degree) / (38.f * degree), error);
}

// A weak stick can creep for seconds near zero. Finish a neutral return in
// bounded time, then leave normal suspension and steering movement alone.
static bool return_to_center(float yaw, float pitch, float dt)
{
    view.stick_x = view.stick_y = 0;
    if (view.resting) return true;
    if (!view.return_duration) {
        view.start_yaw = yaw;
        view.start_pitch = pitch;
        float distance = fmaxf(fabsf(yaw), view.vertical ? fabsf(pitch) : 0.f);
        view.return_duration = fminf(.26f, .085f + distance * .115f);
    }
    view.return_time += fminf(.05f, dt);
    float t = fminf(1.f, view.return_time / view.return_duration);
    float remaining = (1.f - t) * (1.f - t) * (1.f + 2.f * t);
    view.yaw = view.start_yaw * remaining;
    float elevation = view.vertical ? view.start_pitch * remaining : pitch;
    uint64_t args[3] = {0};
    memcpy(args, &view.yaw, sizeof(float));
    memcpy(args + 1, &elevation, sizeof(float));
    if (!invoke(view.first ? SET_COCKPIT_POSE : SET_LOOK_POSE, 3, args, 0, NULL)) return false;
    view.resting = t >= 1.f;
    if (view.resting) view.vertical = false;
    return true;
}

static bool aim_stick(const Packet *p, Entity vehicle, float dt)
{
    float yaw, pitch = 0;
    int first = scalar(FIRST_PERSON_ACTIVE, 0, NULL);
    if ((first != 0 && first != 1) || !exists(vehicle) || !read_angle(GET_LOOK_YAW, &yaw))
        return false;
    bool same = view.active && view.first == first && equal(view.vehicle, vehicle) &&
                view.session == p->session;
    if (!same) memset(&view, 0, sizeof view);
    bool vertical = p->pitch_cd || view.vertical;
    // Hysteresis keeps tiny filtered tails from restarting a finished return.
    int tolerance = view.resting || view.return_duration ? 100 : 35;
    bool neutral = abs(p->yaw_cd) <= tolerance && abs(p->pitch_cd) <= tolerance;
    if ((vertical || (neutral && !view.resting)) && !read_angle(GET_LOOK_PITCH, &pitch)) return false;
    yaw = remainderf(yaw, 6.283185307f);
    if (neutral) {
        view.active = true;
        view.first = first;
        view.session = p->session;
        view.vehicle = vehicle;
        view.measured = yaw;
        view.pitch = pitch;
        return return_to_center(yaw, pitch, dt);
    }
    view.return_duration = view.return_time = 0;
    view.resting = false;
    const float rad = .0001745329252f;
    float x = stick_demand(yaw + p->yaw_cd * rad,
        same ? remainderf(view.measured - yaw, 6.283185307f) : 0, dt, view.stick_x != 0);
    float y = vertical ? stick_demand(pitch + p->pitch_cd * rad,
        view.vertical ? view.pitch - pitch : 0, dt, view.stick_y != 0) : 0;
    // Compensate for the game's stick dead zone once, along the requested vector.
    float length = hypotf(x, y);
    float scale = length > 0 ? INT16_MAX * (.22f + .78f * fminf(1.f, length)) / length : 0;
    view.stick_x = (int16_t)lroundf(x * scale);
    view.stick_y = (int16_t)lroundf(y * scale);
    view.vertical = vertical;
    view.active = true;
    view.first = first;
    view.session = p->session;
    view.vehicle = vehicle;
    view.measured = yaw;
    view.pitch = pitch;
    view.yaw = -p->yaw_cd * rad;
    return true;
}

static int mouse_delta(float error, float dt, float limit)
{
    // Closed-loop motion with a speed cap. Never jump to an absolute pose.
    if (fabsf(error) < .006f) return 0;
    float move = error * (1.f - expf(-dt / .085f));
    float step = limit * dt;
    return (int)lroundf(fminf(step, fmaxf(-step, move)) / mouse_sensitivity);
}

static bool aim_mouse(const Packet *p, Entity vehicle, float dt)
{
    int first = scalar(FIRST_PERSON_ACTIVE, 0, NULL);
    float yaw, pitch = 0;
    if ((first != 0 && first != 1) || !exists(vehicle) || !read_angle(GET_LOOK_YAW, &yaw))
        return false;
    if (view.first != first || !equal(view.vehicle, vehicle) || view.session != p->session)
        memset(&view, 0, sizeof view);
    view.first = first;
    view.vehicle = vehicle;
    view.session = p->session;
    view.active = true;
    view.measured = remainderf(yaw, 6.283185307f);
    const float rad = .0001745329252f;
    bool center_x = abs(p->yaw_cd) <= (view.horizontal ? 35 : 100);
    bool center_y = abs(p->pitch_cd) <= (view.vertical ? 35 : 50);
    view.yaw = center_x ? 0 : -p->yaw_cd * rad;
    view.mouse_x = view.mouse_y = 0;
    if (mouse_reset.pending) {
        view.horizontal = view.vertical = true;
        mouse_reset.pending = false;
    }
    // Return only an axis the head actually moved. Pitch must not drag a
    // manual side view forward, including after releasing the D-pad.
    if (!center_x) view.horizontal = true;
    if (!center_y) view.vertical = true;
    if (view.vertical && !read_angle(GET_LOOK_PITCH, &pitch)) return false;
    view.pitch = pitch;
    dt = fminf(.045f, fmaxf(.001f, dt));
    // Cockpit readback includes car motion. Follow head changes immediately
    // using the counts already sent, and reconcile small discrepancies slowly.
    // Use live feedback for centering, large errors and third person.
    bool predict = first && !center_x;
    float yaw_estimate = view.measured;
    if (predict && view.predicting) {
        float drift = view.measured - view.predicted_yaw;
        // A hard switch to full feedback at .06 rad caused a correction
        // pulse each time a moving vehicle pulled the camera past it.
        // Blend continuously from filtered feedback to live readback.
        float blend = fminf(1.f, fmaxf(0.f, (fabsf(drift) - .03f) / .08f));
        yaw_estimate -= drift * (1.f - blend) * expf(-dt / .25f);
    }
    // Suppress alternating webcam corrections on a held view, without
    // delaying a deliberate turn or the return to neutral.
    float change = view.yaw - view.smooth_yaw;
    float fast = fminf(1.f, fmaxf(0.f, (fabsf(change) - .035f) / .07f));
    view.smooth_yaw = center_x ? 0 : view.yaw - change * (1.f - fast) * expf(-dt / .12f);
    if (view.horizontal) {
        view.mouse_x = mouse_delta(yaw_estimate - view.smooth_yaw, dt, center_x ? 3.3f : 4.5f);
        if (center_x && !view.mouse_x) view.horizontal = false;
    }
    view.predicted_yaw = yaw_estimate - view.mouse_x * mouse_sensitivity;
    view.predicting = predict;
    if (view.vertical) {
        view.mouse_y = mouse_delta(pitch + (center_y ? 0 : p->pitch_cd * rad), dt, 1.4f);
        if (invert_mouse_y) view.mouse_y = -view.mouse_y;
        if (!view.mouse_y && abs(p->pitch_cd) <= 35) view.vertical = false;
    }
    view.resting = !view.horizontal && !view.vertical;
    if (!view.mouse_x && !view.mouse_y) return true;
#ifdef GTA6WHEEL_MOCK
    return true;
#else
    DWORD pid = 0;
    HWND foreground = GetForegroundWindow();
    if (!foreground || !GetWindowThreadProcessId(foreground, &pid) || pid != GetCurrentProcessId())
        return false;
    INPUT move = {.type=INPUT_MOUSE};
    move.mi.dx = view.mouse_x;
    move.mi.dy = view.mouse_y;
    move.mi.dwFlags = MOUSEEVENTF_MOVE;
    return SendInput(1, &move, sizeof move) == 1;
#endif
}

static bool update_pose(const Packet *p, Entity vehicle, bool allowed, float frame_dt)
{
    if (mouse_look) {
        if (!allowed || mouse_reset.session != p->session || (p->held >> 17))
            memset(&mouse_reset, 0, sizeof mouse_reset);
        mouse_reset.session = p->session;
        if (allowed && (p->held & (1u << 5)) && !(p->held >> 17)) {
            mouse_reset.held += fminf(frame_dt, .05f);
            if (mouse_reset.held >= .75f) mouse_reset.pending = true;
        } else mouse_reset.held = 0;
    }
    if (!pose_enabled(p, allowed) || (wheel_pad.sent >> 17) ||
        (!direct_look && (!wheel_pad.stick || !wheel_pad.ready))) {
        // Release ownership without writing a centred pose over the game's camera.
        pose_status = 0;
        memset(&view, 0, sizeof view);
        return false;
    }
    if (!direct_look && view.active && (view.session != p->session || !equal(view.vehicle, vehicle)))
        memset(&view, 0, sizeof view);
    if (frame_dt > 0) {
        bool ok = direct_look ? apply_pose(p, vehicle, frame_dt) :
            mouse_look ? aim_mouse(p, vehicle, frame_dt) : aim_stick(p, vehicle, frame_dt);
        if (!ok) memset(&view, 0, sizeof view);
        if (!ok && pose_status != -1) log_line(VISE_LOG_ERROR, "GTA6Wheel: camera unavailable");
        pose_status = ok ? 1 : -1;
    }
    return true;
}

static void VISE_CALL tick(void *user, double dt)
{
    (void)user;
    (void)dt;
    int64_t start = clock_now();
    Observation o = observe();
    Signals s = o.s;
    static Packet previous_sample;
    Packet p = read_packet(BRIDGE, drive.active ? &previous_sample : NULL);
    const char *bridge = validate(&p, clock_now(), frequency);
    bool allowed = buttons_allowed(&s, &p, bridge);
    const char *blocked = gate(&o);
    bool driving_view = blocked == NULL;
    bool selected = cockpit_selected();
    if (!selected || (allowed && !fov_enabled(&p))) {
        fov.failed = false;
        fov.stock = false;
        fov.trim = 0;
    }
    bool cockpit = driving_view && selected && scalar(FIRST_PERSON_ACTIVE,0,NULL) == 1 &&
        (fov.anchor || (allowed && fov_enabled(&p)));
    bool camera_tap = camera_keys(&share, &fov, &p, allowed && s.pause == 0 &&
        s.playing == 1 && s.visible == 1 && s.gameplay == 1, cockpit);
    if (!pad_update(&p, allowed, driving_view, share.suppress) && !wheel_pad.failed) {
        wheel_pad.failed = true;
        log_line(VISE_LOG_ERROR, "GTA6Wheel: SDL wheel buttons unavailable, axes unaffected");
    }
    if (allowed && wheel_pad.ready) publish_buttons(host, wheel_pad.sent);
    if (driving_view && !bridge && p.magic == DRIVING_MAGIC) host_pads(true);
    bool walking = allowed && o.valid_frame && on_foot(&s) && wheel_pad.stick &&
        !down('A') && !down('D') && !down('W') && !down('S') &&
        !host_pads(false) && wheel_pad.host_open;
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
    if (drive.active) previous_sample = p;
    bool fresh = allowed && !bridge && o.valid_frame && !strcmp(drive.timing, "ok");
    bool can_look = look_allowed(&o, fresh);
    bool tracking = p.pad_magic == LOOK_MAGIC && can_look;
    bool pose = update_pose(&p, s.vehicle, can_look, new_frame ? (float)frame_interval / frequency : 0);
    bool head_stick = pose && view.active && !direct_look && !mouse_look;
    Packet look = p;
    if (head_stick) {
        look.pad_magic = LOOK_MAGIC;
        look.reserved = (uint16_t)view.stick_x | ((uint32_t)(uint16_t)view.stick_y << 16);
    }
    if (!pad_look(&look, tracking || head_stick)) {
        if (head_stick) {
            pose_status = -1;
            memset(&view, 0, sizeof view);
        }
        log_line(VISE_LOG_ERROR, "GTA6Wheel: camera axis unavailable");
    }

    if (!pad_walk(&p, s.ped, walking && fresh)) {
        log_line(VISE_LOG_ERROR, "GTA6Wheel: SDL walking unavailable");
    }
    if (walking && fresh) state = wheel_pad.walk_ready ? "on-foot" : "release-pedals-on-foot";
    publish(&drive, start, o.speed);
    bool interrupted = bridge && (!p.sequence || !strcmp(bridge,"stale-wheel"));
    bool eligible = cockpit && (interrupted || (allowed && !bridge)) &&
        scalar(0x46F61F889670BA90ULL,0,NULL) == 0; // IS_AIM_CAM_ACTIVE
    bool keyboard_chord = cockpit_hotkeys(&fov, &p, eligible && fresh && fov_enabled(&p),
                                          share.pending && (p.held & SHARE_BIT));
    if (keyboard_chord) share.used = true;
    if (camera_tap && fresh && !keyboard_chord) share_camera();
    fov_update(&fov,&p,s.vehicle,eligible,interrupted,o.speed,
               new_frame ? (double)frame_interval / frequency : 0,now);
    if (camera_trace_left && new_frame && pose && mouse_look && view.active) {
        --camera_trace_left;
        log_line(VISE_LOG_INFO,
            "GTA6Wheel camera-frame frame=%u qpc=%lld first=%d mps=%.2f targetCd=%d/%d "
            "yawReadRad=%.6f predictedRad=%.6f pitchRad=%.6f vertical=%d mouse=%d/%d resting=%d "
            "lens=%.4f",
            o.frame, start, view.first, o.speed, p.yaw_cd, p.pitch_cd,
            view.measured, view.predicted_yaw, view.pitch, view.vertical,
            view.mouse_x, view.mouse_y, view.resting,
            fov.angle);
    }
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
    float course = NAN;
    if (pose && telemetry && telemetry->active && telemetry->frame == o.frame) {
        float x = telemetry->motion.forward[0], y = telemetry->motion.forward[1];
        if (hypotf(x, y) > .1f) course = atan2f(-x, y);
    }
    log_line(VISE_LOG_INFO,
        "GTA6Wheel diagnostic qpc=%lld frame=%u state=%s timing=%s tickMs=%.1f frameMs=%.1f "
        "gate=%s focus=%d VISE=%d pause=%d loading=%d "
        "switch=%d cutscene=%d visible=%d gameplay=%d signedOnline=%d networked=%d "
        "character=%08x playing=%d avatar=%d inside=%d entering=%d seated=%d "
        "ped=%llx/%llx driver=%llx/%llx match=%d/%d vehicle=%llx/%llx model=%llx class=%d "
        "mps=%.3f stockSteer/Throttle/Brake=%.3f/%.3f/%.3f "
        "bridge=%s session=%llx profile=v%u-%08x deg=%u usb=%u ageMs=%.1f axes=%.3f/%.3f/%.3f "
        "sentSteer/Throttle=%.3f/%.3f padId=%u buttons=%06x brakeRoute=%s pedalLT=%.3f "
        "gasRoute=%s pedalRT=%.3f walk=%d/%d tracking=%d look=%d/%d pose=%d targetCd=%d/%d "
        "first=%d yawReadRad=%.3f yawSentRad=%.3f courseRad=%.3f resting=%d pitchRad=%.3f mouse=%d/%d fov=%.4f camera=%s",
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
        pose, p.yaw_cd, p.pitch_cd, view.first, view.measured, view.yaw, course, view.resting,
        view.pitch, view.mouse_x, view.mouse_y, fov.angle,
        wheel_pad.sent >> 17 ? "pov" : view.active ? (direct_look ? "head" : mouse_look ? "head-mouse" : "head-stick") :
        (wheel_pad.look_x || wheel_pad.look_y) ? "stick" : "game");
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
    wchar_t mode[2];
    direct_look = GetEnvironmentVariableW(L"GTA6WHEEL_DIRECT_LOOK", mode, 2) == 1 && mode[0] == L'1';
    mouse_look = !direct_look && mouse_config() &&
        !(GetEnvironmentVariableW(L"GTA6WHEEL_STICK_LOOK", mode, 2) == 1 && mode[0] == L'1');
    camera_trace_left = 0;
#ifndef GTA6WHEEL_MOCK
    // Opt in locally. Bound the trace even if the flag is left in place.
    wchar_t trace_path[MAX_PATH];
    DWORD len = GetEnvironmentVariableW(L"LOCALAPPDATA", trace_path, MAX_PATH);
    if (len && len < MAX_PATH-40) {
        wcscat(trace_path, L"\\GTA6Wheel\\camera-trace.flag");
        if (GetFileAttributesW(trace_path) != INVALID_FILE_ATTRIBUTES) camera_trace_left = 5400;
    }
#endif
    memset(&view, 0, sizeof view);
    pose_status = 0;
    drive = (Drive){0};
    share = (ShareKey){0};
    fov_init();
    log_line(VISE_LOG_INFO, "GTA6Wheel: dynamic FOV %s", fov.slot ? "available" : "unsupported host");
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
             "Diagnostics by default. Offline --drive applies the current wheel and pedal positions immediately.",
             api->abi_major, api->abi_minor, frequency);
    return VISE_OK;
}

VISE_PLUGIN_SHUTDOWN(const vise_host_api_v1 *api)
{
    if (api != host || !instance) return;
    api->unregister_tick(api->ctx, handle);
    stop_cockpit_hotkeys();
    fov_release(&fov);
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
