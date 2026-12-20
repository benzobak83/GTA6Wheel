namespace GTA6Wheel;

// RPM1 is independent of chassis and damage telemetry. Detect a shift once
// per game frame, then synthesize both effects at the wheel polling rate.
internal sealed class EngineEffects(long frequency)
{
    private long tick, shiftStart;
    private bool running;
    private double phase, revs, peak;
    internal double Vibration { get; private set; }
    internal double Shift { get; private set; }

    internal void Reset()
    {
        tick = shiftStart = 0;
        running = false;
        phase = revs = peak = Vibration = Shift = 0;
    }

    internal void Observe(VehicleEngine engine, bool underPower, double dt, long now)
    {
        if (dt is < .002 or > .1)
        {
            Reset();
            dt = 0;
        }
        if (!engine.Valid || engine.Rpm == 0)
        {
            Reset();
            return;
        }

        // A decaying peak catches drops spread over several frames while
        // ignoring gradual changes. Release the peak on lift-off or braking.
        running = true;
        double rpm = engine.Rpm;
        revs = Math.Clamp((rpm - 800) / 6200, 0, 1);
        if (!underPower || (shiftStart != 0 && now - shiftStart < .35 * frequency))
        {
            peak = 0;
            return;
        }
        peak = Math.Max(rpm, peak - 3000 * dt);
        if (peak >= 2200 && rpm >= 1000 && peak - rpm >= Math.Max(500, .12 * peak))
        {
            shiftStart = now;
            peak = 0;
        }
    }

    internal double Sample(long now, RoadSettings settings)
    {
        if (!running) return 0;
        double dt = tick == 0 ? 0 : (now - tick) / (double)frequency;
        tick = now;
        // Integrate frequency so tuning changes and RPM keep a continuous phase.
        var tuning = settings.Tuning;
        double hz = tuning.IdleHz + (tuning.PeakHz - tuning.IdleHz) * revs;
        double amplitude = (tuning.Idle + (tuning.Peak - tuning.Idle) * revs) / 1000.0;
        phase = (phase + dt * hz) % 1;
        Vibration = amplitude * Math.Sin(Math.Tau * phase) * settings.Engine / 100;
        double age = (now - shiftStart) / (double)frequency;
        Shift = shiftStart != 0 && age is >= 0 and < .12
            ? .036 * Math.Sin(Math.Tau * age / .12) * settings.Shift / 100 : 0;
        return Vibration + Shift;
    }
}
