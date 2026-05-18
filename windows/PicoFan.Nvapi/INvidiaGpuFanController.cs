namespace PicoFan.Nvapi;

public interface INvidiaGpuFanController
{
    Task<NvapiCapabilityResult> ProbeAsync(CancellationToken cancellationToken);
    Task<GpuFanState> GetStateAsync(CancellationToken cancellationToken);
    Task SetDutyAsync(int dutyPercent, CancellationToken cancellationToken);
    Task ReleaseAsync(CancellationToken cancellationToken);
}

public sealed record NvapiCapabilityResult(bool Available, string Status, string Message)
{
    public static NvapiCapabilityResult Supported(string message = "NVAPI cooler control is available.") => new(true, "Available", message);
    public static NvapiCapabilityResult Unsupported(string message) => new(false, "Unsupported", message);
    public static NvapiCapabilityResult Failed(string message) => new(false, "Failed", message);
}

public sealed record GpuFanState(int? DutyPercent, bool OverrideActive, string Message);
