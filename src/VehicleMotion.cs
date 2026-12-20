using System.Runtime.InteropServices;

namespace GTA6Wheel;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct VehicleDamage(uint Magic, int Collision, float Health, int Tyres)
{
    internal const uint Protocol = 0x31474D44;
    internal const int Size = 16;
    internal bool Valid => Magic == Protocol && Collision is >= -1 and <= 1 &&
        (Health == -1 || Health is >= 0 and <= 1) && Tyres is >= -1 and <= 15;
}

// Optional MOT1 extension, inside the same seqlock as speed and trip identity.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct VehicleMotion(uint Magic, float Fx, float Fy, float Fz,
    float Vx, float Vy, float Vz, int AllWheels)
{
    internal const uint Protocol = 0x31544F4D;
    internal const int Size = 32;

    internal bool Valid(double speed)
    {
        if (Magic != Protocol || AllWheels is < -1 or > 1 || speed is < 0 or > 150) return false;
        double planar = Fx * Fx + Fy * Fy;
        double length = Math.Sqrt(Vx * Vx + Vy * Vy + Vz * Vz);
        return planar > .49 && planar + Fz * Fz is >= .95 and <= 1.05 &&
            Math.Abs(length - speed) <= .6 + .05 * speed;
    }
}

// Positive X in the wheel profile means right. In the game's horizontal
// plane a forward vector (fx, fy) therefore has right vector (fy, -fx).
internal sealed class ChassisMotion
{
    private VehicleMotion previous;
    private double confidence, vertical, yaw, slip, front, contact = 1;
    private double shortfallTime;
    private int turnDirection;
    internal bool Available => previous.Magic == VehicleMotion.Protocol;
    internal double Forward { get; private set; }
    internal double Side { get; private set; }
    internal double LateralG { get; private set; }
    internal double Target { get; private set; }
    internal double Slide { get; private set; }
    internal double Understeer { get; private set; }
    internal double Contact => contact;
    internal double Yaw => yaw;
    internal double VerticalG => vertical;
    internal double Slip => slip;

    internal void Reset()
    {
        previous = default;
        Forward = Side = LateralG = Target = Slide = 0;
        confidence = vertical = yaw = slip = front = 0;
        shortfallTime = Understeer = 0;
        turnDirection = 0;
        contact = 1;
    }

