#include "wheel.c"
#include <stdlib.h>

#define CHECK(x) do { if (!(x)) { fprintf(stderr,"FAIL line %d: %s\n",__LINE__,#x); exit(1); } } while (0)

static vise_tick_fn registered;
static int logs, commands, summaries;
static bool bad_image, short_driver, passenger;
static uint32_t failed_axis, frame_number = 42;
static float steer, throttle, brake_axis;
static int brake_commands;
static Trip summary;
static char message[1200];
static bool expect_revoked;
static bool short_vector;
static int motion_reads;
static int mock_class = 1, mock_car, model_checks;
static bool bad_damage;
static int engine_running = 1, rpm_reads;
static float engine_rpm = 4250.5f;
static int traction_reads;
static float wheel_traction = .625f;
static uint64_t mock_model = 0xFEED12341234;
static float camera_yaw, camera_pitch;
static float nose[3] = {0, 1, 0};
static int camera_writes;
static bool testing_pose;
static int first_person;

static void logger(void *u, vise_log_level_t level, vise_str_view_t msg)
{
    (void)u; (void)level;
    if (expect_revoked) CHECK(telemetry && !telemetry->active);
    CHECK(msg.len < sizeof message);
    memcpy(message, msg.data, msg.len);
    message[msg.len] = 0;
    logs++;
}

static vise_status_t target(void *u, vise_target_image_info_v1 *image)
{
    (void)u;
    CHECK(image->size == sizeof *image);
    image->build = VIEW("1.0.2.1");
    image->image_size = 184995840;
    image->base_address = 1;
    image->coff_timestamp = bad_image ? 0 : 0x6AF783D4;
    return VISE_OK;
}

static vise_status_t reg(void *u, vise_tick_fn fn, void *data, vise_handle_t *token)
{
    (void)u;
    CHECK(!registered && !data);
    registered = fn;
    token->id = 4;
    return VISE_OK;
}

static vise_status_t unreg(void *u, vise_handle_t token)
{
    (void)u;
    CHECK(token.id == 4 && registered);
    registered = NULL;
    return VISE_OK;
}

static vise_status_t menu(void *u, int32_t *open)
{
    (void)u;
    *open = 0;
    return VISE_OK;
}

static vise_status_t native(void *u, uint64_t hash, vise_native_ctx_v1 *c)
{
    (void)u;
    CHECK(c->size == sizeof *c);
    uint64_t *a = c->args, *r = c->returns;
    c->return_count = 1;
    switch (hash) {
    case FIRST_PERSON_ACTIVE:
        CHECK(testing_pose && c->arg_count == 0);
        r[0] = first_person;
        break;
    case GET_LOOK_YAW:
    case GET_LOOK_PITCH:
        CHECK(testing_pose && c->arg_count == 0);
        memcpy(r, hash == GET_LOOK_YAW ? &camera_yaw : &camera_pitch, sizeof(float));
        break;
    case SET_COCKPIT_POSE:
    case SET_LOOK_POSE:
        CHECK(hash == (first_person ? SET_COCKPIT_POSE : SET_LOOK_POSE));
        CHECK(testing_pose && c->arg_count == 3 && !a[2]);
        memcpy(&camera_yaw, a, sizeof(float));
        memcpy(&camera_pitch, a + 1, sizeof(float));
        camera_writes++;
        c->return_count = 0;
        break;
    case 0x030EFF3E882056A7: r[0] = frame_number; break;
    case 0x720E1FEEB8C2F549:
    case 0x6F9A64F38E2B40A7:
    case 0xAD6886E212DF34E0:
    case 0x5729033625EDA6F2:
    case 0x68F3A3FA45CE9514:
    case 0xE77C20FCE7C8AA9F:
    case 0xB8623387387D86A6:
    case 0xA8DDB87144F9D4D4: r[0] = 0; break;
    case 0x93551A734004CA67:
    case 0x6BB683FC651CCE47:
        CHECK(c->arg_count == 1 && !a[0]);
        r[0] = hash == 0x93551A734004CA67 ? 1 : 0x072B3FF4;
        break;
    case 0x0430B50DC8065BD9:
    case 0xB7CB1BED799F158E:
    case 0xE2DA35F466854298:
    case 0x124601077D955A79:
    case 0xD1F0E9882BD42914: r[0] = 1; break;
    case 0xB9A1D69F41F0839E: r[0] = mock_class; break;
    case 0x6DEF2C9A2589560C: r[0] = mock_model; break;
    case 0x53852E42645E00E9ULL:
        CHECK(c->arg_count == 1 && a[0] == mock_model);
        model_checks++;
        if (mock_car == -1) return VISE_ERR_UNAVAILABLE;
        r[0] = mock_car;
        break;
    case 0x5ACC207E04945AEF: r[0] = 0x41200000; break;
    case 0xD33613CFE552CF8AULL:
        CHECK(c->arg_count == 2 && a[0] == 20 && a[1] == 21);
        if (engine_running < 0) return VISE_ERR_UNAVAILABLE;
        r[0] = engine_running;
        break;
    case 0x44D7211106D733B8ULL:
        CHECK(c->arg_count == 2 && a[0] == 20 && a[1] == 21);
        traction_reads++;
        if (wheel_traction < 0) return VISE_ERR_UNAVAILABLE;
        memcpy(r, &wheel_traction, sizeof wheel_traction);
        break;
    case 0xC69FD0AC27EBDCDCULL:
        CHECK(c->arg_count == 2 && a[0] == 20 && a[1] == 21 && engine_running == 1);
        rpm_reads++;
        memcpy(r, &engine_rpm, sizeof engine_rpm);
        break;
    case 0x38B06F0020E78AE1ULL:
        CHECK(c->arg_count == 2 && a[0] == 20 && a[1] == 21);
        r[0] = bad_damage ? 2 : 1;
        break;
    case 0x81CC3E91BDEEC47AULL:
        CHECK(c->arg_count == 2 && a[0] == 20 && a[1] == 21);
        r[0] = bad_damage ? 0x7FC00000 : 0x3F400000;
        break;
    case 0x0522993D57192214ULL:
        CHECK(c->arg_count == 4 && a[0] == 20 && a[1] == 21 && !a[3]);
        CHECK(a[2] <= 1 || a[2] == 4 || a[2] == 5);
        if (bad_damage) return VISE_ERR_UNAVAILABLE;
        r[0] = a[2] == 1 || a[2] == 4;
        break;
    case 0xA44F6468DBED263FULL:
        CHECK(c->arg_count == 2 && a[0] == 20 && a[1] == 21);
        c->return_count = 2;
        memcpy(r, nose, 12);
        motion_reads++;
        break;
    case 0x95BE623A0D24F67EULL:
        CHECK(c->arg_count == 3 && a[0] == 20 && a[1] == 21 && !a[2]);
        c->return_count = short_vector ? 1 : 2;
        memcpy(r, (float[]){-3.5f,12,0}, 12);
        break;
    case 0xD69AB11FF2A2EE6AULL:
        CHECK(c->arg_count == 2 && a[0] == 20 && a[1] == 21);
        r[0] = 1;
        break;
    case 0x6471F11FF69D8A77: c->return_count = 2; r[0] = 10; r[1] = 11; break;
    case 0xE5D157829F6B52FE:
        CHECK(c->arg_count == 3 && a[0] == 10 && a[1] == 11 && !a[2]);
        c->return_count = 2; r[0] = 20; r[1] = 21; break;
    case 0x8F49AC9944BF22DD:
        CHECK(c->arg_count == 3 && a[0] == 20 && a[1] == 21 && a[2] == UINT64_MAX);
        c->return_count = short_driver ? 1 : 2;
        r[0] = 10; r[1] = passenger ? 12 : 11; break;
    case GET_FLOAT:
        CHECK(c->arg_count == 4 && a[3] && !passenger && !short_driver);
        *(uint64_t *)(uintptr_t)a[3] = 0xBF000000;
        r[0] = 1; break;
    case SET_FLOAT:
        CHECK(c->arg_count == 5 && a[0] == 20 && a[1] == 21 && !a[4]);
        if (a[2] == BRAKE) {
            CHECK(throttle == 0);
            memcpy(&brake_axis, &a[3], 4);
            CHECK(brake_axis > 0 && brake_axis <= 1);
            brake_commands++;
            if (a[2] == failed_axis) return VISE_ERR_UNAVAILABLE;
            break;
        }
        CHECK(a[2] == STEERING || a[2] == THROTTLE);
        if (!wheel_pad.stick) CHECK(a[2] == (commands % 2 == 0 ? STEERING : THROTTLE));
        memcpy(a[2] == STEERING ? &steer : &throttle, &a[3], 4);
        if (a[2] == THROTTLE) CHECK(throttle >= 0 && throttle <= 1);
        commands++;
        if (a[2] == failed_axis) return VISE_ERR_UNAVAILABLE;
        break;
    default: CHECK(false); // Any other native, including override or camera input.
    }
    return VISE_OK;
}

