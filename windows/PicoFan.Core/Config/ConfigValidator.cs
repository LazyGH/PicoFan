using PicoFan.Core.FanControl;

namespace PicoFan.Core.Config;

public static class ConfigValidator
{
    public static ConfigValidationResult Validate(CoolingConfig config)
    {
        var result = new ConfigValidationResult();

        if (!string.IsNullOrWhiteSpace(config.Paths.LogDir) && !Path.IsPathFullyQualified(config.Paths.LogDir))
        {
            result.AddError("paths.log_dir must be an absolute path.");
        }

        Range(result, "service_timing.sensor_poll_ms", config.ServiceTiming.SensorPollMs, 250, 10000);
        Range(result, "service_timing.telemetry_send_ms", config.ServiceTiming.TelemetrySendMs, 250, 10000);
        Range(result, "service_timing.serial_reconnect_ms", config.ServiceTiming.SerialReconnectMs, 500, 30000);
        Range(result, "pico_timing.control_tick_ms", config.PicoTiming.ControlTickMs, 20, 1000);

        if (config.PicoTiming.UsbTimeoutMs <= config.ServiceTiming.TelemetrySendMs * 2)
        {
            result.AddError("pico_timing.usb_timeout_ms must be greater than service_timing.telemetry_send_ms * 2.");
        }

        ValidateSensor(result, "sensors.cpu", config.Sensors.Cpu);
        ValidateSensor(result, "sensors.gpu", config.Sensors.Gpu);
        ValidateSensor(result, "sensors.motherboard", config.Sensors.Motherboard);
        ValidateSensor(result, "sensors.ram", config.Sensors.Ram);

        ValidateFan(result, "fan.cpu", config.Fan.Cpu, requireHundred: true);
        ValidateFan(result, "fan.case", config.Fan.Case, requireHundred: true);

        Range(result, "safety.boot_duty_percent", config.Safety.BootDutyPercent, 40, 100);
        Range(result, "safety.usb_timeout_duty_percent", config.Safety.UsbTimeoutDutyPercent, 50, 100);
        Range(result, "safety.sensor_failure_duty_percent", config.Safety.SensorFailureDutyPercent, 50, 100);
        if (config.Safety.OvertempDutyPercent != 100)
        {
            result.AddError("safety.overtemp_duty_percent must be 100.");
        }

        DoubleRange(result, "safety.cpu_overtemp_c", config.Safety.CpuOvertempC, 70, 110);
        DoubleRange(result, "safety.gpu_overtemp_c", config.Safety.GpuOvertempC, 70, 100);

        if (!string.Equals(config.GpuFanControl.Provider, "nvapi", StringComparison.OrdinalIgnoreCase))
        {
            result.AddError("gpu_fan_control.provider must be nvapi in MVP.");
        }

        if (!string.Equals(config.GpuFanControl.Mode, "auto_curve", StringComparison.OrdinalIgnoreCase))
        {
            result.AddError("gpu_fan_control.mode must be auto_curve in MVP.");
        }

        ValidateCurve(result, "gpu_fan_control.curve", config.GpuFanControl.Curve, requireHundred: false);
        ValidateSource(result, "gpu_fan_control.source", config.GpuFanControl.Source);
        ValidateDutyBounds(result, "gpu_fan_control", config.GpuFanControl.MinDutyPercent, config.GpuFanControl.MaxDutyPercent);

        if (config.Logging.JsonlMaxFileMb < 1)
        {
            result.AddError("logging.jsonl_max_file_mb must be at least 1.");
        }

        if (config.Logging.JsonlRetainedFiles < 1)
        {
            result.AddError("logging.jsonl_retained_files must be at least 1.");
        }

        Range(result, "notifications.poll_ms", config.Notifications.PollMs, 1000, 60000);
        Range(result, "notifications.min_repeat_seconds", config.Notifications.MinRepeatSeconds, 10, 86400);
        Range(result, "notifications.service_unavailable_consecutive_polls", config.Notifications.ServiceUnavailableConsecutivePolls, 1, 60);

        return result;
    }

    private static void ValidateSensor(ConfigValidationResult result, string name, SensorBindingConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.Bind))
        {
            result.AddError($"{name}.bind is required.");
        }
    }

    private static void ValidateFan(ConfigValidationResult result, string name, FanConfig config, bool requireHundred)
    {
        ValidateSource(result, $"{name}.source", config.Source);
        ValidateCurve(result, $"{name}.curve", config.Curve, requireHundred);
        ValidateDutyBounds(result, name, config.MinDutyPercent, config.MaxDutyPercent);
        if (config.HysteresisC < 0 || config.HysteresisC > 20)
        {
            result.AddError($"{name}.hysteresis_c must be between 0 and 20.");
        }
    }

    private static void ValidateSource(ConfigValidationResult result, string name, string source)
    {
        if (!SourceExpressionParser.TryParse(source, out _, out var error))
        {
            result.AddError($"{name}: {error}");
        }
    }

    private static void ValidateCurve(ConfigValidationResult result, string name, IReadOnlyList<FanCurvePoint> curve, bool requireHundred)
    {
        if (curve.Count < 2)
        {
            result.AddError($"{name} must contain at least two points.");
            return;
        }

        var previousTemp = double.NegativeInfinity;
        for (var i = 0; i < curve.Count; i++)
        {
            var point = curve[i];
            if (point.TempC <= previousTemp)
            {
                result.AddError($"{name} temperature values must be strictly increasing.");
            }

            DoubleRange(result, $"{name}[{i}].temp", point.TempC, -20, 120);
            Range(result, $"{name}[{i}].duty", point.DutyPercent, 0, 100);
            previousTemp = point.TempC;
        }

        if (requireHundred && curve[^1].DutyPercent != 100)
        {
            result.AddWarning($"{name} should normally end at 100% duty.");
        }
    }

    private static void ValidateDutyBounds(ConfigValidationResult result, string name, int min, int max)
    {
        Range(result, $"{name}.min_duty_percent", min, 0, 100);
        Range(result, $"{name}.max_duty_percent", max, 0, 100);
        if (min > max)
        {
            result.AddError($"{name}.min_duty_percent must be <= max_duty_percent.");
        }
    }

    private static void Range(ConfigValidationResult result, string name, int value, int min, int max)
    {
        if (value < min || value > max)
        {
            result.AddError($"{name} must be between {min} and {max}.");
        }
    }

    private static void DoubleRange(ConfigValidationResult result, string name, double value, double min, double max)
    {
        if (value < min || value > max)
        {
            result.AddError($"{name} must be between {min} and {max}.");
        }
    }
}
