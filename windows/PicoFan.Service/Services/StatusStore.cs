using PicoFan.Core.FanControl;
using PicoFan.Core.Status;

namespace PicoFan.Service.Services;

public sealed class StatusStore
{
    private readonly object _sync = new();
    private ServiceStatusSnapshot _snapshot = StatusDefaults.CreateStarting();

    public ServiceStatusSnapshot Current
    {
        get
        {
            lock (_sync)
            {
                return _snapshot;
            }
        }
    }

    public void Update(Func<ServiceStatusSnapshot, ServiceStatusSnapshot> update)
    {
        lock (_sync)
        {
            _snapshot = update(_snapshot) with { UpdatedAt = DateTimeOffset.Now };
        }
    }

    public void SetTemperatures(TemperatureSnapshot snapshot)
    {
        Update(s => s with { Temperatures = snapshot });
    }
}
