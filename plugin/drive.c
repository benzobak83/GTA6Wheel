#include "drive.h"
#include <math.h>
#include <stddef.h>

const char *validate(const Packet *p, int64_t now, int64_t frequency)
{
    if (!p->sequence || p->sequence & 1) return "bridge-missing-or-busy";
    if ((p->magic != DIAGNOSTIC_MAGIC && p->magic != DRIVING_MAGIC) || p->version != 1 || !p->session ||
        p->degrees < 40 || p->degrees > 2160 || p->usb > 1)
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
    d->applied_frame = false;
    return reason;
}

float travel(float v)
{
    return v <= 0.02f ? 0 : fminf(1, (v - 0.02f) / 0.98f);
}

const char *step(Drive *d, const Frame *f, Output output, Record record)
{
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
    // A long interval between frames doesn't invalidate the current observation.
    if (slow || (!next && (gap || late))) return reset(d, "stale-game", record);
    if (f->blocked) return reset(d, f->blocked, record);
    const char *error = validate(p, f->now, f->frequency);
    if (error) return reset(d, error, record);
    if (p->magic != DRIVING_MAGIC) return reset(d, "diagnostic-only", record);

    Trip *t = &d->trip;
    if (d->active) {
        if (!equal(t->vehicle, f->vehicle) || !equal(t->player, f->player) ||
            t->model != f->model || t->character != f->character)
            return reset(d, "vehicle-or-driver-change", record);
        if (p->session != t->session || p->fingerprint != t->profile)
            reset(d, "bridge-interrupted", record);
        else if (p->sequence < d->sequence || p->stamp < d->sample_time)
            return reset(d, "bridge-interrupted", record);
    }
    if (!next) return d->active ? "active" : "waiting-for-frame";
    if (!d->active) {
        *t = (Trip){.vehicle=f->vehicle, .player=f->player, .model=f->model,
                    .character=f->character, .session=p->session, .profile=p->fingerprint,
                    .started=f->now};
        d->active = true;
    }
    d->sequence = p->sequence;
    d->sample_time = p->stamp;

    float steer = copysignf(travel(fabsf(p->steering)), p->steering);
    float brake = travel(p->brake);
    float gas = brake > 0 ? 0 : travel(p->gas);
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
