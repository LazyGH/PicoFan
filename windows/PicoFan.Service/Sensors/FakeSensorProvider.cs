using PicoFan.Core.FanControl;
using PicoFan.Core.Status;

namespace PicoFan.Service.Sensors;

public sealed class FakeSensorProvider : ISensorProvider
{
    public Task<TemperatureSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new TemperatureSnapshot(55.0, 60.0, 40.0, null, DateTimeOffset.Now));
    }

    public IReadOnlyList<SensorReading> Describe()
    {
        return
        [
            new("cpu", 55.0, true, true, "fake", "available"),
            new("gpu", 60.0, true, true, "fake", "available"),
            new("motherboard", 40.0, false, true, "fake", "available"),
            new("ram", null, false, false, "disabled", "disabled")
        ];
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
