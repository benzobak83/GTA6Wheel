namespace GTA6Wheel;

// Standard T300RS PC numbering (1-based) to SDL3 gamepad positions.
// The low 15 bits are SDL_GamepadButton. The other bits drive axes.
internal static class WheelButtons
{
    internal const uint Magic = 0x31444150; // PAD1
    internal static uint Map(ReadOnlySpan<bool> down, int pov)
    {
        // LB RB Y X B A Share Menu RT LT LS RS Guide
        // The ASI consumes bit 4 as Share -> F7 and masks it out of SDL View.
        ReadOnlySpan<byte> positions = [9, 10, 3, 2, 1, 0, 4, 6, 16, 15, 7, 8, 5];
        uint result = 0;
        for (int i = 0; i < Math.Min(positions.Length, down.Length); i++)
            if (down[i]) result |= 1u << positions[i];
        if (pov is >= 0 and < 36000)
        {
            // POV is in hundredths of a degree. The plugin swaps D-pad and camera for the driver.
            ReadOnlySpan<byte> directions = [1, 9, 8, 10, 2, 6, 4, 5]; // U D L R
            int sector = ((pov + 2250) / 4500) % 8;
            result |= (uint)directions[sector] << ((result & (1u << 5)) == 0 ? 11 : 17);
        }
        return result;
    }
}
