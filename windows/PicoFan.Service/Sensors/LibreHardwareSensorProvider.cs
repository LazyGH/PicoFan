using System.Reflection;
using PicoFan.Core.Config;
using PicoFan.Core.FanControl;
using PicoFan.Core.Status;

namespace PicoFan.Service.Sensors;

public sealed class LibreHardwareSensorProvider : ISensorProvider
{
    private readonly CoolingConfig _config;
    private readonly object? _computer;
    private readonly Type? _computerType;
    private readonly List<SensorReading> _lastReadings = [];
    private readonly string? _initializationError;

    public LibreHardwareSensorProvider(CoolingConfig config)
    {
        _config = config;
        try
        {
            var assembly = Assembly.Load("LibreHardwareMonitorLib");
            _computerType = assembly.GetType("LibreHardwareMonitor.Hardware.Computer");
            if (_computerType is null)
            {
                return;
            }

            _computer = Activator.CreateInstance(_computerType);
            SetBool("IsCpuEnabled", true);
            SetBool("IsGpuEnabled", true);
            SetBool("IsMotherboardEnabled", true);
            SetBool("IsMemoryEnabled", true);
            _computerType.GetMethod("Open")?.Invoke(_computer, null);
        }
        catch
        {
            _initializationError = "LibreHardwareMonitorLib failed to initialize.";
            _computer = null;
        }
    }

