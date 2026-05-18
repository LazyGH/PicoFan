namespace PicoFan.Nvapi;

public sealed class FakeNvidiaGpuFanController : INvidiaGpuFanController
{
    private readonly NvapiCapabilityResult _probeResult;
    private int? _duty;

    public FakeNvidiaGpuFanController(NvapiCapabilityResult? probeResult = null)
    {
        _probeResult = probeResult ?? NvapiCapabilityResult.Supported("fake controller");
    }

    public int SetCallCount { get; private set; }
    public int ReleaseCallCount { get; private set; }

    public Task<NvapiCapabilityResult> ProbeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_probeResult);
    }

    public Task<GpuFanState> GetStateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new GpuFanState(_duty, _duty.HasValue, "fake"));
    }

    public Task SetDutyAsync(int dutyPercent, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SetCallCount++;
        _duty = Math.Clamp(dutyPercent, 0, 100);
        return Task.CompletedTask;
    }

    public Task ReleaseAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReleaseCallCount++;
        _duty = null;
        return Task.CompletedTask;
    }
}
