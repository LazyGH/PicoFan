using PicoFan.Core.FanControl;

namespace PicoFan.Tests.FanControl;

public sealed class FanControlTests
{
    private static readonly FanCurvePoint[] Curve = [new(35, 25), new(50, 40), new(70, 70), new(85, 100)];

    [Fact]
    public void CurveInterpolatesAtExactPoint()
    {
        Assert.Equal(40, FanCurveEvaluator.Evaluate(Curve, 50));
    }

    [Fact]
    public void CurveInterpolatesBetweenPoints()
    {
        Assert.Equal(55, FanCurveEvaluator.Evaluate(Curve, 60));
    }

    [Fact]
    public void CurveClampsOutsideRange()
    {
        Assert.Equal(25, FanCurveEvaluator.Evaluate(Curve, 10));
        Assert.Equal(100, FanCurveEvaluator.Evaluate(Curve, 100));
    }

    [Fact]
    public void MaxIgnoresMissingOptionalSource()
    {
        var expression = SourceExpressionParser.Parse("max(cpu, motherboard)");
        var result = expression.Evaluate(new TemperatureSnapshot(55, null, null, null, DateTimeOffset.Now));

        Assert.True(result.IsAvailable);
        Assert.Equal(55, result.ValueC);
    }

    [Fact]
    public void MaxFailsWhenAllSourcesMissing()
    {
        var expression = SourceExpressionParser.Parse("max(gpu, motherboard)");

        Assert.False(expression.Evaluate(new TemperatureSnapshot(null, null, null, null, DateTimeOffset.Now)).IsAvailable);
    }

    [Fact]
    public void RampLimiterLimitsUpAndDown()
    {
        Assert.Equal(55, DutyLimiter.Limit(50, 80, TimeSpan.FromSeconds(1), 5));
        Assert.Equal(75, DutyLimiter.Limit(80, 50, TimeSpan.FromSeconds(1), 5));
    }

    [Fact]
    public void HysteresisPreventsImmediateFlipFlop()
    {
        var controller = new HysteresisController();

        Assert.Equal(40, controller.Apply(50, 40, 2));
        Assert.Equal(40, controller.Apply(51, 45, 2));
        Assert.Equal(45, controller.Apply(53, 45, 2));
    }
}
