using PicoFan.Core.Config;
using PicoFan.Core.FanControl;

namespace PicoFan.Tests.Config;

public sealed class ConfigValidatorTests
{
    [Fact]
    public void RejectsDescendingFanCurve()
    {
        var config = ConfigDefaults.Create();
        config.Fan.Cpu.Curve = [new FanCurvePoint(50, 40), new FanCurvePoint(40, 70)];

        Assert.Contains(ConfigValidator.Validate(config).Errors, e => e.Contains("strictly increasing"));
    }

    [Fact]
    public void RejectsDutyOver100()
    {
        var config = ConfigDefaults.Create();
        config.Fan.Case.Curve = [new FanCurvePoint(35, 25), new FanCurvePoint(85, 101)];

        Assert.Contains(ConfigValidator.Validate(config).Errors, e => e.Contains("duty"));
    }

    [Fact]
    public void RejectsUnsupportedSourceExpression()
    {
        var config = ConfigDefaults.Create();
        config.Fan.Cpu.Source = "avg(cpu,gpu)";

        Assert.Contains(ConfigValidator.Validate(config).Errors, e => e.Contains("unsupported source expression"));
    }

    [Fact]
    public void AcceptsDisabledOptionalSensors()
    {
        var config = ConfigDefaults.Create();
        config.Sensors.Motherboard.Bind = "disabled";
        config.Sensors.Ram.Bind = "disabled";

        Assert.True(ConfigValidator.Validate(config).IsValid);
    }

    [Fact]
    public void RejectsTooShortUsbTimeout()
    {
        var config = ConfigDefaults.Create();
        config.ServiceTiming.TelemetrySendMs = 1000;
        config.PicoTiming.UsbTimeoutMs = 2000;

        Assert.Contains(ConfigValidator.Validate(config).Errors, e => e.Contains("usb_timeout_ms"));
    }

    [Fact]
    public void WarnsWhenCpuCurveDoesNotReach100()
    {
        var config = ConfigDefaults.Create();
        config.Fan.Cpu.Curve = [new FanCurvePoint(35, 25), new FanCurvePoint(85, 90)];

        Assert.Contains(ConfigValidator.Validate(config).Warnings, w => w.Contains("100%"));
    }
}
