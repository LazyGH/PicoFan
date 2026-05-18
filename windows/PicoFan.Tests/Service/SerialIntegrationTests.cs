using System.Collections.Concurrent;
using System.IO;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using PicoFan.Core.Config;
using PicoFan.Core.FanControl;
using PicoFan.Core.Protocol;
using PicoFan.Core.Status;
using PicoFan.Service.Serial;
using PicoFan.Service.Services;

namespace PicoFan.Tests.Service;

public sealed class SerialIntegrationTests
{
    [Fact]
    public async Task ReconnectsAndResendsConfigAfterOpenFailure()
    {
        var config = TestConfig("reconnect-config");
        var status = new StatusStore();
        var first = new FakeSerialPort("COMTEST", new IOException("open failed"));
        var second = new FakeSerialPort("COMTEST");
        var manager = CreateManager(config, status, new FakeSerialPortFactory(first, second));
        manager.QueueConfig(config);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var runTask = manager.RunAsync(ReadSnapshotAsync, cts.Token);

        var configLine = await second.WaitForWriteAsync(line => line.Contains("kind=config", StringComparison.Ordinal), TimeSpan.FromSeconds(2));

        Assert.Contains("configId=reconnect-config", configLine);
        Assert.Equal(SerialConnectionState.Connected, status.Current.Pico.ConnectionState);
        await StopAsync(runTask, cts);
    }

    [Fact]
    public async Task PicoRejectAckMarksConfigRejected()
    {
        var config = TestConfig("reject-config");
        var status = new StatusStore();
        var port = new FakeSerialPort("COMTEST");
        var manager = CreateManager(config, status, new FakeSerialPortFactory(port));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var runTask = manager.RunAsync(ReadSnapshotAsync, cts.Token);
        await port.WaitForWriteAsync(line => line.Contains("kind=status_request", StringComparison.Ordinal), TimeSpan.FromSeconds(1));

        port.EnqueueRead(ProtocolEncoder.EncodeAck(new AckPacket(100, false, 34)));
        await WaitUntilAsync(() => status.Current.Pico.FirmwareState == "config_rejected", TimeSpan.FromSeconds(1));

        Assert.Contains("pico rejected", status.Current.Pico.LastError, StringComparison.OrdinalIgnoreCase);
        await StopAsync(runTask, cts);
    }

    [Fact]
    public async Task DuplicateSequenceIsReportedWithoutDisconnecting()
    {
        var config = TestConfig("duplicate-seq-config");
        var status = new StatusStore();
        var port = new FakeSerialPort("COMTEST");
        var manager = CreateManager(config, status, new FakeSerialPortFactory(port));
        var ack = ProtocolEncoder.EncodeAck(new AckPacket(42, true, 0));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var runTask = manager.RunAsync(ReadSnapshotAsync, cts.Token);
        await port.WaitForWriteAsync(line => line.Contains("kind=status_request", StringComparison.Ordinal), TimeSpan.FromSeconds(1));

        port.EnqueueRead(ack);
        await WaitUntilAsync(() => status.Current.Pico.FirmwareState == "ack", TimeSpan.FromSeconds(1));
        port.EnqueueRead(ack);
        await WaitUntilAsync(() => status.Current.Pico.LastError == "duplicate seq", TimeSpan.FromSeconds(1));

        Assert.Equal(SerialConnectionState.Connected, status.Current.Pico.ConnectionState);
        await StopAsync(runTask, cts);
    }

    [Fact]
    public async Task BadCrcIsReportedWithoutDisconnecting()
    {
        var config = TestConfig("bad-crc-config");
        var status = new StatusStore();
        var port = new FakeSerialPort("COMTEST");
        var manager = CreateManager(config, status, new FakeSerialPortFactory(port));
        var valid = ProtocolEncoder.EncodeStatus(new StatusPacket(55, "normal", 40, 45, 123, "bad-crc-config", 0));
        var badCrc = valid[..^1] + (valid[^1] == '0' ? '1' : '0');

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var runTask = manager.RunAsync(ReadSnapshotAsync, cts.Token);
        await port.WaitForWriteAsync(line => line.Contains("kind=status_request", StringComparison.Ordinal), TimeSpan.FromSeconds(1));

        port.EnqueueRead(badCrc);
        await WaitUntilAsync(() => status.Current.Pico.LastError == "crc mismatch", TimeSpan.FromSeconds(1));

        Assert.Equal(SerialConnectionState.Connected, status.Current.Pico.ConnectionState);
        await StopAsync(runTask, cts);
    }

