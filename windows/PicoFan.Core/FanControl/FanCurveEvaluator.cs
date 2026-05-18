namespace PicoFan.Core.FanControl;

public static class FanCurveEvaluator
{
    public static int Evaluate(IReadOnlyList<FanCurvePoint> points, double tempC)
    {
        if (points.Count == 0)
        {
            throw new ArgumentException("Fan curve must contain at least one point.", nameof(points));
        }

        if (tempC <= points[0].TempC)
        {
            return ClampDuty(points[0].DutyPercent);
        }

        for (var i = 1; i < points.Count; i++)
        {
            var lower = points[i - 1];
            var upper = points[i];
            if (tempC <= upper.TempC)
            {
                var span = upper.TempC - lower.TempC;
                var ratio = span <= 0 ? 0 : (tempC - lower.TempC) / span;
                var duty = lower.DutyPercent + ((upper.DutyPercent - lower.DutyPercent) * ratio);
                return ClampDuty((int)Math.Round(duty, MidpointRounding.AwayFromZero));
            }
        }

        return ClampDuty(points[^1].DutyPercent);
    }

    private static int ClampDuty(int duty) => Math.Clamp(duty, 0, 100);
}
