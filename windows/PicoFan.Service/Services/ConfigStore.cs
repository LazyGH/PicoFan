using PicoFan.Core.Config;

namespace PicoFan.Service.Services;

public sealed class ConfigStore
{
    private readonly object _sync = new();
    private CoolingConfig _current;

    public ConfigStore(CoolingConfig initial)
    {
        _current = initial;
    }

    public CoolingConfig Current
    {
        get
        {
            lock (_sync)
            {
                return _current;
            }
        }
    }

    public ConfigValidationResult Apply(CoolingConfig candidate)
    {
        var validation = ConfigValidator.Validate(candidate);
        if (!validation.IsValid)
        {
            return validation;
        }

        lock (_sync)
        {
            _current = candidate;
        }

        return validation;
    }
}
