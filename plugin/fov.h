#pragma once
#include <bcrypt.h>

// Only use the known Vodka 0.7.3 build. Never modify the executable on disk.
static bool fov_build(const wchar_t *path)
{
    static const BYTE expected[] = {
        0xb5,0xd1,0x50,0xe3,0xf9,0x76,0x33,0xa6,0xb6,0x4a,0x05,0xba,0x97,0xe9,0x82,0x4b,
        0xab,0x82,0xcc,0x91,0xbc,0x17,0xbd,0x77,0x43,0xf9,0xa9,0xac,0x42,0xdf,0xcd,0xcb
    };
    HANDLE file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE,
                              NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (file == INVALID_HANDLE_VALUE) return false;
    LARGE_INTEGER size;
    HANDLE map = GetFileSizeEx(file, &size) && size.QuadPart == 30202880 ?
        CreateFileMappingW(file, NULL, PAGE_READONLY, 0, 0, NULL) : NULL;
    CloseHandle(file);
    if (!map) return false;
    BYTE *data = MapViewOfFile(map, FILE_MAP_READ, 0, 0, 0);
    CloseHandle(map);
    if (!data) return false;
    BCRYPT_ALG_HANDLE alg;
    BYTE digest[32];
    bool ok = false;
    if (BCryptOpenAlgorithmProvider(&alg, BCRYPT_SHA256_ALGORITHM, NULL, 0) == 0) {
        ok = BCryptHash(alg, NULL, 0, data, size.LowPart, digest, sizeof digest) == 0 &&
             !memcmp(expected, digest, sizeof digest);
        BCryptCloseAlgorithmProvider(alg, 0);
    }
    UnmapViewOfFile(data);
    return ok;
}

// Vodka's first_person_fov::adjusted scales the native lens by
// tan(horizontal/2) * (9/16) / tan(54 degrees / 2). The settings byte
// cannot represent fractions. Keep it fixed and vary only the denominator,
// a dedicated, aligned double used once by this build's FOV calculation.
// Vodka still owns the camera, zoom, seating, clipping and frame selection.
#define LENS_DEFAULT 0.5095254494944288
typedef struct {
    const volatile char *slot;
    volatile char *degrees;
    volatile LONG64 *reference;
    char saved, anchor;
    double written, angle, rate;
    bool stock, failed;
    int trim;
    int64_t last_good;
    Entity vehicle;
} Fov;
static Fov fov;

static LONG64 lens_bits(double value)
{
    LONG64 bits;
    memcpy(&bits,&value,sizeof bits);
    return bits;
}

static bool lens_bind(Fov *f, BYTE *image)
{
    static const BYTE settings[] = {0x0f,0xb6,0x05,0x5f,0xbb,0x53,0x04,0x84,0xc0};
    static const BYTE selected[] = {0x0f,0xb6,0x05,0x6c,0xba,0x53,0x04,0x84,0xc0};
    static const BYTE scale[] = {0xc5,0xfb,0x59,0x05,0xfb,0x24,0xd8,0x00,
                                 0xc5,0x7b,0x5e,0x0d,0xfb,0x24,0xd8,0x00};
    IMAGE_NT_HEADERS *nt = (void *)(image + ((IMAGE_DOS_HEADER *)image)->e_lfanew);
    if (nt->OptionalHeader.SizeOfImage != 0x460d000 || nt->FileHeader.TimeDateStamp != 0x6b2027c9 ||
        memcmp(image+0x58716,settings,sizeof settings) || memcmp(image+0x58731,selected,sizeof selected) ||
        memcmp(image+0x58c7d,scale,sizeof scale)) return false;
    MEMORY_BASIC_INFORMATION region;
    BYTE *data = image+0x45941a4, *reference = image+0xddb188;
    if (!VirtualQuery(data,&region,sizeof region) || region.AllocationBase != image ||
        region.State != MEM_COMMIT || !(region.Protect & (PAGE_READWRITE | PAGE_WRITECOPY)) ||
        (BYTE *)region.BaseAddress + region.RegionSize <= image+0x459427c ||
        !VirtualQuery(reference,&region,sizeof region) || region.AllocationBase != image ||
        region.State != MEM_COMMIT || region.Protect != PAGE_READONLY ||
        *(LONG64 *)reference != lens_bits(LENS_DEFAULT)) return false;
    f->degrees = (char *)image+0x459427c;
    f->reference = (LONG64 *)reference;
    f->slot = (char *)data;
    return true;
}

static void fov_init(void)
{
    fov = (Fov){0};
    wchar_t path[MAX_PATH];
    DWORD n = GetModuleFileNameW(NULL, path, MAX_PATH);
    if (n && n < MAX_PATH && fov_build(path)) lens_bind(&fov,(BYTE *)GetModuleHandleW(NULL));
}

