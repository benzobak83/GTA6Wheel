using System.Threading.Channels;

namespace GTA6Wheel;

// Copy values at the point of issue. Never enqueue mutable model or device references.
internal readonly record struct FeedbackSample(
    DateTime Utc, long now, long frequency, DriveTelemetry data, double angle, int limit,
    ForceCommand force, int driverCommand, VehicleMotion motion, VehicleDamage damage,
    VehicleEngine engine, VehicleTraction traction, bool Available, double Forward, double Side,
    double Yaw, double LateralG, double VerticalG, double Contact, double Slip, double Target,
    double Slide, double Understeer, double Hit, double Surface, double Flat, double Pull,
    double Vibration, double Shift, long WheelStamp, long ReadEnd, long BeforeRenew, long AfterRenew,
    bool Restart, double Rate, double Demand, double Confidence, double Deficit, double DetailRaw,
    int Main, int Detail, int Command, long Dropped)
{
    internal void Write(TextWriter legacy, TextWriter? diagnostics)
    {
        double kph = data.Mps * 3.6;
        long session = data.Bridge;
        uint profile = data.Profile;
        double age = (now - data.Stamp) * 1000.0 / frequency;
        string row = FormattableString.Invariant(
            $"{Utc:O},{now},{frequency},{data.Game},{session:X},{data.Trip},{profile:X8},{data.Frame},{kph:F4},{angle:F6},{force.Centering:F3},{force.Damping:F3},{Command},{limit},{age:F3},{driverCommand}");
        row += FormattableString.Invariant($",{(Available ? 1 : 0)},{Forward:F4},{Side:F4},{Yaw:F4},{LateralG:F4},{VerticalG:F4},{Contact:F3},{Slip:F4},{Target:F4},{Slide:F4},{motion.Fx},{motion.Fy},{motion.Fz},{motion.Vx},{motion.Vy},{motion.Vz},{motion.AllWheels}");
        row += FormattableString.Invariant($",{(damage.Valid ? damage.Collision : -1)},{(damage.Valid ? damage.Health : -1):F5},{(damage.Valid ? damage.Tyres : -1)},{Hit:F5},{Surface:F5},{Flat:F5},{Pull:F5},{force.Detail}");
        row += FormattableString.Invariant($",{(engine.Valid ? engine.Rpm : -1):F1},{Vibration:F5},{Shift:F5}");
        row += FormattableString.Invariant($",{(traction.Valid ? traction.Value : -1):F5},{Understeer:F5}");
        legacy.WriteLine(row);
        if (diagnostics == null) return;
        double rawMain = force.Centering + force.Damping + force.Kickback + force.SurfaceMain;
        int mainTarget = force.Final - force.Detail;
        int detailTarget = force.RequestedDetail ?? force.Detail;
        int rawSum = mainTarget + detailTarget;
        diagnostics.WriteLine(FormattableString.Invariant(
            $"sample,{now},{WheelStamp},{ReadEnd},{data.Stamp},{data.Sequence},{BeforeRenew},{AfterRenew},{(Restart ? 1 : 0)},{Rate:G9},{Demand:G9},{Confidence:G9},{Deficit:G9},{rawMain:G9},{Hit+Surface+Flat:G9},{DetailRaw:G9},{mainTarget},{detailTarget},{rawSum},{force.Final},{Main},{Detail},{Main+Detail},{Command},{Dropped},,{force.Kickback:G9}"));
    }
}

internal sealed class FeedbackJournal : IDisposable
{
    private readonly record struct Entry(FeedbackSample Sample, long Time, string? Reason);
    private readonly Channel<Entry> entries = Channel.CreateBounded<Entry>(
        new BoundedChannelOptions(1024) { SingleWriter = true, SingleReader = true });
    private readonly StreamWriter legacy, diagnostics;
    private readonly Task worker;
    private volatile Exception? failure;
    private long dropped;
    internal long Dropped => Interlocked.Read(ref dropped);

    internal FeedbackJournal(string path)
    {
        legacy = Open(path);
        try
        {
            diagnostics = Open(Path.Combine(Path.GetDirectoryName(path)!, "diagnostics-v1-" + Path.GetFileName(path)));
            legacy.WriteLine("utc,qpc,hz,game,bridge,trip,profile,frame,kmh,steering,centering,damping,command,limit,ageMs,driverCommand" +
                ",motion,forwardMps,sideMps,yawRadSec,lateralG,verticalG,contact,slipRad,target,slide,fx,fy,fz,vx,vy,vz,allWheels,collision,bodyHealth,tyres,hit,surface,flat,pull,detail,rpm,engine,shift,traction,understeer");
            diagnostics.WriteLine("event,qpc,wheelStart,wheelEnd,frameStamp,sequence,renewStart,renewEnd,restart,rate,demand,confidence,deficit,mainRaw,roadRaw,detailRaw,mainTarget,detailTarget,sumRaw,preMix,main,detail,sum,command,dropped,reason,kickback");
            legacy.Flush();
            diagnostics.Flush();
            worker = Task.Run(Drain);
        }
        catch
        {
            diagnostics?.Dispose();
            legacy.Dispose();
            throw;
        }
    }

    private static StreamWriter Open(string path) =>
        new(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));

    internal void CheckHealth()
    {
        if (failure is { } error) throw new IOException(error.Message, error);
    }

    internal void Post(in FeedbackSample sample)
    {
        CheckHealth();
        if (!entries.Writer.TryWrite(new(sample, 0, null))) Interlocked.Increment(ref dropped);
    }

    internal void Transition(long time, string reason)
    {
        if (!entries.Writer.TryWrite(new(default, time, reason))) Interlocked.Increment(ref dropped);
    }

    private async Task Drain()
    {
        try
        {
            await foreach (var entry in entries.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                if (entry.Reason == null) entry.Sample.Write(legacy, diagnostics);
                else
                {
                    string reason = entry.Reason.Replace('"', '\'').Replace('\n', ' ').Replace('\r', ' ');
                    diagnostics.WriteLine($"stop,{entry.Time}{new string(',', 23)}{Dropped},\"{reason}\",0");
                    legacy.Flush();
                    diagnostics.Flush();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            failure = ex;
        }
    }

    public void Dispose()
    {
        entries.Writer.TryComplete();
        worker.GetAwaiter().GetResult();
        try { diagnostics.Dispose(); }
        finally { legacy.Dispose(); }
    }
}
