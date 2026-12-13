using System.Globalization;

namespace GTA6Wheel.Tests;

internal sealed class UiCultureScope : IDisposable
{
    private readonly CultureInfo previous = CultureInfo.CurrentUICulture;

    public UiCultureScope(string name) =>
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);

    public void Dispose() => CultureInfo.CurrentUICulture = previous;
}