static vise_host_api_v1 mock = {
    .size=sizeof mock, .abi_major=1, .abi_minor=5, .log=logger, .register_tick=reg,
    .unregister_tick=unreg, .target_image=target, .is_menu_open=menu, .invoke_native=native
};

static void plugin_test(const char *path)
{
    HMODULE module = LoadLibraryA(path);
    CHECK(module);
    vise_plugin_entry_fn init = (vise_plugin_entry_fn)(void *)GetProcAddress(module, "vise_plugin_init");
    vise_plugin_shutdown_fn shutdown = (vise_plugin_shutdown_fn)(void *)GetProcAddress(module, "vise_plugin_shutdown");
    CHECK(init && shutdown);
    vise_plugin_info_v1 info = {0};
    mock.abi_minor = 4;
    CHECK(init(&mock, &info) == VISE_ERR_ABI_MISMATCH);
    mock.abi_minor = 5;
    bad_image = true;
    CHECK(init(&mock, &info) == VISE_ERR_NOT_SUPPORTED && !registered);
    bad_image = false;
    CHECK(init(&mock, &info) == VISE_OK && registered);
    CHECK(init(&mock, &info) == VISE_ERR_ALREADY_REGISTERED);
    registered(NULL, .016);
    CHECK(strstr(message, "match=1/1") && strstr(message, "mps=10.000"));
    passenger = true;
    registered(NULL, .016);
    CHECK(strstr(message, "match=1/0"));
    passenger = false;
    short_driver = true;
    registered(NULL, .016);
    CHECK(strstr(message, "match=0/0"));
    short_driver = false;
    CHECK(!commands && logs >= 5);
    shutdown(&mock);
    CHECK(!registered);
    FreeLibrary(module);
}

static void ended(const Trip *t, const char *reason)
{
    CHECK(reason && *reason);
    summary = *t;
    summaries++;
}

static void diagnostic_timing_test(void)
{
    LARGE_INTEGER hz;
    CHECK(QueryPerformanceFrequency(&hz));
    host = &mock;
    frequency = hz.QuadPart;
    tick(NULL, 0);
    CHECK(strstr(message, "timing=ok"));
    // Keep all eligibility signals blocked and identical, well inside the log throttle.
    drive.previous -= frequency / 5;
    drive.last_change -= frequency / 5;
    tick(NULL, 0);
    CHECK(strstr(message, "state=stale-game timing=tick-gap") && strstr(message, "gate="));
    tick(NULL, 0);
    CHECK(strstr(message, "timing=frame-frozen"));
    frame_number++;
    tick(NULL, 0);
    CHECK(strstr(message, "timing=frame-resumed"));
    tick(NULL, 0);
    CHECK(strstr(message, "timing=ok") && !commands);
}

static const char *advance(Drive *d, Frame *f)
{
    f->now += 15;
    f->frame++;
    f->measured = f->now - 2;
    f->sample.stamp = f->now - 1;
    f->sample.sequence += 2;
    return step(d, f, direct, ended);
}

static void telemetry_test(void)
{
    char name[80];
    snprintf(name, sizeof name, "Local\\GTA6Wheel.S3.Test.%lu", GetCurrentProcessId());
    CHECK(open_telemetry(name));
    host = &mock;
    frequency = 1000;
    game = 900;
    Drive d = {0};
    // Pickup rejected in the 0.5.0 drive log. Reproduce the class, model and
    // steering input through the real gate, both axis writes and S3 publication.
    mock_class = 29;
    mock_model = 0x65a46d35b8a9cfadULL;
    Observation o = observe();
    o.s.focus = 1;
    CHECK(!gate(&o));
    Frame f = {.now=1000, .frequency=frequency, .vehicle=o.s.vehicle, .player=o.s.ped, .model=o.s.model,
        .blocked=gate(&o),
        .sample={.magic=DRIVING_MAGIC, .version=1, .session=77, .frequency=frequency,
                 .degrees=900, .fingerprint=123, .steering=1}};
    publish(&d, f.measured, 1);
    CHECK(!telemetry->active && !motion_reads && !telemetry->motion.magic);
    f.sample.steering = -.069f;
    advance(&d, &f);
    CHECK(d.active && d.applied_frame && steer < 0 && throttle == 0);
    publish(&d, f.measured, 2);
    CHECK(telemetry->active && telemetry->frame == f.frame && telemetry->stamp == f.measured);
    CHECK(telemetry->mps == 2 && telemetry->bridge == 77 && telemetry->profile == 123 &&
          telemetry->trip == d.trip.started && telemetry->game == 900);
    Telemetry old = *telemetry;
    CHECK(old.engine.magic == 0x314D5052 && old.engine.rpm == 4250.5f && rpm_reads == 1);
    CHECK(old.traction.magic == 0x31435254 && old.traction.value == .625f && traction_reads == 1);
    CHECK(old.damage.magic == 0x31474D44 && old.damage.tyres == 6 &&
          old.damage.collision == 1 && old.damage.health == .75f);
    bad_damage = true;
    Damage missing = sample_damage(f.vehicle);
    CHECK(missing.tyres == -1 && missing.collision == -1 && missing.health == -1);
    bad_damage = false;
    CHECK(motion_reads == 1 && old.motion.magic == 0x31544F4D && old.motion.all_wheels == 1);
    CHECK(old.motion.forward[1] == 1 && old.motion.velocity[0] == -3.5f);
    f.frame--;
    CHECK(!strcmp(advance(&d, &f), "active"));
    publish(&d, f.measured, 3);
    CHECK(!memcmp(&old, telemetry, sizeof old) && motion_reads == 1 && rpm_reads == 1);
    CHECK(traction_reads == 1);
    wheel_traction = NAN;
    CHECK(!sample_traction(f.vehicle).magic);
    wheel_traction = 1.1f;
    CHECK(!sample_traction(f.vehicle).magic);
    wheel_traction = -1;
    CHECK(!sample_traction(f.vehicle).magic);
    wheel_traction = 0;
    CHECK(sample_traction(f.vehicle).magic == 0x31435254);
    wheel_traction = .625f;
    engine_running = 0;
    Engine stopped = sample_engine(f.vehicle);
    CHECK(stopped.magic == 0x314D5052 && stopped.rpm == 0 && rpm_reads == 1);
    engine_running = -1;
    CHECK(!sample_engine(f.vehicle).magic);
    engine_running = 1;
    engine_rpm = NAN;
    CHECK(!sample_engine(f.vehicle).magic);
    engine_rpm = -1;
    CHECK(!sample_engine(f.vehicle).magic);
    engine_rpm = 4250.5f;
    failed_axis = THROTTLE;
    advance(&d, &f);
    publish(&d, f.measured, 4);
    CHECK(!telemetry->active && !telemetry->stamp && !(telemetry->sequence & 1) &&
          !telemetry->motion.magic && !telemetry->damage.magic && !telemetry->engine.magic &&
          !telemetry->traction.magic);
    failed_axis = 0;
    advance(&d, &f);
    advance(&d, &f);
    short_vector = true;
    publish(&d, f.measured, 4);
    short_vector = false;
    CHECK(telemetry->active && telemetry->trip != old.trip && !telemetry->motion.magic);
    reset(&d, "pause", record);
    f.sample.gas = .8f;
    int before = commands;
    CHECK(!strcmp(advance(&d, &f), "active"));
    publish(&d, f.measured, 5);
    old = *telemetry;
    CHECK(old.active && old.mps == 5 && d.active && commands == before + 2 && throttle > .79f);
    f.frame--;
    advance(&d, &f);
    publish(&d, f.measured, 6);
    CHECK(!memcmp(&old, telemetry, sizeof old));
    f.sample.gas = 0;
    CHECK(!strcmp(advance(&d, &f), "active"));
    publish(&d, f.measured, 7);
    CHECK(telemetry->active && telemetry->trip == old.trip && commands == before + 4);
    expect_revoked = true;
    reset(&d, "test", record);
    CHECK(!telemetry->active);
    expect_revoked = false;
    close_telemetry();
}

