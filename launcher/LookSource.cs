using static GTA6Wheel.UiLanguage;
using System.IO.MemoryMappedFiles;

namespace GTA6Wheel.Launcher;

internal interface ILookSource : IDisposable
{
    LookInput Input { get; }
    string Poll();
}

internal sealed class OpenTrack(OpenTrackSettings settings) : ILookSource
{
    private readonly OpenTrackReceiver receiver = new(settings);
    public LookInput Input => receiver.Input;
    public string Poll()
    {
        string signal = receiver.Status(out bool live);
        return live ? signal + Environment.NewLine + LookStatus.PluginStatus() : signal;
    }
    public void Dispose() => receiver.Dispose();
}

internal static class LookStatus
{
    private static string WaitingForTelemetry => Localize("Ожидаю данные от игры. Зайдите в одиночный сюжет.");

    internal static string PluginStatus()
    {
        const int poseOffset = 128;
        const int poseStatusOffset = poseOffset + sizeof(uint);
        try
        {
            using var map = MemoryMappedFile.OpenExisting(DriveTelemetry.Name, MemoryMappedFileRights.Read);
            using var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            if (view.Capacity < DriveTelemetry.Size) return WaitingForTelemetry;
            ulong sequence = view.ReadUInt64(0);
            if (sequence == 0 || (sequence & 1) != 0) return WaitingForTelemetry;

            Thread.MemoryBarrier();
            uint protocol = view.ReadUInt32(8);
            uint version = view.ReadUInt32(12);
            uint pose = view.Capacity >= poseStatusOffset + sizeof(int) ? view.ReadUInt32(poseOffset) : 0;
            int poseStatus = pose == LookInput.Magic ? view.ReadInt32(poseStatusOffset) : 0;
            Thread.MemoryBarrier();
            if (sequence != view.ReadUInt64(0) || protocol != DriveTelemetry.Protocol || version != 1)
                return WaitingForTelemetry;
            if (pose != LookInput.Magic)
                return Localize("В игре старый плагин. Установите GTA6Wheel.asi из сборки Head Look.");
            return poseStatus switch
            {
                1 => Localize("Обзор по положению головы активен"),
                -1 => Localize("Игра не приняла угол камеры. Проверьте vise.log."),
                _ => Localize("Обзор включается за рулём в активном окне игры.")
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Localize("Ожидаю подключения плагина Vodka.");
        }
    }
}
