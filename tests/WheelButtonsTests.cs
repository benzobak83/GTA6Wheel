using Xunit;

namespace GTA6Wheel.Tests;

public class WheelButtonsTests
{
    [Fact]
    public void T300PcButtonsUseSdlPositions()
    {
        int[] bits = [9, 10, 3, 2, 1, 0, 4, 6, 16, 15, 7, 8, 5];
        for (int i = 0; i < bits.Length; i++)
        {
            bool[] keys = new bool[128];
            keys[i] = true;
            Assert.Equal(1u << bits[i], WheelButtons.Map(keys, -1));
        }
        Assert.Equal(0u, WheelButtons.Map([], 65535));
    }

    [Fact]
    public void HatSupportsDiagonalsAndCameraModifier()
    {
        uint[] directions = [1, 9, 8, 10, 2, 6, 4, 5];
        bool[] keys = new bool[13];
        keys[12] = true;
        for (int i = 0; i < 8; i++)
        {
            Assert.Equal(directions[i] << 11, WheelButtons.Map([], i * 4500));
            Assert.Equal(32u | (directions[i] << 17), WheelButtons.Map(keys, i * 4500));
        }
        Assert.Equal(1u << 11, WheelButtons.Map([], 35999));
    }
}
