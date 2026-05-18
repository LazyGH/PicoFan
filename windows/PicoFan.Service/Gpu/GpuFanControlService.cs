using Microsoft.Extensions.Logging;
using PicoFan.Core.Config;
using PicoFan.Core.FanControl;
using PicoFan.Core.Status;
using PicoFan.Nvml;
using PicoFan.Service.Services;

namespace PicoFan.Service.Gpu;

public sealed class GpuFanControlService
{
    private readonly INvidiaGpuFanController _controller;
    private readonly ConfigStore _configStore;
    private readonly StatusStore _statusStore;
    private readonly ILogger<GpuFanControlService> _logger;
    private int? _lastDuty;

    public GpuFanControlService(
        INvidiaGpuFanController controller,
        ConfigStore configStore,
        StatusStore statusStore,
        ILogger<GpuFanControlService> logger)
    {
        _controller = controller;
        _configStore = configStore;
        _statusStore = statusStore;
        _logger = logger;
    }

    public async Task RunAsync(Func<TemperatureSnapshot> getSnapshot, CancellationToken cancellationToken)
    {
        var config = _configStore.Current;
        if (!config.GpuFanControl.Enabled)
        {
            SetStatus(GpuFanModuleState.Disabled, null, "disabled by config");
            return;
        }

        SetStatus(GpuFanModuleState.Pending, null, "startup delay");
        await Task.Delay(TimeSpan.FromSeconds(config.GpuFanControl.StartupDelaySeconds), cancellationToken).ConfigureAwait(false);

        var probe = await _controller.ProbeAsync(cancellationToken).ConfigureAwait(false);
        if (!probe.Available)
        {
            SetStatus(probe.Status == "Failed" ? GpuFanModuleState.Failed : GpuFanModuleState.Unsupported, null, probe.Message);
            return;
        }

        SetStatus(GpuFanModuleState.Available, null, probe.Message);
        var expression = SourceExpressionParser.Parse(config.GpuFanControl.Source);

        while (!cancellationToken.IsCancellationRequested)
        {
            config = _configStore.Current;
            if (!config.GpuFanControl.Enabled)
            {
                await ReleaseAsync(cancellationToken).ConfigureAwait(false);
                SetStatus(GpuFanModuleState.Disabled, null, "disabled by config");
                return;
            }

            try
            {
                var source = expression.Evaluate(getSnapshot());
                if (source.IsAvailable)
                {
                    var target = FanCurveEvaluator.Evaluate(config.GpuFanControl.Curve, source.ValueC);
                    target = Math.Clamp(target, config.GpuFanControl.MinDutyPercent, config.GpuFanControl.MaxDutyPercent);
                    var next = _lastDuty.HasValue
                        ? LimitStep(_lastDuty.Value, target, config.GpuFanControl.MaxStepPercentPerUpdate)
                        : target;
                    await _controller.SetDutyAsync(next, cancellationToken).ConfigureAwait(false);
                    var state = await _controller.GetStateAsync(cancellationToken).ConfigureAwait(false);
                    _lastDuty = state.DutyPercent ?? next;
                    SetStatus(GpuFanModuleState.Available, _lastDuty, "controlling");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "GPU fan control failed.");
                if (config.GpuFanControl.RestoreDefaultOnError)
                {
                    await ReleaseAsync(CancellationToken.None).ConfigureAwait(false);
                }

                SetStatus(GpuFanModuleState.Failed, _lastDuty, ex.Message);
                return;
            }

            await Task.Delay(config.GpuFanControl.UpdateMs, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task TestAsync(int dutyPercent, TimeSpan duration, CancellationToken cancellationToken)
    {
        var probe = await _controller.ProbeAsync(cancellationToken).ConfigureAwait(false);
        if (!probe.Available)
        {
            throw new InvalidOperationException(probe.Message);
        }

        var duty = Math.Clamp(dutyPercent, 0, 100);
        await _controller.SetDutyAsync(duty, cancellationToken).ConfigureAwait(false);
        var state = await _controller.GetStateAsync(cancellationToken).ConfigureAwait(false);
        SetStatus(GpuFanModuleState.Available, state.DutyPercent ?? duty, "manual test");
        try
        {
            await Task.Delay(duration, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await ReleaseAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    public async Task ReleaseAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _controller.ReleaseAsync(cancellationToken).ConfigureAwait(false);
            _lastDuty = null;
            SetStatus(GpuFanModuleState.Released, null, "released to driver/default");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GPU fan release failed.");
            SetStatus(GpuFanModuleState.Failed, _lastDuty, $"release failed: {ex.Message}");
        }
    }

    private void SetStatus(GpuFanModuleState state, int? duty, string message)
    {
        _statusStore.Update(s => s with
        {
            Gpu = new GpuFanRuntimeStatus(state, duty, _configStore.Current.GpuFanControl.Provider, message, DateTimeOffset.Now)
        });
    }

    private static int LimitStep(int previous, int target, int maxStep)
    {
        var delta = target - previous;
        if (Math.Abs(delta) <= maxStep)
        {
            return target;
        }

        return previous + Math.Sign(delta) * Math.Max(1, maxStep);
    }
}