static void drive_test(void)
{
    host = &mock;
    Observation o = observe();
    o.s.focus = 1;
    CHECK(o.stock_throttle == -.5f);
    CHECK(!gate(&o));
    Drive d = {0};
    Frame f = {.now=1000, .frequency=1000, .vehicle=o.s.vehicle, .player=o.s.ped, .model=o.s.model,
        .sample={.magic=DRIVING_MAGIC,.version=1,.session=5,.frequency=1000,.degrees=900,.gas=.2f}};
    advance(&d, &f);
    CHECK(d.active && commands == 2 && throttle > .18f);
    f.sample.gas = 0;
    f.sample.steering = .02f;
    advance(&d, &f);
    CHECK(d.active && commands == 4 && !steer && !throttle);

    float prior = -1;
    for (int i = -100; i <= 100; i++) {
        f.sample.steering = i / 100.f;
        advance(&d, &f);
        CHECK(steer >= prior && steer >= -1 && steer <= 1);
        prior = steer;
    }
    CHECK(steer == 1);
    f.sample.steering = 0;
    f.sample.gas = .51f;
    advance(&d, &f);
    CHECK(fabsf(throttle - .5f) < .001f);
    f.sample.gas = 0;
    f.sample.brake = .51f;
    advance(&d, &f);
    CHECK(!throttle && fabsf(brake_axis - .5f) < .001f && brake_commands == 1);
    f.sample.gas = .51f;
    f.sample.brake = 1;
    advance(&d, &f);
    CHECK(!throttle && brake_axis == 1 && brake_commands == 2);
    f.sample.brake = .02f;
    advance(&d, &f);
    CHECK(throttle > 0);
    int prior_count = commands;
    f.vehicle.b++;
    advance(&d, &f);
    CHECK(!d.active && commands == prior_count && summaries == 1);
    CHECK(summary.vehicle.b == 21 && summary.model == f.model);
    CHECK(summary.left == -1 && summary.right == 1 && summary.gas > .49f && summary.brake == 1);
    f.vehicle.b--;
    advance(&d, &f);
    CHECK(d.active && throttle > .49f);
    f.sample.gas = 0;
    advance(&d, &f);
    CHECK(d.active);

#define BLOCK(field,value) do { \
    Observation changed = o; changed.field = (value); \
    f.blocked = gate(&changed); CHECK(f.blocked); \
    int n = commands; advance(&d, &f); CHECK(!d.active && n == commands); \
    f.blocked = NULL; advance(&d, &f); CHECK(d.active); \
    advance(&d, &f); CHECK(d.active); \
} while (0)
    BLOCK(s.focus,0); BLOCK(s.overlay,1); BLOCK(s.pause,1); BLOCK(s.pause,-1);
    BLOCK(s.cutscene,1); BLOCK(s.visible,0); BLOCK(s.gameplay,0); BLOCK(s.switching,1);
    BLOCK(s.online,1); BLOCK(s.networked,-1); BLOCK(s.character,0); BLOCK(s.loading,1);
    BLOCK(s.entering,1); BLOCK(s.seated,0); BLOCK(s.inside,0); BLOCK(s.playing,0);
    BLOCK(s.avatar,1); BLOCK(s.avatar,-1); BLOCK(s.vehicle_class,-1);
    BLOCK(stock_steer,NAN); BLOCK(stock_throttle,INFINITY); BLOCK(stock_brake,-1.1f);
    BLOCK(s.driver.a,99); BLOCK(s.driver.b,99); BLOCK(s.vehicle_class,8);
    BLOCK(s.model,0); BLOCK(speed,NAN); BLOCK(valid_frame,false);
#undef BLOCK
    Packet valid = f.sample;
    valid.degrees = 2160;
    CHECK(!validate(&valid,f.now,f.frequency));
#define INVALID(field,value) do { \
    Packet bad = valid; bad.field = (value); CHECK(validate(&bad,f.now,f.frequency)); \
} while (0)
    INVALID(sequence,1); INVALID(sequence,0); INVALID(stamp,f.now-101); INVALID(stamp,f.now+1);
    INVALID(frequency,10); INVALID(version,2); INVALID(magic,1); INVALID(gas,1.1f);
    INVALID(degrees,39); INVALID(degrees,2161);
    INVALID(steering,NAN); INVALID(steering,1.1f); INVALID(brake,-.1f); INVALID(gas,INFINITY);
#undef INVALID
    f.sample.gas = 1;
    f.sample.steering = -.51f;
    int64_t trip = d.trip.started;
    f.now += 101;
    advance(&d, &f);
    CHECK(d.active && d.trip.started == trip && throttle == 1 && steer < -.49f);
    f.sample.session++;
    advance(&d, &f);
    CHECK(d.active && d.trip.session == f.sample.session && throttle == 1);
    for (int i=0; i<10; i++) { f.frame--; advance(&d, &f); }
    CHECK(!d.active);
    CHECK(!strcmp(advance(&d, &f), "active") && throttle == 1);
    int before = commands;
    f.now += 55; f.frame--;
    advance(&d, &f);
    CHECK(d.active && commands == before);
    f.now += 55;
    CHECK(!strcmp(advance(&d, &f), "active"));
    CHECK(!strcmp(d.timing, "frame-resumed") && commands == before + 2);
    Packet busy = f.sample;
    busy.sequence++;
    busy.gas = 0;
    Packet cached = snapshot(&busy, sizeof busy, &f.sample);
    CHECK(cached.gas == 1 && cached.stamp == f.sample.stamp);
    CHECK(validate(&cached, f.now + 101, f.frequency));
    Frame collision = f;
    collision.frame++;
    collision.sample = cached;
    CHECK(!strcmp(step(&d, &collision, direct, ended), "active") && throttle == 1);
    collision.frame++;
    collision.now += 101;
    collision.measured = collision.now;
    CHECK(!strcmp(step(&d, &collision, direct, ended), "stale-wheel") && !d.active);
    f.now = collision.now;
    f.frame = collision.frame;
    CHECK(!strcmp(advance(&d, &f), "active") && throttle == 1);
    busy.session++;
    CHECK(!snapshot(&busy, sizeof busy, &f.sample).sequence);
    busy = f.sample;
    busy.sequence = 0;
    CHECK(!snapshot(&busy, sizeof busy, &f.sample).sequence);
    f.sample.sequence = 0;
    step(&d, &f, direct, ended);
    CHECK(!d.active);
    f.sample.gas = 0;
    f.sample.steering = 0;
    advance(&d, &f);
    CHECK(d.active);
    failed_axis = THROTTLE;
    f.sample.steering = -1;
    f.sample.gas = 1;
    CHECK(!strcmp(advance(&d, &f), "direct-failed"));
    CHECK(!d.active && summary.left == -1 && summary.gas == 0);
    f.sample.steering = f.sample.gas = 0;
    failed_axis = 0;
    advance(&d, &f); advance(&d, &f);
    CHECK(d.active);
    failed_axis = STEERING;
    f.sample.steering = 1;
    advance(&d, &f);
    CHECK(!d.active && summary.right == 0);
}

static void vehicle_class_test(void)
{
    host = &mock;
    mock_model = 0x65a46d35b8a9cfadULL;
    for (int id = -1; id <= 30; id++) {
        mock_class = id;
        for (mock_car = -1; mock_car <= 1; mock_car++) {
            int before = model_checks;
            Observation o = observe();
            o.s.focus = 1;
            bool conditional = id >= 24 && id <= 27;
            CHECK(model_checks == before + conditional);
            bool blocked = id < 0 || id >= 30 || id == 8 || (id >= 13 && id <= 16) || id == 21 ||
                           (conditional && mock_car != 1);
            const char *reason = gate(&o);
            if (blocked) CHECK(reason && !strcmp(reason, "unsupported-car"));
            else CHECK(!reason);
        }
    }
    mock_class = 1;
    mock_model = 0xFEED12341234;
}

static int16_t axes[6];
static int held, pad_count;
static bool missing;
static uint32_t ids[] = {7, 0};
static void lock_pads(void) { CHECK(!held); held++; }
static void unlock_pads(void) { CHECK(held == 1); held--; }
static uint32_t *list_pads(int *count) { CHECK(held); *count = pad_count; return ids; }
static void release_pads(void *list) { CHECK(held && list == ids); }
static void *lookup_pad(uint32_t id) { CHECK(held && id == 7); return missing ? NULL : axes; }
static bool connected_pad(void *pad) { CHECK(held && pad == axes); return true; }
static int16_t read_axis(void *pad, int i) { CHECK(held && pad == axes && i >= 0 && i < 6); return axes[i]; }
static const char *simulated_pads(void)
{
    Pads api = {lock_pads, unlock_pads, release_pads, list_pads, lookup_pad, read_axis, connected_pad};
    const char *result = check_pads(&api, true);
    CHECK(!held);
    return result;
}

