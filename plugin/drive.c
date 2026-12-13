#include "drive.h"
#include <math.h>
#include <stddef.h>

const char *validate(const Packet *p, int64_t now, int64_t frequency)
{
    if (!p->sequence || p->sequence & 1) return "bridge-missing-or-busy";
    if ((p->magic != DIAGNOSTIC_MAGIC && p->magic != DRIVING_MAGIC) || p->version != 1 || !p->session ||
        p->degrees < 40 || p->degrees > 1080 || p->usb > 1)
        return "invalid-profile-or-protocol";
    if (frequency <= 0 || p->frequency != frequency || p->stamp <= 0 ||
        p->stamp > now || now - p->stamp > frequency / 10) return "stale-wheel";
    if (!isfinite(p->steering) || !isfinite(p->gas) || !isfinite(p->brake) ||
        fabsf(p->steering) > 1 || p->gas < 0 || p->gas > 1 || p->brake < 0 || p->brake > 1)
        return "invalid-axis";
    return NULL;
}

const char *reset(Drive *d, const char *reason, Record record)
{
    // Commands expire each frame. Never send a zero command to the old vehicle.
    if (d->active) record(&d->trip, reason);
    d->active = false;
    d->feedback_frame = false;
    d->applied_frame = false;
    d->eligible_since = 0;
    return reason;
}

float travel(float v)
{
    return v <= 0.02f ? 0 : fminf(1, (v - 0.02f) / 0.98f);
}

const char *step(Drive *d, const Frame *f, Output output, Record record)
{
    d->feedback_frame = false;
    d->applied_frame = false;
    const Packet *p = &f->sample;
    int64_t limit = f->frequency / 10;
    bool gap = d->previous && (f->now < d->previous || f->now - d->previous > limit);
    bool next = !d->previous || f->frame != d->frame;
    // Measure against the previous frame before advancing the timestamp.
    bool late = d->previous && f->now - d->last_change > limit;
    bool slow = f->measured <= 0 || f->measured > f->now || f->now - f->measured > limit;
    d->timing = gap ? "tick-gap" : late ? (next ? "frame-resumed" : "frame-frozen") :
                slow ? "slow-observation" : "ok";
    d->previous = f->now;
    d->frame = f->frame;
    if (next) d->last_change = f->now;
    if (gap || late || slow) return reset(d, "stale-game", record);
    if (f->blocked) return reset(d, f->blocked, record);
    const char *error = validate(p, f->now, f->frequency);
    if (error) return reset(d, error, record);
    if (p->magic != DRIVING_MAGIC) return reset(d, "diagnostic-only", record);

    Trip *t = &d->trip;
    if (!d->eligible_since) {
        *t = (Trip){.vehicle=f->vehicle, .player=f->player, .model=f->model,
                    .character=f->character, .session=p->session, .profile=p->fingerprint};
        d->eligible_since = f->now;
    } else {
        if (!equal(t->vehicle, f->vehicle) || !equal(t->player, f->player) ||
            t->model != f->model || t->character != f->character)
            return reset(d, "vehicle-or-driver-change", record);
        if (p->session != t->session || p->fingerprint != t->profile ||
            p->sequence < d->sequence || p->stamp < d->sample_time ||
            p->stamp - d->sample_time > limit)
            return reset(d, "bridge-interrupted", record);
    }
    d->sequence = p->sequence;
    d->sample_time = p->stamp;

    float steer = copysignf(travel(fabsf(p->steering)), p->steering);
    float brake = travel(p->brake);
    float gas = brake > 0 ? 0 : travel(p->gas);
    if (!d->active) {
        // Steering is an absolute position. A turned wheel must never lock out
        // a new pedal press after entering the car or returning from a pad.
        if (!next || p->stamp <= d->eligible_since) return "waiting-for-fresh-sample";
        // A validated driver can feel the wheel while drive inputs are still
        // interlocked. Never use held pedals to start applying throttle.
        if (!t->started) t->started = f->now;
        if (gas || brake) {
            d->feedback_frame = true;
            return "release-pedals";
        }
        d->active = true;
    }
    if (!next) return "active";
    // Negative THROTTLE means reverse drive. Keep the two pedals separate.
    Applied applied = output(f->vehicle, steer, gas, brake);
    if (applied == NO_AXES) return reset(d, "direct-failed", record);
    t->left = fminf(t->left, steer);
    t->right = fmaxf(t->right, steer);
    if (applied != BOTH_AXES && applied != STEERING_WITH_PAD_TRIGGERS)
        return reset(d, "direct-failed", record);
    d->applied_frame = true;
    d->last_steer = steer;
    d->last_throttle = applied == BOTH_AXES ? gas : NAN;
    d->last_brake = brake;
    t->gas = fmaxf(t->gas, gas);
    t->brake = fmaxf(t->brake, brake);
    return "active";
}
