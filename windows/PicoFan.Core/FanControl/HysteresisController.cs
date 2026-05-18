namespace PicoFan.Core.FanControl;

public sealed class HysteresisController
{
    private double? _lastAcceptedTempC;
    private int? _lastDuty;

    public int Apply(double currentTempC, int proposedDuty, double hysteresisC)
    {
        if (_lastAcceptedTempC.HasValue &&
            _lastDuty.HasValue &&
            Math.Abs(currentTempC - _lastAcceptedTempC.Value) < Math.Max(0, hysteresisC) &&
            proposedDuty != _lastDuty.Value)
        {
            return _lastDuty.Value;
        }

        _lastAcceptedTempC = currentTempC;
        _lastDuty = proposedDuty;
        return proposedDuty;
    }
}
