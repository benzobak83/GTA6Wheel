#pragma once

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

// Resolve a RIP-relative operand only inside the loaded module.
static BYTE *lens_operand(BYTE *image, DWORD size, const BYTE *disp)
{
    int32_t offset;
    memcpy(&offset,disp,sizeof offset);
    int64_t rva = (disp-image) + 4 + (int64_t)offset;
    return rva >= 0 && rva < size ? image+rva : NULL;
}

static bool lens_page(BYTE *image, BYTE *address, DWORD protection)
{
    MEMORY_BASIC_INFORMATION region;
    return address && VirtualQuery(address,&region,sizeof region) &&
           region.AllocationBase == image && region.State == MEM_COMMIT &&
           !(region.Protect & PAGE_GUARD) && (region.Protect & protection);
}

static bool lens_bind(Fov *f, BYTE *image)
{
    if (!image) return false;
    IMAGE_NT_HEADERS *nt = (void *)(image + ((IMAGE_DOS_HEADER *)image)->e_lfanew);
    DWORD size = nt->OptionalHeader.SizeOfImage;
    IMAGE_SECTION_HEADER *section = IMAGE_FIRST_SECTION(nt);
    Fov match = {0};
    for (unsigned i=0; i<nt->FileHeader.NumberOfSections; ++i, ++section) {
        if (memcmp(section->Name,".text",6)) continue;
        DWORD start = section->VirtualAddress, length = section->Misc.VirtualSize;
        if (start >= size || length > size-start || length < 16) return false;
        BYTE *code = image+start;
        // Other plugins can split .text into regions with different protections.
        for (BYTE *page=code; page<code+length; ) {
            MEMORY_BASIC_INFORMATION region;
            if (!VirtualQuery(page,&region,sizeof region) || region.AllocationBase != image ||
                region.State != MEM_COMMIT || (region.Protect & PAGE_GUARD) ||
                !(region.Protect & (PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY)))
                return false;
            page = (BYTE *)region.BaseAddress+region.RegionSize;
        }

        // vmulsd by 9/16 followed by vdivsd by tan(27 degrees).
        for (DWORD j=0; j<=length-16; ++j) {
            BYTE *scale = code+j;
            if (memcmp(scale,"\xc5\xfb\x59\x05",4) || memcmp(scale+8,"\xc5\x7b\x5e\x0d",4)) continue;
            BYTE *ratio = lens_operand(image,size,scale+4);
            BYTE *ref = lens_operand(image,size,scale+12);
            if (!ratio || !ref || (uintptr_t)ref % 8 || ref-ratio != 8 ||
                !lens_page(image,ratio,PAGE_READONLY) || !lens_page(image,ref,PAGE_READONLY) ||
                *(LONG64 *)ratio != lens_bits(9./16) || *(LONG64 *)ref != lens_bits(LENS_DEFAULT)) continue;

            // Both byte loads branch to the same exit. The intervening
            // stack store uses either an 8-bit or a 32-bit displacement.
            for (DWORD k=j>2048 ? j-2048 : 0; k+45<=j; ++k) {
                BYTE *angle = code+k;
                if (memcmp(angle,"\x0f\xb6\x05",3) ||
                    memcmp(angle+7,"\x84\xc0\x0f\x84",4) ||
                    memcmp(angle+15,"\x0f\xb6\xc0\xc5\xd2\x2a\xc0\xc5\xfa\x11",10) ||
                    (angle[25]!=0x45 && angle[25]!=0x85)) continue;
                BYTE *view = angle+(angle[25]==0x45 ? 27 : 30);
                BYTE *exit_target = lens_operand(image,size,angle+11);
                if (memcmp(view,"\x0f\xb6\x05",3) || memcmp(view+7,"\x84\xc0\x0f\x84",4) ||
                    !exit_target || exit_target != lens_operand(image,size,view+11)) continue;
                BYTE *degrees = lens_operand(image,size,angle+3);
                BYTE *slot = lens_operand(image,size,view+3);
                DWORD writable = PAGE_READWRITE | PAGE_WRITECOPY;
                if (degrees == slot || !lens_page(image,degrees,writable) ||
                    !lens_page(image,slot,writable)) continue;
                if (match.slot) return false; // Ambiguous camera data.
                match.degrees = (char *)degrees;
                match.slot = (char *)slot;
                match.reference = (LONG64 *)ref;
            }
        }
    }
    if (!match.slot) return false;
    *f = match;
    return true;
}

static void fov_init(void)
{
    fov = (Fov){0};
    lens_bind(&fov,(BYTE *)GetModuleHandleW(NULL));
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
