namespace GTA6Wheel;

// Bind logical actions to one-based DirectInput buttons. Zero means unbound.
// The low 15 bits are SDL_GamepadButton. The other bits drive axes.
internal static class WheelButtons
{
    internal const uint Magic = 0x31444150; // PAD1
    private static readonly (string English, string Russian)[] Actions = [
        ("Left paddle · LB", "Левый лепесток · LB"),
        ("Right paddle · RB", "Правый лепесток · RB"),
        ("Enter / exit vehicle · Y", "Сесть / выйти · Y"),
        ("X", "X"), ("B", "B"), ("A", "A"),
        ("View · Share", "Вид · Share"),
        ("Menu · Options", "Меню · Options"),
        ("Full throttle · RT", "Полный газ · RT"),
        ("Full brake · LT", "Полный тормоз · LT"),
        ("Left stick · L3", "Левый стик · L3"),
        ("Right stick · R3", "Правый стик · R3"),
        ("Look / recenter · PS", "Обзор / центр · PS"),
        ("Up", "Вверх"), ("Down", "Вниз"), ("Left", "Влево"), ("Right", "Вправо")
    ];
    internal static string ActionName(int index) => T(Actions[index].English, Actions[index].Russian);
    private static readonly int[] Standard = Defaults(true);
    internal static int[] Defaults(bool t300)
    {
        var mapping = new int[Actions.Length];
        if (t300) for (int i = 0; i < 13; i++) mapping[i] = i + 1;
        return mapping;
    }

    internal static bool Valid(int[]? map) => map != null && map.Length == Actions.Length &&
        map.All(n => n is >= 0 and <= 128) && map.Where(n => n != 0).Distinct().Count() == map.Count(n => n != 0);

    internal static uint Map(ReadOnlySpan<bool> down, int pov) => Map(down, pov, Standard);

    internal static uint Map(ReadOnlySpan<bool> down, int pov, ReadOnlySpan<int> mapping)
    {
        ReadOnlySpan<byte> positions = [9, 10, 3, 2, 1, 0, 4, 6, 16, 15, 7, 8, 5, 11, 12, 13, 14];
        uint result = 0;
        for (int i = 0; i < positions.Length; i++)
        {
            int index = mapping[i] - 1;
            if ((uint)index < down.Length && down[index]) result |= 1u << positions[i];
        }
        if ((result & (1u << 5)) != 0)
        {
            uint arrows = result & (15u << 11);
            result = (result & ~arrows) | (arrows << 6);
        }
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
