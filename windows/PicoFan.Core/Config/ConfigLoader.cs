using System.Globalization;
using PicoFan.Core.FanControl;

namespace PicoFan.Core.Config;

public static class ConfigLoader
{
    public static async Task<CoolingConfig> LoadFileAsync(string path, CancellationToken cancellationToken = default)
    {
        var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        var config = Load(text);
        config.Paths.ConfigPath ??= Path.GetFullPath(path);
        config.ConfigId = ComputeConfigId(text);
        return config;
    }

    public static CoolingConfig Load(string tomlText)
    {
        var config = ConfigDefaults.Create();
        string section = "";

        foreach (var rawLine in tomlText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = StripComment(rawLine).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim().ToLowerInvariant();
                continue;
            }

            var equals = line.IndexOf('=');
            if (equals <= 0)
            {
                continue;
            }

            var key = line[..equals].Trim().ToLowerInvariant();
            var value = line[(equals + 1)..].Trim();
            Apply(config, section, key, value);
        }

        return config;
    }

    private static void Apply(CoolingConfig config, string section, string key, string value)
    {
        switch (section)
        {
            case "paths":
                if (key == "config_path") config.Paths.ConfigPath = String(value);
                if (key == "log_dir") config.Paths.LogDir = String(value);
                break;
            case "serial":
                if (key == "port_name") config.Serial.PortName = NullableString(value);
                if (key == "baud_rate") config.Serial.BaudRate = Int(value);
                break;
            case "service_timing":
                if (key == "sensor_poll_ms") config.ServiceTiming.SensorPollMs = Int(value);
                if (key == "telemetry_send_ms") config.ServiceTiming.TelemetrySendMs = Int(value);
                if (key == "serial_reconnect_ms") config.ServiceTiming.SerialReconnectMs = Int(value);
                if (key == "config_resend_after_connect") config.ServiceTiming.ConfigResendAfterConnect = Bool(value);
                break;
            case "pico_timing":
                if (key == "usb_timeout_ms") config.PicoTiming.UsbTimeoutMs = Int(value);
                if (key == "heartbeat_expect_ms") config.PicoTiming.HeartbeatExpectMs = Int(value);
                if (key == "status_report_ms") config.PicoTiming.StatusReportMs = Int(value);
                if (key == "control_tick_ms") config.PicoTiming.ControlTickMs = Int(value);
                if (key == "max_pwm_step_percent_per_second") config.PicoTiming.MaxPwmStepPercentPerSecond = Int(value);
                break;
            case "sensors.cpu":
                ApplySensor(config.Sensors.Cpu, key, value);
                break;
            case "sensors.gpu":
                ApplySensor(config.Sensors.Gpu, key, value);
                break;
            case "sensors.motherboard":
                ApplySensor(config.Sensors.Motherboard, key, value);
                break;
            case "sensors.ram":
                ApplySensor(config.Sensors.Ram, key, value);
                break;
            case "fan.cpu":
                ApplyFan(config.Fan.Cpu, key, value);
                break;
            case "fan.case":
                ApplyFan(config.Fan.Case, key, value);
                break;
            case "safety":
                if (key == "boot_duty_percent") config.Safety.BootDutyPercent = Int(value);
                if (key == "usb_timeout_duty_percent") config.Safety.UsbTimeoutDutyPercent = Int(value);
                if (key == "sensor_failure_duty_percent") config.Safety.SensorFailureDutyPercent = Int(value);
                if (key == "overtemp_duty_percent") config.Safety.OvertempDutyPercent = Int(value);
                if (key == "cpu_overtemp_c") config.Safety.CpuOvertempC = Double(value);
                if (key == "gpu_overtemp_c") config.Safety.GpuOvertempC = Double(value);
                if (key == "motherboard_overtemp_c") config.Safety.MotherboardOvertempC = Double(value);
                break;
            case "gpu_fan_control":
                ApplyGpuFan(config.GpuFanControl, key, value);
                break;
            case "logging":
                if (key == "level") config.Logging.Level = String(value);
                if (key == "jsonl_max_file_mb") config.Logging.JsonlMaxFileMb = Int(value);
                if (key == "jsonl_retained_files") config.Logging.JsonlRetainedFiles = Int(value);
                if (key == "status_snapshot_interval_sec") config.Logging.StatusSnapshotIntervalSec = Int(value);
                break;
            case "notifications":
                ApplyNotifications(config.Notifications, key, value);
                break;
        }
    }

    private static void ApplySensor(SensorBindingConfig config, string key, string value)
    {
        if (key == "required") config.Required = Bool(value);
        if (key == "bind") config.Bind = String(value);
        if (key == "fallback") config.Fallback = NullableString(value);
    }

    private static void ApplyFan(FanConfig config, string key, string value)
    {
        if (key == "source") config.Source = String(value);
        if (key == "curve") config.Curve = Curve(value);
        if (key == "hysteresis_c") config.HysteresisC = Double(value);
        if (key == "min_duty_percent") config.MinDutyPercent = Int(value);
        if (key == "max_duty_percent") config.MaxDutyPercent = Int(value);
    }

    private static void ApplyGpuFan(GpuFanControlConfig config, string key, string value)
    {
        if (key == "enabled") config.Enabled = Bool(value);
        if (key == "provider") config.Provider = String(value);
        if (key == "mode") config.Mode = String(value);
        if (key == "require_capability_probe") config.RequireCapabilityProbe = Bool(value);
        if (key == "restore_default_on_stop") config.RestoreDefaultOnStop = Bool(value);
        if (key == "restore_default_on_error") config.RestoreDefaultOnError = Bool(value);
        if (key == "startup_delay_seconds") config.StartupDelaySeconds = Int(value);
        if (key == "update_ms") config.UpdateMs = Int(value);
        if (key == "max_step_percent_per_update") config.MaxStepPercentPerUpdate = Int(value);
        if (key == "source") config.Source = String(value);
        if (key == "curve") config.Curve = Curve(value);
        if (key == "min_duty_percent") config.MinDutyPercent = Int(value);
        if (key == "max_duty_percent") config.MaxDutyPercent = Int(value);
    }

    private static void ApplyNotifications(NotificationConfig config, string key, string value)
    {
        if (key == "enabled") config.Enabled = Bool(value);
        if (key == "poll_ms") config.PollMs = Int(value);
        if (key == "min_repeat_seconds") config.MinRepeatSeconds = Int(value);
        if (key == "service_unavailable_consecutive_polls") config.ServiceUnavailableConsecutivePolls = Int(value);
        if (key == "service_stopped") config.ServiceStopped = Bool(value);
        if (key == "service_restarting_repeatedly") config.ServiceRestartingRepeatedly = Bool(value);
        if (key == "pico_disconnected") config.PicoDisconnected = Bool(value);
        if (key == "pico_timeout") config.PicoTimeout = Bool(value);
        if (key == "pico_sensor_failure") config.PicoSensorFailure = Bool(value);
        if (key == "pico_overtemp") config.PicoOvertemp = Bool(value);
        if (key == "sensor_failure") config.SensorFailure = Bool(value);
        if (key == "gpu_failed") config.GpuFailed = Bool(value);
    }

    private static string StripComment(string line)
    {
        var inString = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"')
            {
                inString = !inString;
            }

            if (!inString && line[i] == '#')
            {
                return line[..i];
            }
        }

        return line;
    }

    private static string String(string value)
    {
        value = value.Trim();
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            return value[1..^1].Replace(@"\\", @"\", StringComparison.Ordinal).Replace(@"\""", @"""", StringComparison.Ordinal);
        }

        return value;
    }

    private static string? NullableString(string value)
    {
        var parsed = String(value);
        return string.Equals(parsed, "disabled", StringComparison.OrdinalIgnoreCase) || parsed.Length == 0 ? null : parsed;
    }

    private static int Int(string value) => int.Parse(value.Trim(), CultureInfo.InvariantCulture);
    private static double Double(string value) => double.Parse(value.Trim(), CultureInfo.InvariantCulture);
    private static bool Bool(string value) => bool.Parse(value.Trim());

    private static List<FanCurvePoint> Curve(string value)
    {
        var points = new List<FanCurvePoint>();
        var text = value.Trim();
        var index = 0;
        while (index < text.Length)
        {
            var open = text.IndexOf('[', index);
            if (open < 0)
            {
                break;
            }

            if (open + 1 < text.Length && text[open + 1] == '[')
            {
                open++;
            }

            var close = text.IndexOf(']', open + 1);
            if (close < 0)
            {
                break;
            }

            var parts = text[(open + 1)..close].Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length == 2 &&
                double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var temp) &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var duty))
            {
                points.Add(new FanCurvePoint(temp, duty));
            }

            index = close + 1;
        }

        return points;
    }

    private static string ComputeConfigId(string text)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
        var crc = Protocol.Crc32.Compute(bytes);
        return $"{DateTimeOffset.UtcNow:yyyyMMdd}-{crc:X8}";
    }
}
