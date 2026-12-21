namespace GTA6Wheel;

// Observe game frames once, then evaluate the short responses on the wheel clock.
// Magnitudes here are fractions of the user's chosen limit, never driver units.
internal sealed class RoadEffects(long frequency)
{
    private VehicleMotion previous;
    private VehicleDamage lastDamage;
    private long impactStart, bumpStart, lastTick, impulseStamp, lastImpactFrame;
    private double impact, bump, bumpDuration, verticalMean, phase, speed, tyreLevel, damageBias;
    private double impulseDelta, impulseSide;
    private bool rolling, landingPulse;
    private RackStroke current, previousStroke;

    // A sharp deflection and a longer, weaker rebound have equal and
    // opposite areas. Sample on the wheel clock even between game frames.
    private readonly record struct RackStroke(long Start, double Amplitude)
    {
        internal const double Duration = .200;
        internal bool Finished(long now, long frequency) => Start == 0 || now - Start >= Duration * frequency;
        internal double At(long now, long frequency)
        {
            double age = (now - Start) / (double)frequency;
            if (age < 0 || Finished(now, frequency)) return 0;
            return age < .080
                ? Amplitude * Math.Sin(Math.PI * age / .080)
                : -Amplitude * (2.0 / 3) * Math.Sin(Math.PI * (age - .080) / .120);
        }
    }

    internal double Hit { get; private set; }
    internal double Surface { get; private set; }
    internal double SurfaceMain { get; private set; }
    internal double Flat { get; private set; }
    internal double Pull { get; private set; }

    internal void Reset()
    {
        previous = default;
        current = previousStroke = default;
        lastDamage = default;
        impactStart = bumpStart = lastTick = impulseStamp = lastImpactFrame = 0;
        impulseDelta = impulseSide = 0;
        impact = bump = bumpDuration = verticalMean = phase = speed = tyreLevel = damageBias = 0;
        Hit = Surface = SurfaceMain = Flat = Pull = 0;
        landingPulse = rolling = false;
    }

    internal void Observe(VehicleMotion m, VehicleDamage damage, double mps, double dt, long now, long frameStamp, VibrationProfile tuning)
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
        if (frameStamp - impulseStamp > frequency * 80 / 1000) impulseStamp = 0;
        if ((delta > .45 && delta / dt > 17 || drop > .001 && delta > .15) &&
            (impulseStamp == 0 || delta > impulseDelta))
        {
            impulseStamp = frameStamp;
            impulseDelta = delta;
            impulseSide = side;
        }
        bool collision = confirmed && impulseStamp != 0;
        if ((collision || inferred) && (impactStart == 0 || frameStamp - lastImpactFrame > frequency * .16))
        {
            // Side of the impulse in the car's own frame. A head-on hit
            // gives a short, balanced judder without a sustained steering bias.
            double direction = Math.Abs(impulseSide) > .25 ? Math.Sign(impulseSide) : 1;
            double severity = Math.Clamp((impulseDelta - .25) / 6 + Math.Clamp(drop * 2, 0, .35), 0, 1);
            impact = direction * (.025 + .073 * Math.Sqrt(severity)) * (collision ? 1 : .65);
            impactStart = now;
            lastImpactFrame = frameStamp;
        }
        if (impulseStamp != 0 && drop > .001 && Math.Abs(impulseSide) > .4)
            damageBias = Math.Clamp(damageBias - Math.Sign(impulseSide) * Math.Min(drop * .4, .024), -.035, .035);
        if (!haveBody || drop < -.001 || damage.Health >= .999) damageBias = 0;

