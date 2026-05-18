using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PicoFan.Core.Config;
using PicoFan.Core.FanControl;
using PicoFan.Core.Status;
using PicoFan.Service.Gpu;
using PicoFan.Service.Logging;
using PicoFan.Service.Sensors;
using PicoFan.Service.Serial;

namespace PicoFan.Service.Services;

public sealed class CoolingControlWorker : BackgroundService
{
    private readonly ConfigStore _configStore;
    private readonly StatusStore _statusStore;
    private readonly ISensorProvider _sensorProvider;
    private readonly SerialConnectionManager _serialManager;
    private readonly GpuFanControlService _gpuService;
    private readonly RotatingJsonlLogger _jsonlLogger;
    private readonly ILogger<CoolingControlWorker> _logger;
    private readonly HysteresisController _cpuHysteresis = new();
    private readonly HysteresisController _caseHysteresis = new();
    private TemperatureSnapshot _lastSnapshot = TemperatureSnapshot.Empty;
    private int _lastCpuDuty = 70;
    private int _lastCaseDuty = 70;
    private DateTimeOffset _lastFanUpdate = DateTimeOffset.Now;

    public CoolingControlWorker(
        ConfigStore configStore,
        StatusStore statusStore,
        ISensorProvider sensorProvider,
        SerialConnectionManager serialManager,
        GpuFanControlService gpuService,
        RotatingJsonlLogger jsonlLogger,
        ILogger<CoolingControlWorker> logger)
    {
        _configStore = configStore;
        _statusStore = statusStore;
        _sensorProvider = sensorProvider;
        _serialManager = serialManager;
        _gpuService = gpuService;
        _jsonlLogger = jsonlLogger;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _statusStore.Update(s => s with { Health = ServiceHealth.Running, ActiveConfigId = _configStore.Current.ConfigId });

        var serialTask = _serialManager.RunAsync(ReadSnapshotForSerialAsync, stoppingToken);
        var gpuTask = _gpuService.RunAsync(() => _lastSnapshot, stoppingToken);
        var sensorTask = RunSensorLoopAsync(stoppingToken);

        try
        {
            await Task.WhenAll(serialTask, gpuTask, sensorTask).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // normal shutdown
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cooling control worker failed.");
            _statusStore.Update(s => s with { Health = ServiceHealth.Failed, Warnings = [..s.Warnings, ex.Message] });
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_configStore.Current.GpuFanControl.RestoreDefaultOnStop)
        {
            await _gpuService.ReleaseAsync(CancellationToken.None).ConfigureAwait(false);
        }

        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        await _sensorProvider.DisposeAsync().ConfigureAwait(false);
        _statusStore.Update(s => s with { Health = ServiceHealth.Stopped });
    }

    private async Task RunSensorLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var config = _configStore.Current;
            try
            {
                var snapshot = await _sensorProvider.ReadAsync(cancellationToken).ConfigureAwait(false);
                _lastSnapshot = snapshot;
                _statusStore.SetTemperatures(snapshot);
                UpdateFanStatus(snapshot, config);
                _statusStore.Update(s => s with { Sensors = _sensorProvider.Describe() });
                _jsonlLogger.Write("status", _statusStore.Current);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Sensor read failed.");
                var failedSnapshot = new TemperatureSnapshot(null, null, null, null, DateTimeOffset.Now);
                _lastSnapshot = failedSnapshot;
                _statusStore.SetTemperatures(failedSnapshot);
                UpdateFanStatus(failedSnapshot, config);
                _statusStore.Update(s => s with
                {
                    Health = ServiceHealth.Warning,
                    Sensors =
                    [
                        new("cpu", null, true, false, config.Sensors.Cpu.Bind, $"sensor read failed: {ex.Message}"),
                        new("gpu", null, true, false, config.Sensors.Gpu.Bind, $"sensor read failed: {ex.Message}"),
                        new("motherboard", null, false, false, config.Sensors.Motherboard.Bind, "unknown"),
                        new("ram", null, false, false, config.Sensors.Ram.Bind, "unknown")
                    ],
                    Warnings = [..s.Warnings.TakeLast(20), $"sensor read failed: {ex.Message}"]
                });
            }

            await Task.Delay(config.ServiceTiming.SensorPollMs, cancellationToken).ConfigureAwait(false);
        }
    }

    private Task<TemperatureSnapshot> ReadSnapshotForSerialAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_lastSnapshot == TemperatureSnapshot.Empty
            ? new TemperatureSnapshot(null, null, null, null, DateTimeOffset.Now)
            : _lastSnapshot);
    }

    private void UpdateFanStatus(TemperatureSnapshot snapshot, CoolingConfig config)
    {
        var now = DateTimeOffset.Now;
        var elapsed = now - _lastFanUpdate;
        _lastFanUpdate = now;

        var cpuDuty = ComputeFanDuty(config.Fan.Cpu, snapshot, _cpuHysteresis, _lastCpuDuty, elapsed, config);
        var caseDuty = ComputeFanDuty(config.Fan.Case, snapshot, _caseHysteresis, _lastCaseDuty, elapsed, config);
        _lastCpuDuty = cpuDuty;
        _lastCaseDuty = caseDuty;

        _statusStore.Update(s => s with
        {
            Fans =
            [
                new FanRuntimeStatus("cpu", config.Fan.Cpu.Source, cpuDuty, FanRpmStatus.UnknownNotConnected, null),
                new FanRuntimeStatus("case", config.Fan.Case.Source, caseDuty, FanRpmStatus.UnknownNotConnected, null)
            ],
            Warnings = BuildWarnings(snapshot, config)
        });
    }

    private static IReadOnlyList<string> BuildWarnings(TemperatureSnapshot snapshot, CoolingConfig config)
    {
        var warnings = new List<string>();
        if (!snapshot.Cpu.HasValue && config.Sensors.Cpu.Required) warnings.Add("required CPU temperature is unavailable");
        if (!snapshot.Gpu.HasValue && config.Sensors.Gpu.Required) warnings.Add("required GPU temperature is unavailable");
        if (IsOverTemp(snapshot, config)) warnings.Add("over-temperature fallback active");
        return warnings;
    }

    private static int ComputeFanDuty(FanConfig fan, TemperatureSnapshot snapshot, HysteresisController hysteresis, int previous, TimeSpan elapsed, CoolingConfig config)
    {
        if (IsOverTemp(snapshot, config))
        {
            return config.Safety.OvertempDutyPercent;
        }

        var source = SourceExpressionParser.Parse(fan.Source).Evaluate(snapshot);
        if (!source.IsAvailable)
        {
            return config.Safety.SensorFailureDutyPercent;
        }

        var target = FanCurveEvaluator.Evaluate(fan.Curve, source.ValueC);
        target = Math.Clamp(target, fan.MinDutyPercent, fan.MaxDutyPercent);
        target = hysteresis.Apply(source.ValueC, target, fan.HysteresisC);
        return DutyLimiter.Limit(previous, target, elapsed, config.PicoTiming.MaxPwmStepPercentPerSecond);
    }

    private static bool IsOverTemp(TemperatureSnapshot snapshot, CoolingConfig config)
    {
        return snapshot.Cpu >= config.Safety.CpuOvertempC ||
               snapshot.Gpu >= config.Safety.GpuOvertempC ||
               snapshot.Motherboard >= config.Safety.MotherboardOvertempC;
    }
}
