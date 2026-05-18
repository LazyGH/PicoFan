namespace PicoFan.Core.FanControl;

public sealed record TemperatureSnapshot(
    double? Cpu,
    double? Gpu,
    double? Motherboard,
    double? Ram,
    DateTimeOffset Timestamp)
{
    public static TemperatureSnapshot Empty { get; } = new(null, null, null, null, DateTimeOffset.UnixEpoch);
}