    private static double Fade(double value, double from, double to)
    {
        double t = Math.Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    internal void Observe(VehicleMotion m, double speed, double dt)
    {
        if (!m.Valid(speed)) { Reset(); return; }
        double len = Math.Sqrt(m.Fx * m.Fx + m.Fy * m.Fy);
        double fx = m.Fx / len, fy = m.Fy / len;
        var old = previous;
        if (!Available || dt is < .002 or > .1)
        {
            Reset();
            previous = m;
            return;
        }

        double turn = Math.Atan2(old.Fy * fx - old.Fx * fy, old.Fx * fx + old.Fy * fy) / dt;
        double ax = (m.Vx - old.Vx) / dt, ay = (m.Vy - old.Vy) / dt;
        double az = (m.Vz - old.Vz) / dt;
        // A discontinuity must never become a kick or a countersteer request.
        if (Math.Abs(turn) > 4 || ax * ax + ay * ay + az * az > 45 * 45)
        {
            Reset();
            return;
        }
        previous = m;
        Forward = fx * m.Vx + fy * m.Vy;
        Side = fy * m.Vx - fx * m.Vy;
        double fast = 1 - Math.Exp(-dt / .065);
        double slow = 1 - Math.Exp(-dt / .13);
        confidence += (1 - confidence) * slow;
        yaw += (turn - yaw) * fast;
        LateralG += (Math.Clamp((fy * ax - fx * ay) / 9.81, -1.6, 1.6) - LateralG) * slow;
        // Project world acceleration onto the road normal inferred from pitch.
        double normalG = (len * az - m.Fz * (fx * ax + fy * ay)) / 9.81;
        vertical += (Math.Clamp(normalG, -.9, .9) - vertical) * fast;
        contact += ((m.AllWheels == 0 ? .20 : 1) - contact) * (m.AllWheels == 0 ? fast : slow);

        // Estimate the front axle's travel direction at 1.25 m ahead of the
        // reference point. Reject reverse, spin, missing contact and low speed.
        double bodyAngle = Math.Atan2(Side, Forward);
        double frontAngle = Math.Atan2(Side + yaw * 1.25, Forward);
        bool canFollow = Forward >= 4 && m.AllWheels == 1 && Math.Abs(bodyAngle) <= 1.05 &&
            Math.Sign(bodyAngle) == Math.Sign(frontAngle);
        if (!canFollow || Math.Sign(front) != Math.Sign(frontAngle))
        {
            slip = front = Target = Slide = 0;
            if (!canFollow) return;
        }
        slip += (bodyAngle - slip) * fast;
        front += (frontAngle - front) * fast;
        double strength = Fade(Forward, 4, 9) * Fade(Math.Abs(slip), .055, .185) *
            Fade(Math.Abs(front), .035, .12) * (1 - Fade(Math.Abs(bodyAngle), .60, 1.05));
        Target = strength > 0 ? Math.Clamp(front / (Math.PI / 6), -.36, .36) : 0;
        Slide = Math.Min(strength * confidence, Slide + 5 * dt);
    }

    // Compare the intended curve with BOTH body rotation and actual lateral
    // acceleration. A delayed turn-in or the rear stepping out is not enough.
    internal void ObserveUndersteer(double steering, double demand, double dt, bool collision)
    {
        int direction = Math.Sign(steering);
        if (turnDirection != direction)
        {
            turnDirection = direction;
            shortfallTime = Understeer = 0;
        }
        double yawG = Forward * yaw / 9.81;
        double rearAngle = Math.Atan2(Side - 1.45 * yaw, Forward);
        if (!Available || confidence == 0 || previous.AllWheels != 1 || Forward <= 8 ||
            collision || direction == 0 || Slide > .05 || Math.Abs(rearAngle) >= .12 ||
            direction * yawG < -.08 || direction * LateralG < -.08)
        {
            shortfallTime = Understeer = 0;
            return;
        }

        // Cap the requested acceleration so full lock alone cannot guarantee
        // a washout. Allow the car time to react to a new steering input.
        double response = Math.Max(Math.Abs(yawG), Math.Abs(LateralG));
        double ratio = response / Math.Clamp(demand, .45, 1.65);
        double deficit = Fade(demand, .45, .95) * (1 - Fade(ratio, .30, .85));
        shortfallTime = deficit > 0 ? shortfallTime + dt : 0;
        double target = shortfallTime > .12
            ? deficit * Fade(Forward, 8, 13) * (1 - Fade(Math.Abs(rearAngle), .06, .12)) : 0;
        Understeer += (target - Understeer) * (1 - Math.Exp(-dt / (target > Understeer ? .10 : .14)));
        if (Understeer < .001) Understeer = 0;
    }

    internal (double Center, double Damping) Apply(double steering, double demand, int cap,
        double center, double damping, double slideGain, double understeerGain)
    {
        if (!Available || confidence == 0) return (center, damping);
        // Compare actual lateral response with estimated cornering demand.
        // In a wide turn with little response the rim should unload.
        double ratio = Math.Clamp(Math.Abs(LateralG) / Math.Max(.15, demand), 0, 1.25);
        double grip = 1 + .46 * (ratio - 1) * Fade(demand, .15, .65) * Fade(Forward, 4, 12);
        double reverse = 1 - .65 * Fade(-Forward, .5, 5);
        double load = 1 + confidence * (grip * reverse - 1);
        double align = center * load;
        // Unload only the centering torque, never the countersteer or damping.
        if (Math.Sign(steering) == turnDirection)
            align *= 1 - .35 * Understeer * understeerGain;
        double follow = cap * .38 * Math.Tanh(4 * (Target - steering));
        align += (follow - align) * Slide * slideGain;
        // A bump modulates existing load only. No synthetic oscillation on a straight.
        align *= contact * (1 + .15 * vertical);
        damping *= (.35 + .65 * contact) * (1 - .40 * Slide * slideGain);
        return (align, damping);
    }
}
