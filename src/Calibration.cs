using static GTA6Wheel.UiLanguage;
using System.Text.Json.Serialization;

namespace GTA6Wheel;

internal sealed record Axis(string Name, [property: JsonRequired] int ObjectId,
    [property: JsonRequired] int Minimum, [property: JsonRequired] int Maximum, bool UsbPedal = false)
{
    public double Span => (double)Maximum - Minimum;
}

internal sealed record Configuration(Guid InstanceId, Guid ProductId, Axis[] Axes,
    Guid? PedalInstanceId = null, Guid? PedalProductId = null);

// Keep the five original samples so the same validation runs on every restart.
internal sealed record Profile(int Version, Configuration Device, int Degrees,
    int[] Neutral, int[] Left, int[] Right, int[] Gas, int[] Brake)
{
    public const int CurrentVersion = 1;
}

internal readonly record struct Reading(double Steering, double Gas, double Brake);

internal sealed class Calibration
{
    private readonly int steering, gas, brake;
    public Profile Profile { get; }

    public static bool ValidAngle(int degrees) => degrees is >= 40 and <= 2160;

    public Calibration(Profile profile, Configuration current)
    {
        Profile = profile;
        if (profile.Version != Profile.CurrentVersion)
            throw new InvalidDataException(Localize("Версия профиля не поддерживается."));
        if (current.InstanceId == Guid.Empty || current.ProductId == Guid.Empty ||
            profile.Device?.InstanceId != current.InstanceId || profile.Device.ProductId != current.ProductId)
            throw new InvalidDataException(Localize("Профиль относится к другой базе."));
        var axes = current.Axes;
        if (profile.Device.PedalInstanceId != current.PedalInstanceId ||
            profile.Device.PedalProductId != current.PedalProductId)
            throw new InvalidDataException(Localize("Профиль относится к другому комплекту педалей. Проверьте подключение USB-педалей."));
        if (axes.Length == 0 || axes.Any(a => a.Span <= 0 || string.IsNullOrWhiteSpace(a.Name)) ||
            axes.DistinctBy(a => (a.UsbPedal, a.Name)).Count() != axes.Length ||
            axes.DistinctBy(a => (a.UsbPedal, a.ObjectId)).Count() != axes.Length ||
            profile.Device.Axes is null || !axes.SequenceEqual(profile.Device.Axes))
            throw new InvalidDataException(Localize("Схема или диапазоны осей изменились либо недоступны."));
        if (!ValidAngle(profile.Degrees))
            throw new InvalidDataException(Localize("Угол поворота должен быть от 40 до 2160°."));

        CheckSample(profile.Neutral);
        steering = MovedAxis(profile.Left, Localize("левый упор"));
        if (MovedAxis(profile.Right, Localize("правый упор")) != steering ||
            Math.Sign((double)profile.Left[steering] - profile.Neutral[steering]) ==
            Math.Sign((double)profile.Right[steering] - profile.Neutral[steering]))
            throw new InvalidDataException(Localize("Неверный центр руля. Упоры должны лежать по разные стороны центра на одной оси."));

        gas = MovedAxis(profile.Gas, Localize("газ"));
        brake = MovedAxis(profile.Brake, Localize("тормоз"));
        if (gas == brake || steering == gas || steering == brake)
            throw new InvalidDataException(Localize("Общая ось. Для руля, газа и тормоза нужны три независимые оси."));
        if (axes[steering].UsbPedal || axes[gas].UsbPedal != current.PedalInstanceId.HasValue ||
            axes[brake].UsbPedal != current.PedalInstanceId.HasValue)
            throw new InvalidDataException(Localize("Проверьте замеры руля и USB-педалей. Использованы оси другого устройства."));
        if (Map(profile.Gas).Brake > 0 || Map(profile.Brake).Gas > 0)
            throw new InvalidDataException(Localize("При нажатии одной педали меняется показание второй. Проверьте раздельный режим педалей."));

        int MovedAxis(int[] sample, string step)
        {
            CheckSample(sample);
            int moved = -1;
            for (int i = 0; i < axes.Length; i++)
            {
                // Allow small changes in the other controls only during identification.
                double travel = Math.Abs((double)sample[i] - profile.Neutral[i]) / axes[i].Span;
                if (travel <= 0.02) continue;
                if (moved >= 0)
                    throw new InvalidDataException(LocalizeFormat($"Замер «{step}» отклонён. Изменились несколько осей."));
                moved = i;
            }
            if (moved < 0 || Math.Abs((double)sample[moved] - profile.Neutral[moved]) < 0.10 * axes[moved].Span)
                throw new InvalidDataException(LocalizeFormat($"Замер «{step}» отклонён. Недостаточный ход относительно нейтрали."));
            return moved;
        }
    }

    private void CheckSample(int[] sample)
    {
        var axes = Profile.Device.Axes;
        if (sample is null || sample.Length != axes.Length)
            throw new InvalidDataException(Localize("Нет полного набора показаний осей."));
        for (int i = 0; i < axes.Length; i++)
            if (sample[i] < axes[i].Minimum || sample[i] > axes[i].Maximum)
                throw new InvalidDataException(LocalizeFormat($"Значение оси {axes[i].Name} вне диапазона."));
    }

    public Reading Map(int[] sample)
    {
        CheckSample(sample);
        double Fraction(int axis, int[] end)
        {
            double neutral = Profile.Neutral[axis];
            if (sample[axis] == neutral) return 0;
            return Math.Clamp((sample[axis] - neutral) / (end[axis] - neutral), 0, 1);
        }

        return new Reading(Fraction(steering, Profile.Right) - Fraction(steering, Profile.Left),
            Fraction(gas, Profile.Gas), Fraction(brake, Profile.Brake));
    }
}
