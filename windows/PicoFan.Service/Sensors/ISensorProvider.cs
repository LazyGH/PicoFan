using PicoFan.Core.FanControl;
using PicoFan.Core.Status;

namespace PicoFan.Service.Sensors;

public interface ISensorProvider : IAsyncDisposable
{
    Task<TemperatureSnapshot> ReadAsync(CancellationToken cancellationToken);
    IReadOnlyList<SensorReading> Describe();
}