static vise_status_t VISE_CALL button_event(void *ctx, vise_str_view_t name,
                                           vise_str_view_t json, uint32_t flags)
{
    CHECK(!flags && name.len == strlen("GTA6Wheel.buttons.v1"));
    CHECK(!memcmp(name.data, "GTA6Wheel.buttons.v1", name.len));
    CHECK(json.len == 5 && !memcmp(json.data, "24583", 5));
    ++*(int *)ctx;
    return VISE_OK;
}

static void button_event_test(void)
{
    int calls = 0;
    vise_host_api_v1 api = {.ctx=&calls, .emit_event=button_event};
    publish_buttons(&api, 0);
    publish_buttons(&api, 0x18000);
    CHECK(!calls);
    // A+B+X and both horizontal D-pad bits. Axes never enter the mask.
    publish_buttons(&api, 0x1e007);
    publish_buttons(&api, 0x6007);
    CHECK(calls == 2);
}

static void share_test(void)
{
    ShareKey key = {0};
    Packet p = {.session=1};
    CHECK(!share_pressed(&key, &p, true));
    p.held = p.presses = SHARE_BIT;
    CHECK(share_pressed(&key, &p, true));
    CHECK(!share_pressed(&key, &p, true));
    p.held = 0;
    CHECK(!share_pressed(&key, &p, true));
    p.presses ^= SHARE_BIT; // a short tap wholly between two game frames
    CHECK(share_pressed(&key, &p, true));
    p.presses ^= SHARE_BIT;
    CHECK(!share_pressed(&key, &p, false));
    CHECK(!share_pressed(&key, &p, true));
    p.session++;
    p.presses ^= SHARE_BIT;
    CHECK(!share_pressed(&key, &p, true));
}

static void fov_test(void)
{
    Packet p = {.session=1, .frequency=1000, .stamp=1000, .fov_magic=FOV_MAGIC,
                .base=90, .peak=110, .start_kmh=20, .end_kmh=160, .smooth_ms=350};
    CHECK(fov_enabled(&p));
    char degrees = 0;
    LONG64 *reference = VirtualAlloc(NULL,4096,MEM_COMMIT|MEM_RESERVE,PAGE_READWRITE);
    CHECK(reference);
    *reference = lens_bits(LENS_DEFAULT);
    DWORD old;
    CHECK(VirtualProtect(reference,4096,PAGE_READONLY,&old));
    Fov f = {.degrees=&degrees, .reference=reference};
    Entity car={4,5};
    int64_t t = frequency;
    fov_update(&f,&p,car,true,false,0,.033,t);
    CHECK(degrees==90 && f.angle==90 && !f.failed);
    double previous=90;
    for (int i=1;i<=300;i++) {
        fov_update(&f,&p,car,true,false,50,1./60,t);
        double value;
        memcpy(&value,reference,sizeof value);
        double actual = atan(tan(degrees*.008726646259971648)*LENS_DEFAULT/value)/.008726646259971648;
        CHECK(degrees==90 && fabs(actual-f.angle)<.00001);
        CHECK(actual>=previous-.00001 && actual-previous<.13);
        if (i==1) CHECK(actual>90 && actual<90.1);
        previous=actual;
    }
    CHECK(fabs(previous-110)<.001);
    MEMORY_BASIC_INFORMATION memory;
    CHECK(VirtualQuery(reference,&memory,sizeof memory) && memory.Protect==PAGE_READONLY);
    fov_update(&f,&(Packet){0},car,true,true,0,.033,t+frequency/12);
    CHECK(degrees==90 && f.angle>109);
    fov_update(&f,&(Packet){0},car,true,true,0,.033,t+frequency/6);
    CHECK(!degrees && !f.anchor && *reference==lens_bits(LENS_DEFAULT));
    degrees=101;
    fov_update(&f,&p,car,true,false,5,.033,t);
    CHECK(f.angle<101 && degrees==101);
    fov_update(&f,&p,car,false,false,5,.033,t);
    CHECK(degrees==101 && *reference==lens_bits(LENS_DEFAULT));
    degrees=0;
    fov_update(&f,&p,car,true,false,50,.033,t);
    degrees=93; // a newer user choice must survive release
    fov_release(&f);
    CHECK(degrees==93 && *reference==lens_bits(LENS_DEFAULT));
    Fov slow={.angle=90}, fast={.angle=90};
    for (int i=0;i<15;i++) lens_step(&slow,&p,12,1./30);
    for (int i=0;i<60;i++) lens_step(&fast,&p,12,1./120);
    CHECK(fabs(slow.angle-fast.angle)<.00001);
    CHECK(VirtualFree(reference,0,MEM_RELEASE));
    Arrows arrows = {0};
    unsigned command;
    CHECK(!arrow_bit('W') && !arrow_bit(VK_CONTROL));
    CHECK(!arrow_event(&arrows,1,true,false,&command) && !command);
    CHECK(!arrow_event(&arrows,1,true,true,&command) && !command);
    CHECK(!arrow_event(&arrows,1,false,false,&command));
    DWORD directions[] = {VK_UP,VK_DOWN,VK_UP,VK_LEFT,VK_RIGHT};
    for (unsigned i=0;i<5;i++) {
        unsigned bit = arrow_bit(directions[i]);
        CHECK(arrow_event(&arrows,bit,true,true,&command) && command);
        camera_direction(&f,&p,command);
        CHECK(f.trim == (i==1 || i==4 ? 0 : 2) && f.stock == (i==3));
        CHECK(arrow_event(&arrows,bit,true,true,&command) && !command);
        CHECK(arrow_event(&arrows,bit,false,false,&command) && !command);
    }
    CHECK(!f.failed && !arrows.held && !arrows.consumed);
    f.stock = true;
    ShareKey key = {0};
    CHECK(!camera_keys(&key, &f, &p, true, true));
    p.presses = p.held = SHARE_BIT;
    CHECK(!camera_keys(&key, &f, &p, true, true));
    p.held = 0;
    CHECK(camera_keys(&key, &f, &p, true, true));
    p.held = SHARE_BIT;
    p.presses ^= SHARE_BIT;
    CHECK(!camera_keys(&key, &f, &p, true, true));
    p.held |= 1u << 11;
    p.presses ^= 1u << 11;
    CHECK(!camera_keys(&key, &f, &p, true, true));
    CHECK(!camera_keys(&key, &f, &p, true, true));
    CHECK(f.trim == 2 && !f.stock && key.suppress == (1u << 11));
    p.held &= ~SHARE_BIT;
    CHECK(!camera_keys(&key, &f, &p, true, true) && key.suppress);
    p.held = 0;
    CHECK(!camera_keys(&key, &f, &p, true, true) && !key.suppress);
    p.presses ^= SHARE_BIT | (4u << 11);
    CHECK(!camera_keys(&key, &f, &p, true, true) && f.stock);
    p.presses ^= SHARE_BIT | (8u << 11);
    CHECK(!camera_keys(&key, &f, &p, true, true) && !f.stock && !f.trim);
    p.presses ^= SHARE_BIT;
    CHECK(camera_keys(&key, &f, &p, true, false));
    // Press before the cockpit is detected. No early F7 or fallback on release.
    p.held = SHARE_BIT;
    p.presses ^= SHARE_BIT;
    CHECK(!camera_keys(&key, &f, &p, true, false));
    p.stamp += 400;
    p.held = 0;
    CHECK(!camera_keys(&key, &f, &p, true, true));
    p.held = SHARE_BIT;
    p.presses ^= SHARE_BIT;
    CHECK(!camera_keys(&key, &f, &p, true, true));
    p.stamp += 100;
    p.presses ^= 2u << 11;
    p.held = 0;
    CHECK(!camera_keys(&key, &f, &p, true, false) && !f.trim);
    p.held = SHARE_BIT;
    p.presses ^= SHARE_BIT;
    CHECK(!camera_keys(&key, &f, &p, true, false));
    p.stamp += 120;
    p.held = 0;
    CHECK(camera_keys(&key, &f, &p, true, false));
    p.end_kmh = p.start_kmh;
    CHECK(!fov_enabled(&p));
    p.end_kmh = 160;
    p.peak = 121;
    CHECK(!fov_enabled(&p));
}

