namespace PicoFan.Nvml;

public interface INvidiaGpuFanController
{
    Task<NvmlCapabilityResult> ProbeAsync(CancellationToken cancellationToken);
    Task<GpuFanState> GetStateAsync(CancellationToken cancellationToken);
    Task SetDutyAsync(int dutyPercent, CancellationToken cancellationToken);
    Task ReleaseAsync(CancellationToken cancellationToken);
}

public sealed record NvmlCapabilityResult(bool Available, string Status, string Message)
{
    public static NvmlCapabilityResult Supported(string message = "NVML fan control is available.") => new(true, "Available", message);
    public static NvmlCapabilityResult Unsupported(string message) => new(false, "Unsupported", message);
    public static NvmlCapabilityResult Failed(string message) => new(false, "Failed", message);
}

public sealed record GpuFanState(int? DutyPercent, bool OverrideActive, string Message);