    public Task<TemperatureSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_computer is null || _computerType is null)
        {
            _lastReadings.Clear();
            _lastReadings.Add(new SensorReading("cpu", null, true, false, _config.Sensors.Cpu.Bind, _initializationError ?? "LibreHardwareMonitor unavailable"));
            _lastReadings.Add(new SensorReading("gpu", null, true, false, _config.Sensors.Gpu.Bind, _initializationError ?? "LibreHardwareMonitor unavailable"));
            _lastReadings.Add(new SensorReading("motherboard", null, false, false, _config.Sensors.Motherboard.Bind, OptionalStatus(_config.Sensors.Motherboard, null)));
            _lastReadings.Add(new SensorReading("ram", null, false, false, _config.Sensors.Ram.Bind, OptionalStatus(_config.Sensors.Ram, null)));
            return Task.FromResult(new TemperatureSnapshot(null, null, null, null, DateTimeOffset.Now));
        }

        var readings = ReadTemperatureSensors().ToList();
        var cpu = SelectCpu(readings);
        var gpu = SelectGpu(readings);
        var motherboard = SelectOptional(readings, _config.Sensors.Motherboard.Bind, "motherboard");
        var ram = SelectOptional(readings, _config.Sensors.Ram.Bind, "ram");

        _lastReadings.Clear();
        _lastReadings.Add(new SensorReading("cpu", cpu, true, cpu.HasValue, _config.Sensors.Cpu.Bind, cpu.HasValue ? "available" : "missing"));
        _lastReadings.Add(new SensorReading("gpu", gpu, true, gpu.HasValue, _config.Sensors.Gpu.Bind, gpu.HasValue ? "available" : "missing"));
        _lastReadings.Add(new SensorReading("motherboard", motherboard, false, motherboard.HasValue, _config.Sensors.Motherboard.Bind, OptionalStatus(_config.Sensors.Motherboard, motherboard)));
        _lastReadings.Add(new SensorReading("ram", ram, false, ram.HasValue, _config.Sensors.Ram.Bind, OptionalStatus(_config.Sensors.Ram, ram)));

        return Task.FromResult(new TemperatureSnapshot(cpu, gpu, motherboard, ram, DateTimeOffset.Now));
    }

    public IReadOnlyList<SensorReading> Describe()
    {
        if (_lastReadings.Count > 0)
        {
            return _lastReadings;
        }

        return
        [
            new("cpu", null, true, false, _config.Sensors.Cpu.Bind, "not read yet"),
            new("gpu", null, true, false, _config.Sensors.Gpu.Bind, "not read yet"),
            new("motherboard", null, false, false, _config.Sensors.Motherboard.Bind, OptionalStatus(_config.Sensors.Motherboard, null)),
            new("ram", null, false, false, _config.Sensors.Ram.Bind, OptionalStatus(_config.Sensors.Ram, null))
        ];
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            _computerType?.GetMethod("Close")?.Invoke(_computer, null);
        }
        catch
        {
            // Diagnostics only; cooling loops must not depend on provider disposal.
        }

        return ValueTask.CompletedTask;
    }

    private void SetBool(string property, bool value)
    {
        _computerType?.GetProperty(property)?.SetValue(_computer, value);
    }

    private IEnumerable<(string Path, string Name, string Hardware, double Value)> ReadTemperatureSensors()
    {
        var hardware = _computerType?.GetProperty("Hardware")?.GetValue(_computer) as System.Collections.IEnumerable;
        if (hardware is null)
        {
            yield break;
        }

        foreach (var hw in hardware)
        {
            foreach (var sensor in WalkHardware(hw))
            {
                var typeText = sensor.GetType().GetProperty("SensorType")?.GetValue(sensor)?.ToString();
                if (!string.Equals(typeText, "Temperature", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var valueObj = sensor.GetType().GetProperty("Value")?.GetValue(sensor);
                if (valueObj is not float and not double)
                {
                    continue;
                }

                var value = Convert.ToDouble(valueObj);
                var name = sensor.GetType().GetProperty("Name")?.GetValue(sensor)?.ToString() ?? "";
                var identifier = sensor.GetType().GetProperty("Identifier")?.GetValue(sensor)?.ToString() ?? "";
                var hardwareName = hw.GetType().GetProperty("Name")?.GetValue(hw)?.ToString() ?? "";
                yield return (identifier, name, hardwareName, value);
            }
        }
    }

    private static IEnumerable<object> WalkHardware(object hardware)
    {
        hardware.GetType().GetMethod("Update")?.Invoke(hardware, null);
        var sensors = hardware.GetType().GetProperty("Sensors")?.GetValue(hardware) as System.Collections.IEnumerable;
        if (sensors is not null)
        {
            foreach (var sensor in sensors)
            {
                yield return sensor;
            }
        }

        var subHardware = hardware.GetType().GetProperty("SubHardware")?.GetValue(hardware) as System.Collections.IEnumerable;
        if (subHardware is not null)
        {
            foreach (var sub in subHardware)
            {
                foreach (var sensor in WalkHardware(sub))
                {
                    yield return sensor;
                }
            }
        }
    }

    private static double? SelectCpu(IEnumerable<(string Path, string Name, string Hardware, double Value)> sensors)
    {
        var all = sensors.ToList();
        return all.FirstOrDefault(s => Contains(s, "cpu") && Contains(s, "package")).ValueOrNull()
            ?? all.Where(s => Contains(s, "cpu") && Contains(s, "core")).Select(s => (double?)s.Value).Max();
    }

    private static double? SelectGpu(IEnumerable<(string Path, string Name, string Hardware, double Value)> sensors)
    {
        return sensors.FirstOrDefault(s => Contains(s, "gpu") && (Contains(s, "core") || Contains(s, "hot spot"))).ValueOrNull();
    }

    private static double? SelectOptional(IEnumerable<(string Path, string Name, string Hardware, double Value)> sensors, string bind, string role)
    {
        if (string.Equals(bind, "disabled", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!bind.StartsWith("auto:", StringComparison.OrdinalIgnoreCase))
        {
            return sensors.FirstOrDefault(s => string.Equals(s.Path, bind, StringComparison.OrdinalIgnoreCase)).ValueOrNull();
        }

        return sensors.FirstOrDefault(s => Contains(s, role)).ValueOrNull();
    }

    private static string OptionalStatus(SensorBindingConfig binding, double? value)
    {
        if (string.Equals(binding.Bind, "disabled", StringComparison.OrdinalIgnoreCase))
        {
            return "disabled";
        }

        return value.HasValue ? "available" : "missing_optional";
    }

    private static bool Contains((string Path, string Name, string Hardware, double Value) sensor, string value)
    {
        return sensor.Path.Contains(value, StringComparison.OrdinalIgnoreCase) ||
               sensor.Name.Contains(value, StringComparison.OrdinalIgnoreCase) ||
               sensor.Hardware.Contains(value, StringComparison.OrdinalIgnoreCase);
    }
}

internal static class SensorTupleExtensions
{
    public static double? ValueOrNull(this (string Path, string Name, string Hardware, double Value) sensor)
    {
        return string.IsNullOrEmpty(sensor.Path) && string.IsNullOrEmpty(sensor.Name) && string.IsNullOrEmpty(sensor.Hardware)
            ? null
            : sensor.Value;
    }
}