static void pose_test(void)
{
    host = &mock;
    direct_look = true;
    testing_pose = true;
    Entity car = {20, 21};
    Packet p = {.pad_magic=PAD_MAGIC, .pose_magic=POSE_MAGIC, .yaw_cd=-7500, .pitch_cd=1200};
    CHECK(pose_enabled(&p, true) && !pose_enabled(&p, false));
    p.held = 32;
    CHECK(!pose_enabled(&p, true));
    p.held = 8u << 17;
    CHECK(!pose_enabled(&p, true));
    p.held = 1u << 11;
    CHECK(!pose_enabled(&p, true));
    p.held = 0;
    p.pose_magic = 0;
    CHECK(!pose_enabled(&p, true));
    p.pose_magic = POSE_MAGIC;
    CHECK(apply_pose(&p, car, 1.f/30) && camera_yaw > .26f && camera_yaw < .27f);
    for (int i=0; i<120; ++i) CHECK(apply_pose(&p, car, 1.f/30));
    CHECK(fabsf(camera_yaw - 1.308997f) < .0001f && fabsf(camera_pitch + .20944f) < .0001f);
    p.yaw_cd = 7500;
    for (int i=0; i<30; ++i) CHECK(apply_pose(&p, car, 1.f/30));
    CHECK(fabsf(camera_yaw + 1.308997f) < .0001f);
    p.yaw_cd = p.pitch_cd = 0;
    CHECK(pose_enabled(&p, true));
    for (int i=0; i<20; ++i) CHECK(apply_pose(&p, car, 1.f/30));
    CHECK(fabsf(camera_yaw) < .0001f && fabsf(camera_pitch) < .0001f);
    camera_yaw = NAN;
    CHECK(!apply_pose(&p, car, .03f) && camera_writes == 171);
    camera_yaw = 1.90f;
    p.yaw_cd = 11000;
    CHECK(apply_pose(&p, car, 1.f/30) && camera_yaw < 1.90f);
    p.yaw_cd = 11001;
    CHECK(!pose_enabled(&p, true));
    first_person = 1;
    p.yaw_cd = 0;
    camera_yaw = 3.14159f;
    CHECK(apply_pose(&p, car, .033f) && camera_yaw == 0);
    // Recorded normalized forward XY and relative camera readback from
    // force-road / vise.log at neutral (frames 3550, 3579, 3638, 4026, 5423).
    float replay_max = 0;
    static const float replay[][3] = {
        {-.0619030f, .9980822f, .062f}, {-.1106067f, .9938643f, .104f},
        {-.6135037f, .7896919f, .643f}, {-.9826157f, .1856513f, 1.384f},
        {-.3075537f, -.9515307f, 1.910f}
    };
    for (size_t i = 0; i < sizeof replay / sizeof replay[0]; ++i) {
        nose[0] = replay[i][0];
        nose[1] = replay[i][1];
        camera_yaw = replay[i][2];
        view.active = false; // Each recording starts a separate centre acquisition.
        CHECK(apply_pose(&p, car, .033f));
        printf("cockpit neutral: course=%.2f read=%.2f command=%.2f degrees\n",
            atan2f(-nose[0], nose[1])*57.29578f, replay[i][2]*57.29578f, camera_yaw*57.29578f);
        replay_max = fmaxf(replay_max, fabsf(camera_yaw));
    }
    CHECK(replay_max < .0001f);
    p.yaw_cd = 4500;
    for (int i=0; i<40; ++i) CHECK(apply_pose(&p, car, .033f));
    CHECK(fabsf(camera_yaw + .785398f) < .0001f);
    nose[0] = 0;
    nose[1] = 1;
    first_person = 0;
    camera_yaw = 0;
    p.yaw_cd = 0;
    CHECK(apply_pose(&p, car, .033f) && camera_yaw == 0);
    p.yaw_cd = 5000;
    CHECK(update_pose(&p, car, true, .033f) && view.active && pose_status == 1);
    int writes = camera_writes;
    p.pose_magic = 0;
    testing_pose = false; // Any call to camera natives now fails the mock.
    camera_yaw = 1.2f;
    camera_pitch = -.3f;
    CHECK(!update_pose(&p, car, true, 0));
    CHECK(!view.active && !view.yaw && !view.pitch && !pose_status);
    CHECK(!update_pose(&p, car, true, .033f));
    CHECK(camera_writes == writes && camera_yaw == 1.2f && camera_pitch == -.3f);
    direct_look = false;
    testing_pose = true;
    wheel_pad = (WheelPad){.ready=true, .stick=axes};
    p.pose_magic = POSE_MAGIC;
    camera_yaw = 0;
    CHECK(update_pose(&p, car, true, .033f) && view.stick_x > 0 && !view.stick_y);
    camera_yaw = -.872665f;
    CHECK(update_pose(&p, car, true, .033f) && !view.stick_x);
    p.yaw_cd = 0;
    for (int i=0; i<10; ++i) {
        float old = camera_yaw;
        CHECK(update_pose(&p, car, true, .033f) && !view.stick_x);
        CHECK(camera_yaw >= old && camera_yaw <= 0 && camera_pitch == -.3f);
    }
    CHECK(view.resting && camera_yaw == 0);
    writes = camera_writes;
    camera_yaw = .1f;
    CHECK(update_pose(&p, car, true, .033f) && !view.stick_x && camera_writes == writes);
    p.pitch_cd = 1500;
    camera_pitch = 0;
    CHECK(update_pose(&p, car, true, .033f) && view.stick_y > 0);
    camera_pitch = -.25f;
    p.pitch_cd = 0;
    for (int i=0; i<10; ++i) CHECK(update_pose(&p, car, true, .033f));
    CHECK(view.resting && camera_pitch == 0 && camera_yaw == 0);
    writes = camera_writes;
    p.yaw_cd = -4000;
    CHECK(update_pose(&p, car, true, .033f) && view.stick_x < 0);
    wheel_pad.sent = 1u << 17;
    CHECK(!update_pose(&p, car, true, .033f) && !view.stick_x);
    wheel_pad.sent = 0;
    mouse_look = true;
    mouse_sensitivity = .0015f;
    camera_yaw = camera_pitch = 0;
    p.yaw_cd = 5000;
    p.pitch_cd = -1200;
    CHECK(update_pose(&p, car, true, .034f) && view.mouse_x > 0 && view.mouse_y < 0);
    camera_yaw = -.87f;
    camera_pitch = .21f;
    p.yaw_cd = p.pitch_cd = 0;
    for (int i=0; i<30; ++i) {
        CHECK(update_pose(&p, car, true, .034f));
        CHECK(view.mouse_x <= 0 && view.mouse_x >= -75 && view.mouse_y >= 0);
        camera_yaw -= view.mouse_x * mouse_sensitivity;
        camera_pitch -= view.mouse_y * mouse_sensitivity;
    }
    CHECK(view.resting && fabsf(camera_yaw) < .007f && fabsf(camera_pitch) < .007f);
    CHECK(!update_pose(&p, car, false, .034f) && !view.active);
    first_person = 1;
    // Recorded POV release (2569) and pitch-only tracking (3006).
    wheel_pad.sent = 1u << 20;
    camera_yaw = -2.526f;
    CHECK(!update_pose(&p, car, true, .034f));
    wheel_pad.sent = 0;
    CHECK(update_pose(&p, car, true, .034f) && !view.mouse_x && view.resting);
    camera_yaw = -.235f;
    camera_pitch = 0;
    p.pitch_cd = 314;
    CHECK(update_pose(&p, car, true, .034f) && !view.mouse_x && view.mouse_y > 0);
    p.pitch_cd = 0;
    CHECK(update_pose(&p, car, true, .034f) && !view.mouse_x && view.resting);
    p.held = 1u << 5;
    for (int i=0; i<24; ++i) CHECK(!update_pose(&p, car, true, .034f));
    p.held = 0;
    CHECK(update_pose(&p, car, true, .034f) && view.mouse_x < 0);
    CHECK(!update_pose(&p, car, false, .034f));
    // Replay the alternating side target from frames 2467..2478.
    const int16_t side[] = {6349,6461,6290,6484,6484,6396,6396,6259,6311,6380,6264,6291};
    for (int mode=0; mode<=1; ++mode) {
        first_person = mode;
        camera_yaw = -64.47f * .01745329252f;
        p.yaw_cd = 6449;
        CHECK(update_pose(&p, car, true, .034f));
        int motion = 0;
        for (size_t j=0; j<sizeof side/sizeof *side; ++j) {
            p.yaw_cd = side[j];
            CHECK(update_pose(&p, car, true, .034f));
            motion += abs(view.mouse_x);
            camera_yaw -= view.mouse_x * mouse_sensitivity;
        }
        printf("side target replay: first=%d mouse travel=%d (recorded 37)\n", mode, motion);
        CHECK(motion < 24);
        CHECK(!update_pose(&p, car, false, .034f));
    }
    for (int sign = -1; sign <= 1; sign += 2) {
        p.yaw_cd = -sign * 5933;
        const float target = sign * 5933 * .0001745329252f;
        camera_yaw = target;
        CHECK(update_pose(&p, car, true, .034f) && !view.mouse_x);
        // vise.log frames 42508 and 42537, unchanged head target.
        camera_yaw = sign * 1.024f;
        CHECK(mouse_delta(camera_yaw - target, .034f, 4.5f) == -sign * 3);
        CHECK(update_pose(&p, car, true, .034f) && !view.mouse_x);
        camera_yaw = sign * 1.032f;
        CHECK(update_pose(&p, car, true, .034f) && !view.mouse_x);
        // Synthetic cockpit movement while holding the same side view.
        for (int i=0; i<90; ++i) {
            camera_yaw = target + .02f * sinf(i * .9f);
            CHECK(update_pose(&p, car, true, .034f) && !view.mouse_x);
        }
        // Persistent drift must still be corrected.
        camera_yaw = target + .03f;
        for (int i=0; i<45; ++i) {
            CHECK(update_pose(&p, car, true, .034f));
            camera_yaw -= view.mouse_x * mouse_sensitivity;
        }
        CHECK(fabsf(camera_yaw - target) < .007f);
        // Simulate a continuous pull towards centre, including one extra
        // frame of mouse latency. A fixed target must not cause pulses.
        for (int fps=26; fps<=30; fps+=4) {
            float dt = 1.f / fps, low = 10.f, high = -10.f;
            int pending = 0;
            for (int i=0; i<fps*5; ++i) {
                CHECK(update_pose(&p, car, true, dt));
                camera_yaw -= pending * mouse_sensitivity + sign * .26179939f * dt;
                pending = view.mouse_x;
                if (i >= fps*2) {
                    low = fminf(low, camera_yaw);
                    high = fmaxf(high, camera_yaw);
                }
            }
            printf("cockpit pull: fps=%d target=%.2f range=%.3f degrees\n",
                fps, target*57.29578f, (high-low)*57.29578f);
            CHECK(high-low < .005f);
            camera_yaw -= pending * mouse_sensitivity;
            for (int i=0; i<fps*2; ++i) {
                CHECK(update_pose(&p, car, true, dt));
                camera_yaw -= view.mouse_x * mouse_sensitivity;
            }
            CHECK(fabsf(camera_yaw - target) < .007f);
        }
        p.yaw_cd += sign * 300;
        CHECK(update_pose(&p, car, true, .034f) && sign * view.mouse_x > 0);
        p.yaw_cd = 0;
        for (int i=0; i<32; ++i) {
            CHECK(update_pose(&p, car, true, .034f));
            camera_yaw -= view.mouse_x * mouse_sensitivity;
        }
        CHECK(view.resting && fabsf(camera_yaw) < .007f && !view.predicting);
        CHECK(!update_pose(&p, car, false, .034f));
    }
    first_person = 0;
    mouse_look = false;
    wheel_pad = (WheelPad){0};
    CHECK(camera_writes == writes);
    testing_pose = false;
}

