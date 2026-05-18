using PicoFan.Nvml.Native;

namespace PicoFan.Nvml;

public sealed class NvmlGpuFanController : INvidiaGpuFanController, IDisposable
{
    private readonly object _sync = new();
    private NvmlNative? _client;
    private IntPtr _device;
    private uint _fanCount;
    private uint? _minFanSpeedPercent;
    private uint? _maxFanSpeedPercent;
    private string _driverVersion = "unknown";
    private string _gpuName = "NVIDIA GPU";
    private bool _overrideActive;
    private int? _lastDuty;
    private bool _disposed;

    public Task<NvmlCapabilityResult> ProbeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return Task.FromResult(NvmlCapabilityResult.Unsupported("NVML is only available on Windows."));
        }

        lock (_sync)
        {
            ThrowIfDisposed();

            if (_client is not null && _device != IntPtr.Zero)
            {
                return Task.FromResult(NvmlCapabilityResult.Supported($"{_gpuName}: NVML fan control already probed. driver={_driverVersion}, fans={_fanCount}."));
            }

            if (!NvmlNative.TryCreate(out var client, out var message) || client is null)
            {
                return Task.FromResult(NvmlCapabilityResult.Unsupported(message));
            }

            try
            {
                if (!client.HasFanSetters)
                {
                    client.Dispose();
                    return Task.FromResult(NvmlCapabilityResult.Unsupported("NVML loaded, but nvmlDeviceSetFanSpeed_v2 or nvmlDeviceSetDefaultFanSpeed_v2 is not exported by this driver."));
                }

                _driverVersion = client.GetDriverVersion();
                var deviceCount = client.GetDeviceCount();
                if (deviceCount == 0)
                {
                    client.Dispose();
                    return Task.FromResult(NvmlCapabilityResult.Unsupported("No NVIDIA GPU was enumerated by NVML."));
                }

                var rejectedDevices = new List<string>();
                for (uint index = 0; index < deviceCount; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!client.TryGetDeviceHandle(index, out var device, out var handleError))
                    {
                        rejectedDevices.Add($"index {index}: handle unavailable ({handleError})");
                        continue;
                    }

                    var name = client.GetDeviceName(device);
                    if (!client.TryGetNumFans(device, out var fanCount, out var fanError))
                    {
                        rejectedDevices.Add($"{name}: fan count unavailable ({fanError})");
                        continue;
                    }

                    if (fanCount == 0)
                    {
                        rejectedDevices.Add($"{name}: NVML reports zero fans");
                        continue;
                    }

                    _client = client;
                    _device = device;
                    _gpuName = name;
                    _fanCount = fanCount;

                    if (client.TryGetMinMaxFanSpeed(device, out var minSpeed, out var maxSpeed, out _) && minSpeed <= maxSpeed)
                    {
                        _minFanSpeedPercent = Math.Min(minSpeed, 100u);
                        _maxFanSpeedPercent = Math.Min(maxSpeed, 100u);
                    }
                    else
                    {
                        _minFanSpeedPercent = null;
                        _maxFanSpeedPercent = null;
                    }

                    var range = _minFanSpeedPercent.HasValue && _maxFanSpeedPercent.HasValue
                        ? $"allowed={_minFanSpeedPercent.Value}-{_maxFanSpeedPercent.Value}%"
                        : "allowed=driver-defined";
                    var sample = BuildFanSampleMessage(client, device, fanCount);

                    return Task.FromResult(NvmlCapabilityResult.Supported($"{name}: NVML fan control available. driver={_driverVersion}, fans={fanCount}, {range}, {sample}, dll={NvmlNative.DllPath}."));
                }

                client.Dispose();
                var details = rejectedDevices.Count == 0 ? "no usable GPU fan device was found" : string.Join("; ", rejectedDevices);
                return Task.FromResult(NvmlCapabilityResult.Unsupported($"NVML loaded, but no controllable NVIDIA GPU fan was found: {details}."));
            }
            catch (Exception ex)
            {
                client.Dispose();
                return Task.FromResult(NvmlCapabilityResult.Failed($"NVML probe failed: {ex.Message}"));
            }
        }
    }

    public Task<GpuFanState> GetStateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            ThrowIfDisposed();

            if (_client is null || _device == IntPtr.Zero || _fanCount == 0)
            {
                return Task.FromResult(new GpuFanState(null, false, "NVML fan control not probed"));
            }

            var duty = _lastDuty;
            var message = _overrideActive
                ? $"{_gpuName}: manual override active"
                : $"{_gpuName}: driver/default control";

            var sample = BuildFanSampleMessage(_client, _device, _fanCount);
            if (!string.IsNullOrWhiteSpace(sample))
            {
                message += $"; {sample}";
            }

            if (_client.TryGetFanSpeedPercent(_device, 0, out var fanSpeed, out _))
            {
                duty = (int)fanSpeed;
            }

            return Task.FromResult(new GpuFanState(duty, _overrideActive, message));
        }
    }

    public Task SetDutyAsync(int dutyPercent, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            ThrowIfDisposed();

            if (_client is null || _device == IntPtr.Zero || _fanCount == 0)
            {
                throw new NotSupportedException("NVML fan control was not successfully probed.");
            }

            var duty = ClampToNvmlRange(dutyPercent);
            try
            {
                for (uint fan = 0; fan < _fanCount; fan++)
                {
                    _client.SetFanSpeed(_device, fan, (uint)duty);
                }
            }
            catch
            {
                ReleaseLocked(throwOnFailure: false);
                throw;
            }

            _lastDuty = duty;
            _overrideActive = true;
        }

        return Task.CompletedTask;
    }

    public Task ReleaseAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            ThrowIfDisposed();
            ReleaseLocked(throwOnFailure: true);
        }

        return Task.CompletedTask;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            ReleaseLocked(throwOnFailure: false);
            _client?.Dispose();
            _client = null;
            _device = IntPtr.Zero;
            _disposed = true;
        }
    }

    private int ClampToNvmlRange(int dutyPercent)
    {
        var duty = Math.Clamp(dutyPercent, 0, 100);
        if (_minFanSpeedPercent.HasValue)
        {
            duty = Math.Max(duty, (int)_minFanSpeedPercent.Value);
        }

        if (_maxFanSpeedPercent.HasValue)
        {
            duty = Math.Min(duty, (int)_maxFanSpeedPercent.Value);
        }

        return duty;
    }

    private void ReleaseLocked(bool throwOnFailure)
    {
        if (_client is null || _device == IntPtr.Zero || _fanCount == 0)
        {
            _overrideActive = false;
            _lastDuty = null;
            return;
        }

        var errors = new List<string>();
        for (uint fan = 0; fan < _fanCount; fan++)
        {
            try
            {
                _client.SetDefaultFanSpeed(_device, fan);
            }
            catch (Exception ex)
            {
                errors.Add($"fan {fan}: {ex.Message}");
            }
        }

        if (errors.Count == 0)
        {
            _overrideActive = false;
            _lastDuty = null;
            return;
        }

        if (throwOnFailure)
        {
            throw new InvalidOperationException($"NVML default fan restore failed: {string.Join("; ", errors)}");
        }
    }

    private static string BuildFanSampleMessage(NvmlNative client, IntPtr device, uint fanCount)
    {
        var parts = new List<string>();
        var fansToReport = Math.Min(fanCount, 2u);

        for (uint fan = 0; fan < fansToReport; fan++)
        {
            var fanParts = new List<string>();
            if (client.TryGetFanSpeedPercent(device, fan, out var percent, out _))
            {
                fanParts.Add($"{percent}%");
            }

            if (client.TryGetTargetFanSpeed(device, fan, out var targetPercent, out _))
            {
                fanParts.Add($"target={targetPercent}%");
            }

            if (client.TryGetFanSpeedRpm(device, fan, out var rpm, out _))
            {
                fanParts.Add($"{rpm}rpm");
            }

            if (fanParts.Count > 0)
            {
                parts.Add($"fan{fan}={string.Join("/", fanParts)}");
            }
        }

        if (client.TryGetTemperatureC(device, out var tempC, out _))
        {
            parts.Add($"temp={tempC}C");
        }

        return parts.Count == 0 ? "readback=unavailable" : string.Join(", ", parts);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
