using PicoFan.Core.FanControl;

namespace PicoFan.Core.Config;

public sealed class CoolingConfig
{
    public PathConfig Paths { get; set; } = new();
    public ServiceTimingConfig ServiceTiming { get; set; } = new();
    public PicoTimingConfig PicoTiming { get; set; } = new();
    public SensorConfig Sensors { get; set; } = new();
    public FanSectionConfig Fan { get; set; } = new();
    public SafetyConfig Safety { get; set; } = new();
    public GpuFanControlConfig GpuFanControl { get; set; } = new();
    public LoggingConfig Logging { get; set; } = new();
    public SerialConfig Serial { get; set; } = new();
    public NotificationConfig Notifications { get; set; } = new();

    public string ConfigId { get; set; } = "compiled-default";
}

public sealed class PathConfig
{
    public string? ConfigPath { get; set; }
    public string LogDir { get; set; } = @"C:\ProgramData\PicoFan\logs";
}

public sealed class ServiceTimingConfig
{
    public int SensorPollMs { get; set; } = 1000;
    public int TelemetrySendMs { get; set; } = 1000;
    public int SerialReconnectMs { get; set; } = 2000;
    public bool ConfigResendAfterConnect { get; set; } = true;
}

public sealed class PicoTimingConfig
{
    public int UsbTimeoutMs { get; set; } = 5000;
    public int HeartbeatExpectMs { get; set; } = 1000;
    public int StatusReportMs { get; set; } = 1000;
    public int ControlTickMs { get; set; } = 100;
    public int MaxPwmStepPercentPerSecond { get; set; } = 10;
}

public sealed class SensorConfig
{
    public SensorBindingConfig Cpu { get; set; } = new() { Required = true, Bind = "auto:cpu_package", Fallback = "max_cpu_core" };
    public SensorBindingConfig Gpu { get; set; } = new() { Required = true, Bind = "auto:nvidia_gpu_core" };
    public SensorBindingConfig Motherboard { get; set; } = new() { Required = false, Bind = "disabled" };
    public SensorBindingConfig Ram { get; set; } = new() { Required = false, Bind = "disabled" };
}

public sealed class SensorBindingConfig
{
    public bool Required { get; set; }
    public string Bind { get; set; } = "disabled";
    public string? Fallback { get; set; }
}

public sealed class FanSectionConfig
{
    public FanConfig Cpu { get; set; } = new()
    {
        Source = "max(cpu, motherboard)",
        Curve = [new(35, 25), new(50, 40), new(70, 70), new(85, 100)]
    };

    public FanConfig Case { get; set; } = new()
    {
        Source = "max(gpu, motherboard)",
        Curve = [new(35, 25), new(50, 45), new(70, 75), new(85, 100)]
    };
}

public sealed class FanConfig
{
    public string Source { get; set; } = "";
    public List<FanCurvePoint> Curve { get; set; } = [];
    public double HysteresisC { get; set; } = 2.0;
    public int MinDutyPercent { get; set; } = 25;
    public int MaxDutyPercent { get; set; } = 100;
}

public sealed class SafetyConfig
{
    public int BootDutyPercent { get; set; } = 70;
    public int UsbTimeoutDutyPercent { get; set; } = 80;
    public int SensorFailureDutyPercent { get; set; } = 85;
    public int OvertempDutyPercent { get; set; } = 100;
    public double CpuOvertempC { get; set; } = 90;
    public double GpuOvertempC { get; set; } = 85;
    public double MotherboardOvertempC { get; set; } = 75;
}

public sealed class GpuFanControlConfig
{
    public bool Enabled { get; set; } = true;
    public string Provider { get; set; } = "nvapi";
    public string Mode { get; set; } = "auto_curve";
    public bool RequireCapabilityProbe { get; set; } = true;
    public bool RestoreDefaultOnStop { get; set; } = true;
    public bool RestoreDefaultOnError { get; set; } = true;
    public int StartupDelaySeconds { get; set; } = 20;
    public int UpdateMs { get; set; } = 2000;
    public int MaxStepPercentPerUpdate { get; set; } = 5;
    public string Source { get; set; } = "gpu";
    public List<FanCurvePoint> Curve { get; set; } = [new(35, 25), new(55, 40), new(70, 65), new(82, 100)];
    public int MinDutyPercent { get; set; } = 25;
    public int MaxDutyPercent { get; set; } = 85;
}

public sealed class LoggingConfig
{
    public string Level { get; set; } = "Information";
    public int JsonlMaxFileMb { get; set; } = 20;
    public int JsonlRetainedFiles { get; set; } = 10;
    public int StatusSnapshotIntervalSec { get; set; } = 10;
}

public sealed class SerialConfig
{
    public string? PortName { get; set; }
    public int BaudRate { get; set; } = 115200;
}

public sealed class NotificationConfig
{
    public bool Enabled { get; set; } = true;
    public int PollMs { get; set; } = 5000;
    public int MinRepeatSeconds { get; set; } = 300;
    public int ServiceUnavailableConsecutivePolls { get; set; } = 3;
    public bool ServiceStopped { get; set; } = true;
    public bool ServiceRestartingRepeatedly { get; set; } = true;
    public bool PicoDisconnected { get; set; } = true;
    public bool PicoTimeout { get; set; } = true;
    public bool PicoSensorFailure { get; set; } = true;
    public bool PicoOvertemp { get; set; } = true;
    public bool SensorFailure { get; set; } = true;
    public bool GpuFailed { get; set; } = true;
}
