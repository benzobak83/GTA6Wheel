using static GTA6Wheel.UiLanguage;
namespace GTA6Wheel;

// Percentages of the tuned response, independent of the overall motor limit.
internal sealed class RoadSettings
{
    internal int Main = 100, Damping = 100, Boost = 100, Slide = 100, Vibration = 100, Impact = 100;
    internal int Engine = 100, Shift = 100, Understeer = 100;
    internal VibrationProfile Tuning = new();

    internal RoadSettings Copy() => (RoadSettings)MemberwiseClone();

    internal bool Change(char key)
    {
        static int Next(int n) => n > 0 ? n - 25 : 100;
        switch (char.ToUpperInvariant(key))
        {
            case 'M': Main = Next(Main); break;
            case 'D': Damping = Next(Damping); break;
            case 'B': Boost = Next(Boost); break;
            case 'S': Slide = Next(Slide); break;
            case 'V': Vibration = Next(Vibration); break;
            case 'I': Impact = Next(Impact); break;
            case 'E': Engine = Next(Engine); break;
            case 'G': Shift = Next(Shift); break;
            case 'U': Understeer = Next(Understeer); break;
            default: return false;
        }
        return true;
    }

    public override string ToString() =>
        LocalizeFormat($"M возврат {Main}% · D сопротивление {Damping}% · B слабые силы {Boost}% · S занос {Slide}% · V вибрации {Vibration}% · I удары {Impact}% · E двигатель {Engine}% · G передачи {Shift}% · U снос {Understeer}%");
}

// Observe game frames once, then evaluate the short responses on the wheel clock.
// Magnitudes here are fractions of the user's chosen limit, never driver units.
internal sealed class RoadEffects(long frequency)
{
    private VehicleMotion previous;
    private VehicleDamage lastDamage;
    private long impactStart, bumpStart, lastTick, impulseStamp;
    private double impact, bump, verticalMean, phase, speed, tyreLevel, damageBias;
    private double impulseDelta, impulseSide;
    private bool rolling;
    internal double Hit { get; private set; }
    internal double Surface { get; private set; }
    internal double Flat { get; private set; }
    internal double Pull { get; private set; }

    internal void Reset()
    {
        previous = default;
        lastDamage = default;
        impactStart = bumpStart = lastTick = impulseStamp = 0;
        impulseDelta = impulseSide = 0;
        impact = bump = verticalMean = phase = speed = tyreLevel = damageBias = 0;
        Hit = Surface = Flat = Pull = 0;
        rolling = false;
    }

