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
            throw new InvalidDataException(T("The profile version is unsupported.", "Версия профиля не поддерживается."));
        if (current.InstanceId == Guid.Empty || current.ProductId == Guid.Empty ||
            profile.Device?.InstanceId != current.InstanceId || profile.Device.ProductId != current.ProductId)
            throw new InvalidDataException(T("The profile belongs to a different wheelbase.", "Профиль относится к другой базе."));
        var axes = current.Axes;
        if (profile.Device.PedalInstanceId != current.PedalInstanceId ||
            profile.Device.PedalProductId != current.PedalProductId)
            throw new InvalidDataException(T("The profile belongs to a different pedal set. Check the USB pedal connection.", "Профиль относится к другому комплекту педалей. Проверьте подключение USB-педалей."));
        if (axes.Length == 0 || axes.Any(a => a.Span <= 0 || string.IsNullOrWhiteSpace(a.Name)) ||
            axes.DistinctBy(a => (a.UsbPedal, a.Name)).Count() != axes.Length ||
            axes.DistinctBy(a => (a.UsbPedal, a.ObjectId)).Count() != axes.Length ||
            profile.Device.Axes is null || !axes.SequenceEqual(profile.Device.Axes))
            throw new InvalidDataException(T("The axis layout or ranges changed or are unavailable.", "Схема или диапазоны осей изменились либо недоступны."));
        if (!ValidAngle(profile.Degrees))
            throw new InvalidDataException(T("The rotation range must be between 40 and 2160°.", "Угол поворота должен быть от 40 до 2160°."));

        CheckSample(profile.Neutral);
        steering = MovedAxis(profile.Left, T("left stop", "левый упор"));
        if (MovedAxis(profile.Right, T("right stop", "правый упор")) != steering ||
            Math.Sign((double)profile.Left[steering] - profile.Neutral[steering]) ==
            Math.Sign((double)profile.Right[steering] - profile.Neutral[steering]))
            throw new InvalidDataException(T("Invalid wheel center. The stops must be on opposite sides of center on the same axis.", "Неверный центр руля. Упоры должны лежать по разные стороны центра на одной оси."));

        gas = MovedAxis(profile.Gas, T("throttle", "газ"));
        brake = MovedAxis(profile.Brake, T("brake", "тормоз"));
        if (gas == brake || steering == gas || steering == brake)
            throw new InvalidDataException(T("Shared axis detected. Steering, throttle, and brake need three independent axes.", "Общая ось. Для руля, газа и тормоза нужны три независимые оси."));
        if (axes[steering].UsbPedal || axes[gas].UsbPedal != current.PedalInstanceId.HasValue ||
            axes[brake].UsbPedal != current.PedalInstanceId.HasValue)
            throw new InvalidDataException(T("Check the wheel and USB pedal measurements. Axes from another device were used.", "Проверьте замеры руля и USB-педалей. Использованы оси другого устройства."));
        if (Map(profile.Gas).Brake > 0 || Map(profile.Brake).Gas > 0)
            throw new InvalidDataException(T("Pressing one pedal changes the other pedal's reading. Check that the pedals use separate axes.", "При нажатии одной педали меняется показание второй. Проверьте раздельный режим педалей."));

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
                    throw new InvalidDataException((IsRussian ? $"Замер «{step}» отклонён. Изменились несколько осей." : $"Sample for {step} rejected. Multiple axes moved."));
                moved = i;
            }
            if (moved < 0 || Math.Abs((double)sample[moved] - profile.Neutral[moved]) < 0.10 * axes[moved].Span)
                throw new InvalidDataException((IsRussian ? $"Замер «{step}» отклонён. Недостаточный ход относительно нейтрали." : $"Sample for {step} rejected. There was too little movement from neutral."));
            return moved;
        }
    }

    private void CheckSample(int[] sample)
    {
        var axes = Profile.Device.Axes;
        if (sample is null || sample.Length != axes.Length)
            throw new InvalidDataException(T("The axis readings are incomplete.", "Нет полного набора показаний осей."));
        for (int i = 0; i < axes.Length; i++)
            if (sample[i] < axes[i].Minimum || sample[i] > axes[i].Maximum)
                throw new InvalidDataException((IsRussian ? $"Значение оси {axes[i].Name} вне диапазона." : $"Axis {axes[i].Name} is out of range."));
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
