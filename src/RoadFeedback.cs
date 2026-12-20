namespace GTA6Wheel;

// Estimate steady-state cornering demand, then correct it with measured
// chassis motion when available. Neither input is a tire force sensor.
internal sealed class RoadFeedback(long frequency)
{
    internal ChassisMotion Chassis { get; } = new();
    internal RoadEffects Effects { get; } = new(frequency);
    internal EngineEffects Engine { get; } = new(frequency);
    internal RoadSettings Settings { get; set; } = new();
    private long stamp;
    private double speed, acceleration;

    internal void Reset()
    {
        stamp = 0;
        speed = acceleration = 0;
        Chassis.Reset();
        Effects.Reset();
        Engine.Reset();
    }

    internal ForceCommand Sample(double steering, double rate, double mps, long frameStamp, int limit,
        VehicleMotion motion = default, VehicleDamage damage = default, long? timestamp = null,
        VehicleEngine engine = default, double gas = 0, double brake = 0)
    {
        long now = timestamp ?? frameStamp;
        double travel = Math.Max(0, Math.Abs(steering) - .02) / .98;
        double v = Math.Clamp(mps, 0, 70);
        double v2 = v * v;
        // Approximate lateral acceleration in g, with a 2.7 m wheelbase,
        // 30 degree road wheel lock and steering response falling with speed.
        double demand = v2 * Math.Tan(travel * Math.PI / 6) / (9.81 * (2.7 + .006 * v2));
        // The game publishes fewer frames than the wheel. Differentiate once
        // per game frame and reject discontinuities (e.g. a teleport or crash).
        if (stamp != frameStamp)
        {
            double dt = stamp == 0 ? 0 : (frameStamp - stamp) / (double)frequency;
            double a = dt > 0 ? (mps - speed) / dt : 0;
            Chassis.Observe(motion, mps, dt);
            Chassis.ObserveUndersteer(steering, demand, dt, damage.Collision == 1);
            Effects.Observe(motion, damage, mps, dt, now, Settings.Tuning);
            bool underPower = gas > .15 && brake < .05 && mps > 3 && a is >= -2 and <= 18 &&
                damage.Collision != 1 && (motion.Magic != VehicleMotion.Protocol || motion.AllWheels != 0);
            Engine.Observe(engine, underPower, dt, now);
            if (dt <= 0 || dt > .1 || Math.Abs(a) > 18)
                acceleration = 0;
            else
                acceleration += (Math.Clamp(a, -10, 7) - acceleration) * (1 - Math.Exp(-dt / .18));
            speed = mps;
            stamp = frameStamp;
        }

        int cap = Math.Clamp(limit, 0, ForceFeedback.Ceiling);
        double rolling = v2 / (v2 + 9);
        double load = 1 - .11 * Math.Clamp(acceleration / 7, -1, 1);
        // A broad peak and gradual falloff model the shortening pneumatic
        // trail. Keep a smaller mechanical contribution near the limit.
        double excess = Math.Clamp((demand - .65) / .95, 0, 1);
        double trail = 1 - .40 * excess * excess * (3 - 2 * excess);
        // Ease the response around centre at highway speeds without
        // flattening the peak further into the turn.
        double response = 1.35 / (1 + .85 * v2 / (v2 + 450));
        double lateral = demand <= 1 ? demand : 1 + .35 * Math.Tanh((demand - 1) / .35);
        double tire = .79 * Math.Tanh(response * lateral) * trail * load;
        double caster = .025 + rolling * (.105 + .18 / (1 + v2 / 75));
        double mechanical = caster * Math.Tanh(2.4 * travel);
        // More weight on small corrections at speed. Blend smoothly from
        // 30 to 110 km/h and leave headroom for the tire-load peak.
        double high = Math.Clamp((v * 3.6 - 30) / 80, 0, 1);
        high = high * high * (3 - 2 * high);
        double align = tire + mechanical;
        align += Settings.Boost / 100.0 * (.12 * rolling + high * .54) * align * Math.Max(0, 1 - align);
        double center = -Math.Sign(steering) * cap * align;

        // Parking scrub resists motion without a large static spring.
        // Don't filter through reversals or apply residual damping at rest.
        double damping = -cap * ((.13 + .15 * high) * Math.Tanh(.55 * rate) +
            .075 * (1 - rolling) * Math.Tanh(4 * rate) +
            .016 * rolling * Math.Tanh(3 * rate) * Math.Exp(-travel * 10 - 2 * Math.Abs(rate)));
        (center, damping) = Chassis.Apply(steering, demand, cap, center, damping,
            Settings.Slide / 100.0, Settings.Understeer / 100.0);
        center = (center + cap * Effects.Pull) * (Settings.Main / 100.0);
        damping *= Settings.Damping / 100.0;
        int main = (int)Math.Round(Math.Clamp(center + damping, -cap, cap));
        double vibration = Effects.Sample(now, Settings) + Engine.Sample(now, Settings);
        int detail = (int)Math.Round(cap * Math.Clamp(vibration, -.08, .08));
        int final = Math.Clamp(main + detail, -cap, cap);
        return new(center, damping, final, final - main);
    }
}