    internal void Observe(VehicleMotion m, VehicleDamage damage, double mps, double dt, long now, VibrationProfile tuning)
    {
        if (!m.Valid(mps)) { Reset(); return; }
        if (!damage.Valid) damage = default;
        if (previous.Magic == 0 || dt is < .002 or > .1)
        {
            Reset();
            previous = m;
            lastDamage = damage;
            return;
        }

        var old = previous;
        var prior = lastDamage;
        previous = m;
        lastDamage = damage;
        double dx = m.Vx - old.Vx, dy = m.Vy - old.Vy, dz = m.Vz - old.Vz;
        double delta = Math.Sqrt(dx * dx + dy * dy);
        double turn = Math.Atan2(old.Fy * m.Fx - old.Fx * m.Fy, old.Fx * m.Fx + old.Fy * m.Fy);
        double len = Math.Sqrt(m.Fx * m.Fx + m.Fy * m.Fy);
        double side = (m.Fy * dx - m.Fx * dy) / len;
        double forward = (m.Fx * dx + m.Fy * dy) / len;
        double normal = (len * dz - m.Fz * forward) / (9.81 * dt);
        double loss = Math.Sqrt(old.Vx * old.Vx + old.Vy * old.Vy + old.Vz * old.Vz) - mps;
        bool haveBody = damage.Valid && prior.Valid && damage.Health >= 0 && prior.Health >= 0;
        double drop = haveBody ? prior.Health - damage.Health : 0;
        bool struck = damage.Valid && damage.Collision == 1;
        bool confirmed = struck || drop > .001;
        // Reject transforms, bad timing and incompatible velocities. An old MOT1
        // plugin can only suggest an impact via a sharp, plausible loss of speed.
        bool inferred = (!damage.Valid || damage.Collision < 0) && loss > 1.4 && delta / dt > 48 &&
            delta <= 14 && Math.Abs(turn) <= 4 * dt;
        if (Math.Abs(turn) > 8 * dt || delta > 32 || Math.Abs(dz) > 16 ||
            (!confirmed && !inferred && (Math.Abs(turn) > 4 * dt || delta > 18)))
        {
            Reset();
            return;
        }
        speed = mps;
        rolling = m.AllWheels == 1 && mps > 1;
        double moving = Math.Clamp((mps - 1) / 5, 0, 1);
        // A collision flag or body-health change may arrive after the velocity
        // sample. Keep only the strongest recent impulse, never replay a tick.
        if (now - impulseStamp > frequency * .080) impulseStamp = 0;
        if ((delta > .45 && delta / dt > 17 || drop > .001 && delta > .15) &&
            (impulseStamp == 0 || delta > impulseDelta))
        {
            impulseStamp = now;
            impulseDelta = delta;
            impulseSide = side;
        }
        bool collision = confirmed && impulseStamp != 0;
        if ((collision || inferred) && (impactStart == 0 || now - impactStart > frequency * .16))
        {
            // Side of the impulse in the car's own frame. A head-on hit
            // gives a short, balanced judder without a sustained steering bias.
            double direction = Math.Abs(impulseSide) > .25 ? Math.Sign(impulseSide) : 1;
            double severity = Math.Clamp((impulseDelta - .25) / 6 + Math.Clamp(drop * 2, 0, .35), 0, 1);
            impact = direction * (.025 + .073 * Math.Sqrt(severity)) * (collision ? 1 : .65);
            impactStart = now;
        }
        if (impulseStamp != 0 && drop > .001 && Math.Abs(impulseSide) > .4)
            damageBias = Math.Clamp(damageBias - Math.Sign(impulseSide) * Math.Min(drop * .4, .024), -.035, .035);
        if (!haveBody || drop < -.001 || damage.Health >= .999) damageBias = 0;

        // Subtract sustained pitch/grade before exciting the rack. A wheel
        // leaving the ground unloads it. Only a measured landing adds a bump.
        double rough = normal - verticalMean;
        verticalMean += (Math.Clamp(normal, -1, 1) - verticalMean) * (1 - Math.Exp(-dt / .13));
        bool landing = old.AllWheels == 0 && m.AllWheels == 1 && dz > .2;
        // Ordinary pavement in recorded drives often stays below 0.1 g.
        // Keep a small noise floor and use one balanced cycle per ripple.
        double energy = Math.Clamp((Math.Abs(rough) - tuning.Threshold / 1000.0) / .40, 0, 1);
        if (!rolling) { bump = 0; bumpStart = 0; }
        else if (delta / dt <= 45 && !collision && !inferred && (landing || energy > 0) &&
                 (bumpStart == 0 || now - bumpStart >= frequency * .10 || landing))
        {
            bump = -Math.Sign(rough) * (landing ? .065 : tuning.Bump / 1000.0 * Math.Sqrt(energy)) * moving;
            bumpStart = now;
        }

        int mask = damage.Valid && damage.Tyres >= 0 ? damage.Tyres : 0;
        int front = mask & 3, rear = mask >> 2;
        double bias = front == 1 ? -.059 : front == 2 ? .059 : 0;
        Pull = rolling ? Math.Clamp(bias + damageBias, -.070, .070) * moving : 0;
        tyreLevel = rolling ? ((front != 0 ? .032 : 0) + (rear != 0 ? .015 : 0)) * moving : 0;
    }

    internal double Sample(long now, RoadSettings settings)
    {
        double dt = lastTick == 0 ? 0 : Math.Clamp((now - lastTick) / (double)frequency, 0, .1);
        lastTick = now;
        // One pulse per revolution of an estimated 2.1 m circumference tyre.
        phase = (phase + dt * Math.Min(18, speed / 2.1)) % 1;
        double age = (now - impactStart) / (double)frequency;
        Hit = impactStart != 0 && age is >= 0 and < .24
            ? impact * Math.Sin(Math.Tau * age / .16) * Math.Exp(-age / .105) * settings.Impact / 100 : 0;
        age = (now - bumpStart) / (double)frequency;
        Surface = bumpStart != 0 && age is >= 0 and < .10
            ? bump * Math.Sin(Math.Tau * age / .10) * settings.Vibration / 100 : 0;
        Flat = tyreLevel * Math.Sin(Math.Tau * phase) * settings.Vibration / 100;
        return Math.Clamp(Hit + Surface + Flat, -.08, .08);
    }
}