static bool fov_enabled(const Packet *p)
{
    return p->fov_magic == FOV_MAGIC && p->base >= 70 && p->base <= p->peak && p->peak <= 120 &&
           p->start_kmh < p->end_kmh && p->end_kmh <= 400 && p->smooth_ms >= 50 && p->smooth_ms <= 2000;
}

static bool cockpit_selected(void)
{
    return fov.slot && __atomic_load_n(fov.slot, __ATOMIC_ACQUIRE) == 1;
}

// Aligned atomic exchange: the render thread always sees a complete value.
// Only the data page is made writable, and only during the exchange.
static bool lens_write(Fov *f, double next)
{
    LONG64 expected = lens_bits(f->written);
    if (*f->reference != expected) return false;
    if (next == f->written) return true;
    DWORD old, ignored;
    void *ptr = (void *)f->reference;
    if (!VirtualProtect(ptr,sizeof(double),PAGE_READWRITE,&old)) return false;
    bool ok = InterlockedCompareExchange64(f->reference,lens_bits(next),expected) == expected;
    if (ok) f->written = next;
    return VirtualProtect(ptr,sizeof(double),old,&ignored) && ok;
}

static void fov_release(Fov *f)
{
    if (f->anchor) {
        char expected = f->anchor;
        if (f->saved != f->anchor)
            __atomic_compare_exchange_n(f->degrees,&expected,f->saved,false,__ATOMIC_SEQ_CST,__ATOMIC_RELAXED);
        if (!lens_write(f,LENS_DEFAULT)) f->failed = true;
    }
    f->anchor = 0;
    f->last_good = 0;
    f->angle = f->rate = 0;
}

static double lens_step(Fov *f, const Packet *p, double speed, double elapsed)
{
    double x = (speed*3.6-p->start_kmh)/(p->end_kmh-p->start_kmh);
    x = fmax(0,fmin(1,x));
    double target = p->base + f->trim + (p->peak-p->base)*x*x*(3-2*x);
    target = fmax(70,fmin(120,target));
    // Limit the spring's pull after a collision, telemetry gap or large speed change.
    // Normal speed changes stay inside this range and follow the original curve.
    target = fmax(f->angle-2.5,fmin(f->angle+2.5,target));
    // Exact critically damped response: retain velocity across speed changes.
    double dt = fmin(elapsed,.05), omega = 1925.0/p->smooth_ms;
    double error = f->angle-target, step = (f->rate+omega*error)*dt, decay = exp(-omega*dt);
    f->rate = (f->rate-omega*step)*decay;
    f->angle = fmax(70,fmin(120,target+(error+step)*decay));
    if (fabs(f->angle-target)<.00001 && fabs(f->rate)<.0001) {
        f->angle = target;
        f->rate = 0;
    }
    return f->angle;
}

static void fov_update(Fov *f, const Packet *p, Entity vehicle, bool eligible, bool interrupted,
                       float speed, double dt, int64_t now)
{
    bool same = f->anchor && equal(vehicle,f->vehicle);
    if (same && eligible && interrupted && now >= f->last_good && now-f->last_good <= frequency/8) return;
    if (!eligible || interrupted || f->stock || f->failed || !f->degrees || !fov_enabled(p) ||
        !isfinite(speed) || speed < 0 || (f->anchor && !same)) {
        fov_release(f);
        return;
    }
    if (!(dt>0)) return;
    if (!f->anchor) {
        char original = __atomic_load_n(f->degrees,__ATOMIC_ACQUIRE);
        if (original && (original<70 || original>120)) return;
        f->saved = original;
        f->anchor = original ? original : p->base;
        f->written = LENS_DEFAULT;
        f->vehicle = vehicle;
        f->angle = f->anchor;
        if (!original && !__atomic_compare_exchange_n(f->degrees,&original,f->anchor,false,
                                                       __ATOMIC_SEQ_CST,__ATOMIC_RELAXED)) {
            f->anchor = 0;
            return;
        }
    }
    f->last_good = now;
    const double half_degree = 0.008726646259971648;
    double angle = lens_step(f,p,speed,dt);
    double reference = LENS_DEFAULT * (tan(f->anchor*half_degree)/tan(angle*half_degree));
    if (__atomic_load_n(f->degrees,__ATOMIC_ACQUIRE)!=f->anchor || !lens_write(f,reference)) {
        fov_release(f);
        f->failed = true;
        log_line(VISE_LOG_ERROR,"GTA6Wheel: native FOV changed or unavailable, leaving it to Vodka");
    }
}