static void activation_test(void)
{
    commands = 0;
    failed_axis = 0;
    Observation o = observe();
    o.s.focus = 1;
    o.stock_steer = -.163f; // residual steering on entering the parked car
    o.stock_throttle = o.stock_brake = 0;
    Drive d = {0};
    Frame f = {.now=1000, .frequency=1000, .vehicle=o.s.vehicle, .player=o.s.ped, .model=o.s.model,
        .character=o.s.character,
        .sample={.magic=DIAGNOSTIC_MAGIC,.version=1,.session=5,.frequency=1000,.degrees=900}};
    CHECK(!strcmp(advance(&d, &f), "diagnostic-only"));
#define ACT(expected) do { \
    f.blocked = gate(&o); \
    if (!f.blocked) f.blocked = validate(&f.sample, f.now, f.frequency); \
    if (!f.blocked) CHECK(!simulated_pads()); \
    CHECK(!strcmp(advance(&d, &f), expected)); \
} while (0)
    ACT("diagnostic-only");
    f.sample.magic = DRIVING_MAGIC;
    f.sample.pad_magic = PAD_MAGIC;
    CHECK(buttons_allowed(&o.s, &f.sample, NULL));
    f.sample.reserved = 0xc0004000;
    CHECK(!buttons_allowed(&o.s, &f.sample, NULL));
    f.sample.pad_magic = LOOK_MAGIC;
    CHECK(buttons_allowed(&o.s, &f.sample, NULL));
    f.sample.reserved = 0;
    f.sample.pad_magic = PAD_MAGIC;
    CHECK(!buttons_allowed(&o.s, &f.sample, "stale-wheel"));
    Signals unsafe = o.s;
    unsafe.focus = 0;
    CHECK(!buttons_allowed(&unsafe, &f.sample, NULL));
    CHECK(!on_foot(&o.s));
    CHECK(look_allowed(&o, true) && !look_allowed(&o, false));
    for (uint32_t dir = 1; dir <= 8; dir <<= 1) {
        CHECK(driver_pov(dir << 11) == (dir << 17));
        CHECK(driver_pov(32u | (dir << 17)) == (32u | (dir << 11)));
    }
    CHECK(driver_pov(0x187ffu | (9u << 11)) == (0x187ffu | (9u << 17)));
    Observation passenger = o;
    passenger.s.driver = (Entity){0};
    CHECK(!look_allowed(&passenger, true));
    Signals foot = o.s;
    foot.inside = 0;
    CHECK(on_foot(&foot));
    CHECK(!look_allowed(&(Observation){.s=foot}, true));
    CHECK(!look_allowed(&(Observation){.s=foot}, false));
    foot.entering = 1;
    CHECK(!on_foot(&foot));
    CHECK(!look_allowed(&(Observation){.s=foot}, true));
    foot.entering = 0;
    foot.pause = 1;
    CHECK(!on_foot(&foot));
    CHECK(!look_allowed(&(Observation){.s=foot}, true));
    unsafe = o.s;
    unsafe.online = 1;
    CHECK(!buttons_allowed(&unsafe, &f.sample, NULL));
    CHECK(look_allowed(&o, true));
    f.sample.brake = .1f;
    ACT("active");
    CHECK(d.active && brake_axis > .08f);
    int64_t feedback_start = d.trip.started;
    f.sample.brake = 0;
    // At startup 20.5% right used to block even an 89.9% pedal press.
    f.sample.steering = .205f;
    ACT("active");
    CHECK(feedback_start && d.trip.started == feedback_start);
    CHECK(steer > .18f && !throttle);
    f.sample.gas = .899f;
    ACT("active");
    CHECK(steer > .18f && throttle > .89f);
    // Reproduce frames 5979 and 6922. Neither contains a physical steering input.
    o.stock_steer = -.024f;
    o.stock_throttle = .122f;
    f.sample.steering = .010f;
    f.sample.gas = .120f;
    ACT("active");
    CHECK(!steer && throttle > .10f);
    o.stock_throttle = .438f;
    f.sample.steering = .006f;
    f.sample.gas = .368f;
    ACT("active");
    CHECK(!steer && throttle > .35f);
    pad_count = 1;
    axes[2] = 32767; // camera only
    for (int i = -100; i <= 100; ++i) {
        f.sample.steering = i / 100.f;
        o.stock_steer = -i / 100.f;
        ACT("active");
        CHECK(throttle > .35f && fabsf(steer - f.sample.steering) <= .021f);
    }
    int before = commands;
    axes[0] = -20000;
    ACT("active");
    axes[0] = 0;
    axes[4] = 30000;
    ACT("active");
    axes[4] = 0;
    axes[5] = 20000;
    ACT("active");
    axes[5] = 0;
    missing = true;
    ACT("active");
    missing = false;
    CHECK(commands == before + 8 && d.active && throttle > .35f);
    f.sample.gas = 0;
    f.sample.steering = -.368f;
    ACT("active");
    CHECK(steer < -.35f && !throttle);
    // Frame 8304: resume from the Xbox controller without recentering.
    f.sample.gas = .836f;
    ACT("active");
    CHECK(steer < -.35f && throttle > .83f);
    f.sample.gas = 0;
    f.sample.steering = -1;
    ACT("active");
    CHECK(steer == -1 && !throttle);
    o.s.pause = 1;
    ACT("paused-or-unknown");
    o.s.pause = 0;
    f.sample.steering = 1;
    ACT("active");
    CHECK(steer == 1 && !throttle);
    f.sample.gas = 1;
    ACT("active");
    CHECK(steer == 1 && throttle == 1);
    f.sample.brake = 1;
    ACT("active");
    CHECK(steer == 1 && !throttle && brake_axis == 1);
    f.character = (int)0xD058819F;
    ACT("vehicle-or-driver-change");
    f.sample.stamp -= 101;
    ACT("stale-wheel");
    CHECK(!d.active);
    wheel_pad = (WheelPad){.id=7, .ready=true, .sent=1u<<16};
    axes[5] = 32767;
    CHECK(!simulated_pads());
    commands = 0;
    CHECK(direct(o.s.vehicle, .25f, 0, .75f) == BOTH_AXES);
    CHECK(!throttle && brake_axis == .75f);
    CHECK(direct(o.s.vehicle, .5f, 0, 0) == STEERING_WITH_PAD_TRIGGERS);
    CHECK(commands == 3 && steer == .5f);
    wheel_pad = (WheelPad){0};
    commands = 0;
