using PicoFan.Nvapi.Native;

namespace PicoFan.Nvapi;

public sealed class NvapiGpuFanController : INvidiaGpuFanController
{
    private readonly object _sync = new();
    private NvapiNative? _client;
    private IntPtr _gpu;
    private uint _defaultPolicy;
    private string _gpuName = "NVIDIA GPU";
    private bool _overrideActive;
    private int? _lastDuty;

    public Task<NvapiCapabilityResult> ProbeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return Task.FromResult(NvapiCapabilityResult.Unsupported("NVAPI is only available on Windows."));
        }

        lock (_sync)
        {
            if (_client is not null && _gpu != IntPtr.Zero)
            {
                return Task.FromResult(NvapiCapabilityResult.Supported($"{_gpuName}: NVAPI cooler override already probed."));
            }

            if (!NvapiNative.TryCreate(out var client, out var message) || client is null)
            {
                return Task.FromResult(NvapiCapabilityResult.Unsupported(message));
            }

            try
            {
                var gpus = client.EnumeratePhysicalGpus();
                if (gpus.Count == 0)
                {
                    client.Dispose();
                    return Task.FromResult(NvapiCapabilityResult.Unsupported("No NVIDIA physical GPU was enumerated by NVAPI."));
                }

                foreach (var gpu in gpus)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var name = client.GetGpuName(gpu);
                    if (!client.HasCoolerOverride)
                    {
                        client.Dispose();
                        return Task.FromResult(NvapiCapabilityResult.Unsupported($"{name}: NVAPI cooler override interfaces are not exposed by this driver."));
                    }

                    if (!client.TryGetCoolerSettings(gpu, out var coolerSettings, out var coolerError))
                    {
                        continue;
                    }

                    _client = client;
                    _gpu = gpu;
                    _gpuName = name;
                    _defaultPolicy = coolerSettings.FirstDefaultPolicy();
                    var temp = client.GetGpuTemperatureC(gpu);
                    var rpm = client.GetTachRpm(gpu);
                    var details = $"{name}: NVAPI cooler override available. {client.GetInterfaceVersionString()}";
                    if (temp.HasValue)
                    {
                        details += $" temp={temp.Value}C";
                    }

                    if (rpm.HasValue)
                    {
                        details += $" tach={rpm.Value}rpm";
                    }

                    return Task.FromResult(NvapiCapabilityResult.Supported(details));
                }

                client.Dispose();
                return Task.FromResult(NvapiCapabilityResult.Unsupported("NVAPI loaded, but cooler settings probe failed for all NVIDIA GPUs."));
            }
            catch (Exception ex)
            {
                client.Dispose();
                return Task.FromResult(NvapiCapabilityResult.Failed(ex.Message));
            }
        }
    }

    public Task<GpuFanState> GetStateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            var message = _overrideActive
                ? $"{_gpuName}: manual override active"
                : $"{_gpuName}: driver/default control";
            return Task.FromResult(new GpuFanState(_lastDuty, _overrideActive, message));
        }
    }

    public Task SetDutyAsync(int dutyPercent, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            if (_client is null || _gpu == IntPtr.Zero)
            {
                throw new NotSupportedException("NVAPI cooler override was not successfully probed.");
            }

            var duty = Math.Clamp(dutyPercent, 0, 100);
            _client.SetManualDuty(_gpu, duty);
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
            if (_client is not null && _gpu != IntPtr.Zero)
            {
                _client.RestoreDefaultPolicy(_gpu, _defaultPolicy);
            }

            _overrideActive = false;
            _lastDuty = null;
        }

        return Task.CompletedTask;
    }
}
