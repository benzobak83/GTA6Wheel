using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Xunit;

namespace GTA6Wheel.Tests;

public class OpenTrackTests
{
    internal static byte[] Packet(double yaw, double pitch)
    {
        double[] axes = [12, -8, 2, yaw, pitch, 75];
        var bytes = new byte[48];
        Buffer.BlockCopy(axes, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    [Theory]
    [InlineData(12.34, -6.78, false, false, false, 1234, 678)]
    [InlineData(-25, 30, false, false, false, -2500, -3000)]
    [InlineData(180, 90, false, false, false, 11000, -4500)]
    [InlineData(180, 90, true, true, false, -11000, 4500)]
    [InlineData(-20, 10, true, false, true, 2000, 0)]
    [InlineData(20, 10, false, true, false, 2000, 1000)]
    [InlineData(0, 0, false, false, false, 0, 0)]
    public void MapsAnglesToPose(double yaw, double pitch, bool x, bool y, bool horizontal, int right, int down)
    {
        var pose = new OpenTrackPose(new(4242, x, y, horizontal));
        Assert.True(pose.Accept(Packet(yaw, pitch), 10));
        ulong data = pose.Input.Read(10, 0);
        Assert.Equal(LookInput.Magic, (uint)data);
        Assert.Equal(right, (short)(data >> 32));
        Assert.Equal(down, (short)(data >> 48));
        Assert.Equal((10L, right / 100.0, -down / 100.0), pose.Input.LatestAngles);
    }

    [Fact]
    public void InvalidPacketsCannotKeepOldPoseAlive()
    {
        var pose = new OpenTrackPose(new());
        long late = Stopwatch.Frequency;
        Assert.True(pose.Accept(Packet(11, 12), 1));
        foreach (var bad in new[] { new byte[0], new byte[47], new byte[49],
            Packet(double.NaN, 0), Packet(1, double.PositiveInfinity) })
            Assert.False(pose.Accept(bad, late));
        Assert.Equal(0UL, pose.Input.Read(late, 0));
        Assert.True(pose.Accept(Packet(0, 0), late));
        Assert.Equal((ulong)LookInput.Magic, pose.Input.Read(late, 0));
    }

    [Fact]
    public void HoldingPsTakesOneLocalCenterFromNextValidPacket()
    {
        var pose = new OpenTrackPose(new());
        long t = Stopwatch.Frequency;
        pose.Input.Read(1, 32);
        pose.Input.Read(t, 32);
        Assert.False(pose.Accept([], t));
        pose.Accept(Packet(25, 10), t);
        Assert.Equal((ulong)LookInput.Magic, pose.Input.Read(t, 0));
        pose.Accept(Packet(35, -5), t + 1);
        Assert.Equal((t + 1, 10.0, -15.0), pose.Input.LatestAngles);
    }

    [Fact]
    public async Task LoopbackWaitsForLateSenderResumesAndReleasesPort()
    {
        using var sender = new UdpClient(AddressFamily.InterNetwork);
        int port;
        using (var receiver = new OpenTrackReceiver(new(0)))
        {
            port = receiver.Endpoint.Port;
            Assert.Equal(IPAddress.Loopback, receiver.Endpoint.Address);
            Assert.Throws<IOException>(() => new OpenTrackReceiver(new(port)));
            receiver.Status(out bool waiting);
            Assert.False(waiting);
            foreach (int yaw in new[] { 10, 20 })
            {
                using var timeout = new CancellationTokenSource(3000);
                do
                {
                    await sender.SendAsync(Packet(yaw, 15), receiver.Endpoint, timeout.Token);
                    await Task.Delay(10, timeout.Token);
                } while (receiver.Input.LatestAngles.Yaw != yaw);
                Assert.Contains("Yaw", receiver.Status(out bool live));
                Assert.True(live);
                await Task.Delay(230);
                receiver.Status(out live);
                Assert.False(live);
                Assert.Equal(0UL, receiver.Input.Read(Stopwatch.GetTimestamp(), 0));
            }
        }
        using var next = new OpenTrackReceiver(new(port));
    }
}
