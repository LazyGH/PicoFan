namespace PicoFan.Core.FanControl;

public readonly record struct FanCurvePoint(double TempC, int DutyPercent);