        // Subtract sustained pitch/grade before exciting the rack. A wheel
        // leaving the ground unloads it. Only a measured landing adds a bump.
        double rough = normal - verticalMean;
        // Free fall and landing deceleration are not pavement. Keep the
        // landing pulse, then reacquire the background on settled contact.
        if (landingPulse && now - bumpStart >= frequency / 10) landingPulse = false;
        if (m.AllWheels != 1 || old.AllWheels != 1 || landingPulse)
            verticalMean = 0;
        else
            verticalMean += (Math.Clamp(normal, -1, 1) - verticalMean) * (1 - Math.Exp(-dt / .13));
        bool landing = old.AllWheels == 0 && m.AllWheels == 1 && dz > .2;
        // Ordinary pavement in recorded drives often stays below 0.1 g.
        // Keep a small noise floor and use one balanced cycle per ripple.
        double excess = Math.Abs(rough) - tuning.Threshold / 1000.0;
        double energy = Math.Clamp(excess / .40, 0, 1);
        double along = (m.Fx * m.Vx + m.Fy * m.Vy) / len;
        double cornerG = turn * along / (9.81 * dt);
        double lateralG = side / (9.81 * dt) - cornerG;
        // MOT1 measures the body, not individual tyres. Require a vertical
        // transient AND actual normal acceleration so a fading mean, flat
        // corner or pure lateral slide cannot excite the steering rack.
        // The game can keep Collision high for seconds after a scrape.
        // Reject its onset, actual impacts and their initial aftermath.
        bool crash = (struck && prior.Collision != 1) || drop > .001 || collision || inferred ||
            (impactStart != 0 && now - impactStart < frequency * .16);
        if (!rolling || old.AllWheels != 1 || landingPulse || along <= 2 || crash ||
            delta / dt > 45 || Math.Abs(dz) / dt > 45 || tuning.Kickback == 0)
            current = previousStroke = default;
        else if (excess > .075 && Math.Abs(normal) > .075)
        {
            // A lateral jolt beyond the turn rate supplies the direction.
            // Otherwise compression loads the outside tyre in a turn.
            // On a straight give a smaller balanced response like Surface.
            double direction = Math.Abs(lateralG) >= .12 ? Math.Sign(lateralG) :
                -Math.Sign(rough) * (Math.Abs(cornerG) > .15 ? .8 * Math.Sign(cornerG) : .6);
            double severity = Math.Clamp((excess - .075) / .32, 0, 1);
            double speedGain = Math.Clamp((along - 2) / 5, 0, 1);
            double amplitude = direction * Math.Sqrt(severity) * speedGain;
            bool stronger = Math.Abs(amplitude) > 1.5 * Math.Abs(current.Amplitude);
            if (previousStroke.Finished(now, frequency) &&
                (stronger || now - current.Start >= frequency * RackStroke.Duration / 2))
            {
                previousStroke = current;
                current = new(now, amplitude);
            }
        }
        if (!rolling) { bump = 0; bumpStart = 0; landingPulse = false; }
        else if (delta / dt <= 45 && !collision && !inferred && (landing || energy > 0))
        {
            // Store the waveform independently of the live bump slider.
            double amplitude = (landing ? 1 : Math.Sqrt(energy)) * moving;
            // A ripple on the preceding frame must not mask a much larger
            // jolt. Avoid restarting on every sample of the same compression.
            bool stronger = !landingPulse && amplitude > 1.5 * Math.Abs(bump);
            if (landing || bumpStart == 0 || now - bumpStart >= frequency * bumpDuration || stronger)
            {
                // A longer stroke makes sharp bumps distinct from engine buzz.
                // Use lateral impulse beyond normal cornering when available.
                int direction = !landing && Math.Abs(lateralG) > .3
                    ? Math.Sign(lateralG) : -Math.Sign(rough);
                bump = direction * amplitude;
                bumpDuration = landing ? .10 : .10 + .075 * Math.Clamp((energy - .1) / .9, 0, 1);
                bumpStart = now;
                landingPulse = landing;
            }
        }

        int mask = damage.Valid && damage.Tyres >= 0 ? damage.Tyres : 0;
        int front = mask & 3, rear = mask >> 2;
        double bias = front == 1 ? -.059 : front == 2 ? .059 : 0;
        Pull = rolling ? Math.Clamp(bias + damageBias, -.070, .070) * moving : 0;
        tyreLevel = rolling ? ((front != 0 ? .032 : 0) + (rear != 0 ? .015 : 0)) * moving : 0;
    }

    internal double Kickback(long now, RoadSettings settings)
    {
        if (settings.Vibration == 0 || settings.Tuning.Kickback == 0)
        {
            current = previousStroke = default;
            return 0;
        }
        double stroke = current.At(now, frequency) + previousStroke.At(now, frequency);
        return Math.Clamp(stroke, -1, 1) * settings.Tuning.Kickback / 100 * settings.Vibration / 100;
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
        double wave = bumpStart != 0 && age >= 0 && age < bumpDuration
            ? bump * Math.Sin(Math.Tau * age / bumpDuration) * settings.Vibration / 100 : 0;
        // Keep the original 0–8% waveform on the vibration channel. Route
        // only the extra bump strength through the main force protections.
        int strength = landingPulse ? 65 : settings.Tuning.Bump;
        double texture = wave * Math.Min(strength, VibrationProfile.MaxAmplitude) / 1000;
        SurfaceMain = wave * Math.Max(0, strength - VibrationProfile.MaxAmplitude) / 1000;
        Surface = texture + SurfaceMain;
        Flat = tyreLevel * Math.Sin(Math.Tau * phase) * settings.Vibration / 100;
        return Math.Clamp(Hit + texture + Flat, -.08, .08);
    }
}
