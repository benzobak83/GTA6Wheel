using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace GTA6Wheel;

// RPM1 follows the 8-byte POS1 status. Zero means stopped, default means unavailable.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct VehicleEngine(uint Magic, float Rpm)
{
    internal const uint Protocol = 0x314D5052;
    internal const int Offset = 136, Size = 8;
    internal bool Valid => Magic == Protocol && Rpm is >= 0 and <= 20000;
}

// TRC1 is diagnostic only. A single reading cannot distinguish the two axles.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct VehicleTraction(uint Magic, float Value)
{
    internal const uint Protocol = 0x31435254;
    internal const int Offset = VehicleEngine.Offset + VehicleEngine.Size, Size = 8;
    internal bool Valid => Magic == Protocol && Value is >= 0 and <= 1;
}

// S3T1 in wheel.c, Windows x64. All timestamps use QueryPerformanceCounter.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct DriveTelemetry(
    ulong Sequence, uint Magic, uint Version, long Game, long Bridge, long Trip,
    long Stamp, long Frequency, uint Frame, uint Profile, float Mps, uint Active,
    uint Pid, uint Reserved = 0)
{
    internal const string Name = @"Local\GTA6Wheel.S3.v1";
    internal const uint Protocol = 0x31543353;
    internal const int Size = 80;

    internal static DriveTelemetry Read(string name = Name) => Read(out _, name);

    internal static DriveTelemetry Read(out VehicleMotion motion, string name = Name) => Read(out motion, out _, name);

    internal static DriveTelemetry Read(out VehicleMotion motion, out VehicleDamage damage, string name = Name) =>
        Read(out motion, out damage, out _, out _, name);

    internal static DriveTelemetry Read(out VehicleMotion motion, out VehicleDamage damage,
        out VehicleEngine engine, out VehicleTraction traction, string name = Name)
    {
        motion = default;
        damage = default;
        engine = default;
        traction = default;
        try
        {
            // Do not pin a mapping after a plugin reload or game crash.
            using var map = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
            using var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            if (view.Capacity < Size) return default;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                ulong sequence = view.ReadUInt64(0);
                Thread.MemoryBarrier();
                view.Read(0, out DriveTelemetry data);
                VehicleMotion extra = default;
                if (view.Capacity >= Size + VehicleMotion.Size) view.Read(Size, out extra);
                VehicleDamage state = default;
                if (view.Capacity >= Size + VehicleMotion.Size + VehicleDamage.Size)
                    view.Read(Size + VehicleMotion.Size, out state);
                VehicleEngine motor = default;
                if (view.Capacity >= VehicleEngine.Offset + VehicleEngine.Size)
                    view.Read(VehicleEngine.Offset, out motor);
                VehicleTraction grip = default;
                if (view.Capacity >= VehicleTraction.Offset + VehicleTraction.Size)
                    view.Read(VehicleTraction.Offset, out grip);
                Thread.MemoryBarrier();
                if (sequence != 0 && (sequence & 1) == 0 &&
                    sequence == data.Sequence && sequence == view.ReadUInt64(0))
                {
                    if (data.Active == 1 && extra.Valid(data.Mps)) motion = extra;
                    if (data.Active == 1 && state.Valid) damage = state;
                    if (data.Active == 1 && motor.Valid) engine = motor;
                    if (data.Active == 1 && grip.Valid) traction = grip;
                    return data;
                }
                Thread.SpinWait(8);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Missing, inaccessible or incompatible telemetry never blocks S2.
        }
        return default;
    }

    internal bool Valid(long now, long frequency, long bridge, uint profile, uint foreground) =>
        Pid == foreground && ActiveDrive(now, frequency, bridge, profile);

    // Only the input curve can use the trip marker alone. Force also needs
    // the foreground process check above on every poll.
    internal bool ActiveDrive(long now, long frequency, long bridge, uint profile) =>
        Sequence != 0 && (Sequence & 1) == 0 && Magic == Protocol && Version == 1 &&
        Active == 1 && Reserved == 0 && Pid != 0 &&
        Game > 0 && Game <= Stamp && Trip >= Game && Trip <= now &&
        Bridge != 0 && Bridge == bridge && Profile == profile &&
        frequency > 0 && Frequency == frequency && Stamp <= now && now - Stamp <= frequency / 10 &&
        float.IsFinite(Mps) && Mps >= 0;

    // Unchanged frames are usable only until their original QPC deadline.
    internal bool Continues(DriveTelemetry previous) =>
        this == previous ||
        (Game == previous.Game && Pid == previous.Pid && Trip == previous.Trip &&
         Bridge == previous.Bridge && Profile == previous.Profile &&
         Sequence > previous.Sequence && unchecked((int)(Frame - previous.Frame)) > 0 &&
         Stamp > previous.Stamp && Stamp - previous.Stamp <= Frequency / 10);
}
