namespace PicoFan.Core.FanControl;

public static class DutyLimiter
{
    public static int Limit(int previousDuty, int targetDuty, TimeSpan elapsed, double maxStepPercentPerSecond)
    {
        previousDuty = Math.Clamp(previousDuty, 0, 100);
        targetDuty = Math.Clamp(targetDuty, 0, 100);

        if (maxStepPercentPerSecond <= 0 || elapsed <= TimeSpan.Zero)
        {
            return previousDuty;
        }

        var maxChange = Math.Max(1, (int)Math.Floor(elapsed.TotalSeconds * maxStepPercentPerSecond));
        var delta = targetDuty - previousDuty;
        if (Math.Abs(delta) <= maxChange)
        {
            return targetDuty;
        }

        return previousDuty + (Math.Sign(delta) * maxChange);
    }
}
