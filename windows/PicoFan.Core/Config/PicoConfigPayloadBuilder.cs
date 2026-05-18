using System.Text;
using PicoFan.Core.FanControl;

namespace PicoFan.Core.Config;

public static class PicoConfigPayloadBuilder
{
    public static string BuildBase64Url(CoolingConfig config)
    {
        var text = string.Join('\n',
            $"id={config.ConfigId}",
            $"cpu.source={config.Fan.Cpu.Source}",
            $"cpu.curve={Curve(config.Fan.Cpu.Curve)}",
            $"cpu.hysteresis={config.Fan.Cpu.HysteresisC:0.###}",
            $"cpu.min={config.Fan.Cpu.MinDutyPercent}",
            $"cpu.max={config.Fan.Cpu.MaxDutyPercent}",
            $"case.source={config.Fan.Case.Source}",
            $"case.curve={Curve(config.Fan.Case.Curve)}",
            $"case.hysteresis={config.Fan.Case.HysteresisC:0.###}",
            $"case.min={config.Fan.Case.MinDutyPercent}",
            $"case.max={config.Fan.Case.MaxDutyPercent}",
            $"usb_timeout={config.PicoTiming.UsbTimeoutMs}",
            $"ramp={config.PicoTiming.MaxPwmStepPercentPerSecond}",
            $"boot={config.Safety.BootDutyPercent}",
            $"timeout={config.Safety.UsbTimeoutDutyPercent}",
            $"sensor_failure={config.Safety.SensorFailureDutyPercent}",
            $"overtemp={config.Safety.OvertempDutyPercent}");

        return Convert.ToBase64String(Encoding.UTF8.GetBytes(text))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static string Curve(IEnumerable<FanCurvePoint> points)
    {
        return string.Join(';', points.Select(p => $"{p.TempC:0.###},{p.DutyPercent}"));
    }
}