#undef ACT
}

static void log_test(void)
{
    // test.ps1 passes a unique directory. Change only this process's environment.
    wchar_t root[MAX_PATH], file[MAX_PATH];
    DWORD n = GetEnvironmentVariableW(L"GTA6WHEEL_TEST_LOG", root, MAX_PATH);
    CHECK(n && n < MAX_PATH - 30);
    CHECK(SetEnvironmentVariableW(L"LOCALAPPDATA", root));
    motion_reads = 0;
    rpm_reads = 0;
    traction_reads = 0;
    telemetry_test();
    record(&summary, "test");
    CHECK(strstr(message, "write failed"));
    wcscat(root, L"\\GTA6Wheel");
    CHECK(CreateDirectoryW(root, NULL));
    record(&summary, "test");
    CHECK(strstr(message, "route=direct") && strstr(message, "exit=test"));
    wcscpy(file, root);
    wcscat(file, L"\\drives.log");
    FILE *stream = _wfopen(file, L"rb");
    char row[800];
    CHECK(stream && fgets(row, sizeof row, stream));
    CHECK(!strncmp(row, message, strlen(message)));
    CHECK(!fclose(stream));
    CHECK(DeleteFileW(file) && RemoveDirectoryW(root));
}

int main(int argc, char **argv)
{
    if (argc == 3 && !strcmp(argv[1], "--fov-host")) {
        wchar_t path[MAX_PATH];
        CHECK(MultiByteToWideChar(CP_ACP, 0, argv[2], -1, path, MAX_PATH));
        HMODULE image = LoadLibraryExW(path, NULL, DONT_RESOLVE_DLL_REFERENCES);
        Fov lens={0};
        CHECK(image && lens_bind(&lens,(BYTE *)image));
        Packet profile={.fov_magic=FOV_MAGIC,.base=90,.peak=110,.start_kmh=20,.end_kmh=160,.smooth_ms=350};
        char original=*lens.degrees;
        fov_update(&lens,&profile,(Entity){1,2},true,false,35,1./30,1);
        CHECK(lens.anchor && !lens.failed && *lens.reference!=lens_bits(LENS_DEFAULT));
        Fov changed={0};
        CHECK(!lens_bind(&changed,(BYTE *)image) && !changed.slot);
        fov_release(&lens);
        CHECK(*lens.reference==lens_bits(LENS_DEFAULT) && *lens.degrees==original);
        FreeLibrary(image);
        puts("Vodka FOV image verified (no execution)");
        return 0;
    }
    if (argc == 3 && !strcmp(argv[1], "--telemetry")) {
        CHECK(!strncmp(argv[2], "Local\\GTA6Wheel.Test.", 20));
        LARGE_INTEGER hz;
        CHECK(QueryPerformanceFrequency(&hz));
        frequency = hz.QuadPart;
        CHECK(open_telemetry(argv[2]));
        host = &mock;
        Drive d = {.active=true, .applied_frame=true, .frame=42,
                   .trip={.vehicle={20,21}, .started=clock_now(), .session=UINT64_MAX, .profile=0xABC12345}};
        publish(&d, clock_now(), 12.5f);
        puts("active");
        fflush(stdout);
        CHECK(getchar() == 'x');
        publish(NULL, 0, 0);
        puts("reset");
        fflush(stdout);
        CHECK(getchar() == 'x');
        close_telemetry();
        return 0;
    }
    // Optional standalone integration check. Only this test process owns SDL.
    if (argc == 3 && (!strcmp(argv[1], "--pads") || !strcmp(argv[1], "--buttons"))) {
        HMODULE lib = LoadLibraryExA(argv[2], NULL, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
        CHECK(lib);
        bool (*init)(uint32_t) = (void *)GetProcAddress(lib, "SDL_Init");
        void (*quit)(void) = (void *)GetProcAddress(lib, "SDL_Quit");
        uint32_t *(*list)(int *) = (void *)GetProcAddress(lib, "SDL_GetGamepads");
        void *(*open_pad)(uint32_t) = (void *)GetProcAddress(lib, "SDL_OpenGamepad");
        void (*close_pad)(void *) = (void *)GetProcAddress(lib, "SDL_CloseGamepad");
        void (*release)(void *) = (void *)GetProcAddress(lib, "SDL_free");
        CHECK(list && open_pad && close_pad && release);
        CHECK(init && quit && init(0x00002000u)); // SDL_INIT_GAMEPAD
        if (!strcmp(argv[1], "--buttons")) {
            void (*update)(void) = (void *)GetProcAddress(lib, "SDL_UpdateGamepads");
            bool (*button)(void *, int) = (void *)GetProcAddress(lib, "SDL_GetGamepadButton");
            int16_t (*axis)(void *, int) = (void *)GetProcAddress(lib, "SDL_GetGamepadAxis");
            CHECK(update && button && axis);
            Packet p = {.session=1};
            CHECK(pad_update(&p, true, false, 0));
            void *pad = open_pad(wheel_pad.id);
            CHECK(pad);
            update();
            CHECK(!axis(pad,4) && !axis(pad,5));
            for (int i=0; i<17; ++i) {
                p.held = 1u << i;
                p.presses ^= p.held;
                CHECK(pad_update(&p, true, false, 0));
                update();
                for (int j=0; j<15; ++j) CHECK(button(pad,j) == (j == i && i != 4));
                CHECK(axis(pad,4) == (i == 15 ? INT16_MAX : 0));
                CHECK(axis(pad,5) == (i == 16 ? INT16_MAX : 0));
            }
            p.pad_magic = LOOK_MAGIC;
            p.reserved = 0x4000c000;
            CHECK(pad_look(&p, true));
            update();
            CHECK(axis(pad,2) == -16384 && axis(pad,3) == 16384);
            CHECK(pad_look(&p, false));
            update();
            CHECK(!axis(pad,2) && !axis(pad,3));
            CHECK(pad_look(&p, true));
            p.held = 9u << 11;
            CHECK(pad_update(&p, true, true, 0));
            CHECK(pad_look(&p, true));
            update();
            CHECK(axis(pad,2) > 22000 && axis(pad,3) < -22000);
            CHECK(!button(pad,11) && !button(pad,14));
            p.held = 32u | (9u << 17);
            CHECK(pad_update(&p, true, true, 0));
            update();
            CHECK(!axis(pad,2) && !axis(pad,3));
            CHECK(button(pad,11) && button(pad,14));
            p.held = 9u << 17;
            CHECK(pad_update(&p, true, false, 0));
            CHECK(pad_look(&p, true));
            update();
            CHECK(axis(pad,2) > 22000 && axis(pad,3) < -22000);
            CHECK(pad_update(&p, false, false, 0));
            update();
            CHECK(!axis(pad,2) && !axis(pad,3));
            CHECK(pad_update(&p, true, false, 0) && !wheel_pad.sent);
            p.held = 0;
            CHECK(pad_update(&p, true, false, 0));
            p.presses ^= 1;
            CHECK(pad_update(&p, true, false, 0) && wheel_pad.sent == 1);
            CHECK(pad_update(&p, true, false, 0) && !wheel_pad.sent);
            // Only the simulated Vodka side opened a gamepad. Exercise the
            // real SDL trigger conversion together with the actual drive step.
            void *(*lookup)(uint32_t) = (void *)GetProcAddress(lib, "SDL_GetGamepadFromID");
            bool (*connected)(void *) = (void *)GetProcAddress(lib, "SDL_GamepadConnected");
            pad_count = 1;
            ids[0] = wheel_pad.id;
            Pads api = {lock_pads, unlock_pads, release_pads, list_pads, lookup, axis, connected};
            CHECK(!check_pads(&api, true) && wheel_pad.host_open);
            Entity ped = {10,11};
            p.degrees = 540;
            p.gas = 1;
            CHECK(pad_walk(&p, ped, true));
            update();
            CHECK(!wheel_pad.walk_ready && !axis(pad,1) && !axis(pad,5));
            p.gas = 0;
            CHECK(pad_walk(&p, ped, true) && wheel_pad.walk_ready);
            p.gas = .51f;
            // Exiting the driver's seat releases tracked look even if the
            // camera keeps publishing and walking is already enabled.
            CHECK(pad_look(&p, true));
            update();
            CHECK(axis(pad,2) == -16384 && axis(pad,3) == 16384);
            Observation foot = {.valid_frame=true, .s={.ped=ped, .focus=1, .playing=1,
                .visible=1, .gameplay=1, .character=0x072B3FF4}};
            CHECK(on_foot(&foot.s));
            CHECK(pad_look(&p, look_allowed(&foot, true)));
            CHECK(pad_walk(&p, ped, true));
            update();
            CHECK(!axis(pad,2) && !axis(pad,3));
            CHECK(!axis(pad,0) && abs(axis(pad,1) + 16384) <= 1 && !axis(pad,5));
            p.steering = .33334f; // inverted S2 steering: physically left
            p.gas = 1;
            CHECK(pad_walk(&p, ped, true));
            update();
            CHECK(axis(pad,0) == -INT16_MAX && !axis(pad,1));
            p.steering = -.33334f;
            CHECK(pad_walk(&p, ped, true));
            update();
            CHECK(axis(pad,0) == INT16_MAX);
            p.gas = 0;
            CHECK(pad_walk(&p, ped, true));
            update();
            CHECK(!axis(pad,0) && !axis(pad,1));
            p.steering = 0;
            p.brake = 1;
            CHECK(pad_walk(&p, ped, true));
            update();
            CHECK(axis(pad,1) == INT16_MAX && !axis(pad,4));
            CHECK(pad_walk(&p, ped, false));
            update();
            CHECK(!axis(pad,0) && !axis(pad,1) && !wheel_pad.walk_ready);
            p.brake = 0;
            host = &mock;
            Drive d = {0};
            Frame f = {.now=1000, .frequency=1000, .vehicle={20,21},
                .sample={.magic=DRIVING_MAGIC, .version=1, .session=1, .frequency=1000, .degrees=540}};
            f.sample.gas = 1;
            f.sample.brake = 1;
            CHECK(!strcmp(advance(&d, &f), "active"));
            update();
            CHECK(axis(pad,4) == INT16_MAX && !axis(pad,5) && commands == 1);
            f.sample.gas = 0;
            f.sample.brake = 0;
            CHECK(!strcmp(advance(&d, &f), "active"));
            f.sample.steering = .51f;
            for (int i=1; i<=4; i++) {
                f.sample.gas = .02f + .98f * i / 4;
                int before = commands;
                CHECK(!strcmp(advance(&d, &f), "active"));
                update();
                CHECK(abs(axis(pad,5) - 32767 * i / 4) <= 1 && !axis(pad,4));
                CHECK(!check_pads(&api, true) && wheel_pad.host_open);
                CHECK(commands == before + 1 && isnan(d.last_throttle));
                CHECK(fabsf(steer - .5f) < .001f);
            }
            CHECK(d.trip.gas == 1);
            for (int i=1; i<=4; i++) {
                f.sample.brake = .02f + .98f * i / 4;
                int before = commands;
                CHECK(!strcmp(advance(&d, &f), "active"));
                update();
                CHECK(abs(axis(pad,4) - 32767 * i / 4) <= 1 && !axis(pad,5));
                CHECK(!check_pads(&api, true) && wheel_pad.host_open);
                CHECK(commands == before + 1 && !brake_commands && isnan(d.last_throttle));
                CHECK(fabsf(steer - .5f) < .001f && !wheel_pad.gas);
            }
            p.held = 1u << 16;
            CHECK(pad_update(&p, true, false, 0));
            update();
            CHECK(axis(pad,4) == INT16_MAX && !axis(pad,5));
            p.held = 1u << 15;
            CHECK(pad_update(&p, true, false, 0));
            f.sample.brake = .51f;
            advance(&d, &f);
            update();
            CHECK(axis(pad,4) == INT16_MAX);
            p.held = 0;
            CHECK(pad_update(&p, true, false, 0));
            update();
            CHECK(abs(axis(pad,4) - 16383) <= 1);
            f.sample.brake = .02f;
            advance(&d, &f);
            update();
            CHECK(!axis(pad,4) && axis(pad,5) == INT16_MAX && d.trip.gas == 1);
            f.sample.gas = 0;
            advance(&d, &f);
            update();
            CHECK(!axis(pad,4) && !axis(pad,5));
            f.sample.brake = .51f;
            advance(&d, &f);
            update();
            CHECK(axis(pad,4) > 16000);
            CHECK(pad_update(&p, false, false, 0));
            update();
            CHECK(!axis(pad,4) && !wheel_pad.brake);
            // Pause still permits menu buttons. Only the active trip owns the
            // brake pedal, so a pause must revoke it even if SDL stays open.
            CHECK(pad_update(&p, true, false, 0));
            advance(&d, &f);
            update();
            CHECK(axis(pad,4) > 16000);
            f.sample.brake = 0;
            f.sample.gas = .51f;
            advance(&d, &f);
            update();
            CHECK(axis(pad,5) > 16000 && !axis(pad,4));
            CHECK(SetEnvironmentVariableW(L"LOCALAPPDATA", NULL));
            f.blocked = "paused-or-unknown";
            CHECK(!strcmp(step(&d, &f, direct, record), f.blocked));
            update();
            CHECK(!axis(pad,4) && !axis(pad,5) && !wheel_pad.brake && !wheel_pad.gas && !d.active);
            close_pad(pad);
            pad_close();
            quit();
            FreeLibrary(lib);
            puts("SDL3 buttons, walking, analog RT/LT (0/25/50/75/100%), priority, steering and release passed");
            return 0;
        }
        // Simulate Vodka's existing handles when there are real pads attached.
        int count = 0;
        uint32_t *devices = list(&count);
        CHECK(devices && count >= 0);
        void **opened = calloc((size_t)count + 1, sizeof(void *));
        CHECK(opened);
        for (int i = 0; i < count; ++i) {
            opened[i] = open_pad(devices[i]);
            CHECK(opened[i]);
        }
        release(devices);
        const char *reason = NULL;
        for (int i = 0; i < 1000 && !reason; ++i) reason = host_pads(false);
        printf("SDL input check (%d pads): %s\n", count, reason ? reason : "clear");
        for (int i = 0; i < count; ++i) close_pad(opened[i]);
        free(opened);
        quit();
        FreeLibrary(lib);
        return reason ? 1 : 0;
    }
    CHECK(argc == 2);
    if (!strncmp(argv[1],"Local\\",6)) {
        LARGE_INTEGER hz;
        CHECK(QueryPerformanceFrequency(&hz));
        for (int i=0; i<100; i++) {
            Packet p = read_packet(argv[1], NULL);
            if (!validate(&p,clock_now(),hz.QuadPart) && p.sequence >= 4) {
                CHECK(p.steering == (p.magic == DRIVING_MAGIC ? .5f : -.5f));
                CHECK(p.gas == .75f && p.brake == .25f && p.usb == 1 && p.degrees == 900);
                if (p.magic == DRIVING_MAGIC) {
                    CHECK(p.pad_magic == PAD_MAGIC && p.held == 0x10001 && p.presses == p.held);
                    CHECK(p.pose_magic == POSE_MAGIC && p.yaw_cd == -5400 && p.pitch_cd == 1200);
                    CHECK(fov_enabled(&p) && p.fov_magic == FOV_MAGIC && p.base == 91 && p.peak == 108 &&
                          p.start_kmh == 26 && p.end_kmh == 301 && p.smooth_ms == 555);
                }
                else CHECK(!p.pad_magic && !p.held && !p.presses && !p.fov_magic);
                return 0;
            }
            Sleep(2);
        }
        return 2;
    }
    plugin_test(argv[1]);
    diagnostic_timing_test();
    vehicle_class_test();
    drive_test();
    button_event_test();
    share_test();
    Fov unsupported={0};
    CHECK(!lens_bind(&unsupported,(BYTE *)GetModuleHandleW(NULL)) && !unsupported.slot);
    fov_test();
    pose_test();
    activation_test();
    log_test();
    puts("ASI, VISE signals, direct input, reset, trip and S3 telemetry tests passed");
    return 0;
}