    [Fact]
    public async Task SerialReadTimeoutContinuesTelemetryLoop()
    {
        var config = TestConfig("timeout-recovery-config");
        config.ServiceTiming.TelemetrySendMs = 25;
        var status = new StatusStore();
        var port = new FakeSerialPort("COMTEST");
        var manager = CreateManager(config, status, new FakeSerialPortFactory(port));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var runTask = manager.RunAsync(ReadSnapshotAsync, cts.Token);
        await port.WaitForWriteAsync(line => line.Contains("kind=status_request", StringComparison.Ordinal), TimeSpan.FromSeconds(1));

        port.EnqueueReadTimeout();
        port.EnqueueReadTimeout();
        await WaitUntilAsync(() => port.Written.Count(line => line.Contains("kind=telemetry", StringComparison.Ordinal)) >= 2, TimeSpan.FromSeconds(2));

        Assert.Equal(SerialConnectionState.Connected, status.Current.Pico.ConnectionState);
        await StopAsync(runTask, cts);
    }

    [Fact]
    public async Task NewManagerSendsConfigAfterServiceRestart()
    {
        var config = TestConfig("service-restart-config");
        var status = new StatusStore();
        var port = new FakeSerialPort("COMTEST");
        var manager = CreateManager(config, status, new FakeSerialPortFactory(port));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var runTask = manager.RunAsync(ReadSnapshotAsync, cts.Token);

        var configLine = await port.WaitForWriteAsync(line => line.Contains("kind=config", StringComparison.Ordinal), TimeSpan.FromSeconds(2));

        Assert.Contains("configId=service-restart-config", configLine);
        await StopAsync(runTask, cts);
    }

    private static SerialConnectionManager CreateManager(CoolingConfig config, StatusStore status, ISerialPortFactory factory)
    {
        using var loggerFactory = LoggerFactory.Create(_ => { });
        return new SerialConnectionManager(factory, status, loggerFactory.CreateLogger<SerialConnectionManager>(), config);
    }

    private static CoolingConfig TestConfig(string configId)
    {
        var config = ConfigDefaults.Create();
        config.ConfigId = configId;
        config.Serial.PortName = "COMTEST";
        config.Serial.BaudRate = 115200;
        config.ServiceTiming.TelemetrySendMs = 50;
        config.ServiceTiming.SerialReconnectMs = 20;
        config.ServiceTiming.ConfigResendAfterConnect = true;
        return config;
    }

    private static Task<TemperatureSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new TemperatureSnapshot(51, 62, null, null, DateTimeOffset.Now));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var end = DateTimeOffset.Now + timeout;
        while (DateTimeOffset.Now < end)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.True(condition(), "Condition was not met before timeout.");
    }

    private static async Task StopAsync(Task runTask, CancellationTokenSource cts)
    {
        await cts.CancelAsync();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException)
        {
        }
    }

    private sealed class FakeSerialPortFactory : ISerialPortFactory
    {
        private readonly ConcurrentQueue<FakeSerialPort> _ports = new();

        public FakeSerialPortFactory(params FakeSerialPort[] ports)
        {
            foreach (var port in ports)
            {
                _ports.Enqueue(port);
            }
        }

        public ISerialPort Create(string portName, int baudRate)
        {
            return _ports.TryDequeue(out var port) ? port : new FakeSerialPort(portName);
        }
    }

    private sealed class FakeSerialPort : ISerialPort
    {
        private readonly Channel<ReadEvent> _reads = Channel.CreateUnbounded<ReadEvent>();
        private readonly List<string> _written = [];
        private readonly Exception? _openException;

        public FakeSerialPort(string portName, Exception? openException = null)
        {
            PortName = portName;
            _openException = openException;
        }

        public bool IsOpen { get; private set; }
        public string PortName { get; }

        public IReadOnlyList<string> Written
        {
            get
            {
                lock (_written)
                {
                    return _written.ToList();
                }
            }
        }

        public void Open()
        {
            if (_openException is not null)
            {
                throw _openException;
            }

            IsOpen = true;
        }

        public void Close()
        {
            IsOpen = false;
        }

        public Task WriteLineAsync(string line, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_written)
            {
                _written.Add(line);
            }

            return Task.CompletedTask;
        }

        public async Task<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            ReadEvent? next;
            if (!_reads.Reader.TryRead(out next))
            {
                await Task.Delay(25, cancellationToken).ConfigureAwait(false);
                if (!_reads.Reader.TryRead(out next))
                {
                    return null;
                }
            }

            if (next is null)
            {
                return null;
            }

            if (next.Exception is not null)
            {
                throw next.Exception;
            }

            return next.Line;
        }

        public void EnqueueRead(string line)
        {
            _reads.Writer.TryWrite(new ReadEvent(line, null));
        }

        public void EnqueueReadTimeout()
        {
            _reads.Writer.TryWrite(new ReadEvent(null, null));
        }

        public async Task<string> WaitForWriteAsync(Func<string, bool> predicate, TimeSpan timeout)
        {
            var end = DateTimeOffset.Now + timeout;
            while (DateTimeOffset.Now < end)
            {
                lock (_written)
                {
                    var found = _written.FirstOrDefault(predicate);
                    if (found is not null)
                    {
                        return found;
                    }
                }

                await Task.Delay(10);
            }

            throw new TimeoutException("Expected serial write did not occur.");
        }

        public void Dispose()
        {
            IsOpen = false;
        }
    }

    private sealed record ReadEvent(string? Line, Exception? Exception);
}
