#pragma once
#include <stdint.h>
#include <stdbool.h>

// Shared with DriveBridge.cs. Times are Windows QPC ticks.
#define DIAGNOSTIC_MAGIC 0x31573253u
#define DRIVING_MAGIC 0x31443253u
typedef struct {
    uint64_t sequence;
    uint32_t magic, version;
    uint64_t session;
    int64_t stamp, frequency;
    float steering, gas, brake;
    uint32_t degrees, usb, fingerprint;
    uint32_t pad_magic, held, presses, reserved;
    uint32_t pose_magic;
    int16_t yaw_cd, pitch_cd; // centidegrees, right/down positive
    uint32_t fov_magic;
    uint8_t base, peak;
    uint16_t start_kmh, end_kmh, smooth_ms;
} Packet;
_Static_assert(sizeof(Packet) == 104, "S2W1 + PAD1 + POS1 + FOV1");
#define FOV_MAGIC 0x31564f46u // horizontal, 16:9
#define POSE_MAGIC 0x31534F50u
#define PAD_MAGIC 0x31444150u
#define LOOK_MAGIC 0x32444150u // PAD2: reserved holds signed right X/Y, low word first

typedef struct { uint64_t a, b; } Entity;
static inline bool exists(Entity x) { return x.a || x.b; }
static inline bool equal(Entity x, Entity y) { return x.a == y.a && x.b == y.b; }

typedef struct {
    Entity vehicle, player;
    uint64_t model, session;
    int character;
    uint32_t profile;
    float left, right, gas, brake;
    int64_t started;
} Trip;

typedef struct {
    Trip trip;
    int64_t previous, last_change, sample_time;
    uint32_t frame;
    uint64_t sequence;
    bool active, applied_frame;
    float last_steer, last_throttle, last_brake;
    const char *timing;
} Drive;

typedef struct {
    int64_t now, measured, frequency;
    uint32_t frame;
    Entity vehicle, player;
    uint64_t model;
    int character;
    const char *blocked;
    Packet sample;
} Frame;

typedef enum { NO_AXES, STEERING_ONLY, BOTH_AXES, STEERING_WITH_PAD_TRIGGERS } Applied;
typedef Applied (*Output)(Entity, float steering, float gas, float brake);
typedef void (*Record)(const Trip *, const char *reason);
const char *validate(const Packet *, int64_t now, int64_t frequency);
float travel(float value);
const char *step(Drive *, const Frame *, Output, Record);
const char *reset(Drive *, const char *reason, Record);
