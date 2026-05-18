using PicoFan.Core.FanControl;

namespace PicoFan.Core.Status;

public enum ServiceHealth
{
    Starting,
    Running,
    Warning,
    Failed,
    Stopped
}

public enum SerialConnectionState
{
    NotConfigured,
    Disconnected,
    Connecting,
    Connected,
    Faulted
}

public enum GpuFanModuleState
{
    Disabled,
    Pending,
    Available,
    Unsupported,
    Failed,
    Released
}

public enum FanRpmStatus
{
    UnknownNotConnected,
    Unsupported,
    PresentValid,
    PresentInvalid
}

public sealed record SensorReading(string Role, double? TemperatureC, bool Required, bool Available, string Binding, string Status);

public sealed record FanRuntimeStatus(string Name, string Source, int DutyPercent, FanRpmStatus RpmStatus, int? Rpm);

public sealed record PicoRuntimeStatus(
    SerialConnectionState ConnectionState,
    string? PortName,
    string FirmwareState,
    int CpuDutyPercent,
    int CaseDutyPercent,
    string ConfigId,
    string LastError,
    DateTimeOffset? LastPacketAt);

public sealed record GpuFanRuntimeStatus(
    GpuFanModuleState State,
    int? DutyPercent,
    string Provider,
    string Message,
    DateTimeOffset? LastUpdatedAt);

public sealed record ServiceStatusSnapshot(
    ServiceHealth Health,
    string Version,
    DateTimeOffset StartedAt,
    DateTimeOffset UpdatedAt,
    string ActiveConfigId,
    TemperatureSnapshot Temperatures,
    IReadOnlyList<SensorReading> Sensors,
    IReadOnlyList<FanRuntimeStatus> Fans,
    PicoRuntimeStatus Pico,
    GpuFanRuntimeStatus Gpu,
    IReadOnlyList<string> Warnings);

public static class StatusDefaults
{
    public static ServiceStatusSnapshot CreateStarting()
    {
        var now = DateTimeOffset.Now;
        return new ServiceStatusSnapshot(
            ServiceHealth.Starting,
            typeof(StatusDefaults).Assembly.GetName().Version?.ToString() ?? "0.0.0",
            now,
            now,
            "none",
            TemperatureSnapshot.Empty,
            [],
            [],
            new PicoRuntimeStatus(SerialConnectionState.NotConfigured, null, "boot", 70, 70, "none", "", null),
            new GpuFanRuntimeStatus(GpuFanModuleState.Pending, null, "nvapi", "not probed", null),
            []);
    }
}
