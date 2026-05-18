using Microsoft.Extensions.Logging;
using PicoFan.Core.Config;
using PicoFan.Core.Status;
using PicoFan.Service.Services;

namespace PicoFan.Service.Serial;

public sealed class SerialConnectionManager
{
    private readonly ISerialPortFactory _factory;
    private readonly StatusStore _statusStore;
    private readonly ILogger<SerialConnectionManager> _logger;
    private readonly PicoProtocolClient _protocol = new();
    private readonly CoolingConfig _config;
    private ISerialPort? _port;
    private bool _forceReconnect;
    private readonly object _pendingConfigSync = new();
    private Queue<string> _pendingConfigLines = new();
    private CoolingConfig _latestPicoConfig;

    public SerialConnectionManager(
        ISerialPortFactory factory,
        StatusStore statusStore,
        ILogger<SerialConnectionManager> logger,
        CoolingConfig config)
    {
        _factory = factory;
        _statusStore = statusStore;
        _logger = logger;
        _config = config;
        _latestPicoConfig = config;
    }

    public void RequestReconnect()
    {
        _forceReconnect = true;
    }

    public void QueueConfig(CoolingConfig config)
    {
        var payload = PicoConfigPayloadBuilder.BuildBase64Url(config);
        var lines = _protocol.CreateConfigChunks(config.ConfigId, payload);
        lock (_pendingConfigSync)
        {
            _latestPicoConfig = config;
            _pendingConfigLines = new Queue<string>(lines);
        }
    }

    public async Task RunAsync(Func<CancellationToken, Task<PicoFan.Core.FanControl.TemperatureSnapshot>> readSnapshot, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_config.Serial.PortName))
        {
            _statusStore.Update(s => s with
            {
                Pico = s.Pico with { ConnectionState = SerialConnectionState.NotConfigured, PortName = null, FirmwareState = "serial port not configured" }
            });

            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(_config.ServiceTiming.TelemetrySendMs, cancellationToken).ConfigureAwait(false);
            }
            return;
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await ConnectAndLoopAsync(readSnapshot, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Serial loop failed.");
                _statusStore.Update(s => s with
                {
                    Pico = s.Pico with { ConnectionState = SerialConnectionState.Faulted, LastError = ex.Message, LastPacketAt = DateTimeOffset.Now }
                });
            }
            finally
            {
                try
                {
                    _port?.Dispose();
                }
                catch
                {
                    // best effort
                }

                _port = null;
            }

            await Task.Delay(_config.ServiceTiming.SerialReconnectMs, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ConnectAndLoopAsync(Func<CancellationToken, Task<PicoFan.Core.FanControl.TemperatureSnapshot>> readSnapshot, CancellationToken cancellationToken)
    {
        _statusStore.Update(s => s with
        {
            Pico = s.Pico with { ConnectionState = SerialConnectionState.Connecting, PortName = _config.Serial.PortName }
        });

        _port = _factory.Create(_config.Serial.PortName!, _config.Serial.BaudRate);
        _port.Open();
        _statusStore.Update(s => s with
        {
            Pico = s.Pico with { ConnectionState = SerialConnectionState.Connected, PortName = _config.Serial.PortName, FirmwareState = "connected" }
        });

        await _port.WriteLineAsync(_protocol.CreateStatusRequest(), cancellationToken).ConfigureAwait(false);
        if (_config.ServiceTiming.ConfigResendAfterConnect)
        {
            QueueConfig(_latestPicoConfig);
        }
        var nextTelemetry = DateTimeOffset.MinValue;

        while (!cancellationToken.IsCancellationRequested && !_forceReconnect)
        {
            while (TryTakePendingConfigLine(out var configLine))
            {
                await _port.WriteLineAsync(configLine, cancellationToken).ConfigureAwait(false);
            }

            var now = DateTimeOffset.Now;
            if (now >= nextTelemetry)
            {
                var snapshot = await readSnapshot(cancellationToken).ConfigureAwait(false);
                await _port.WriteLineAsync(_protocol.CreateTelemetry(snapshot), cancellationToken).ConfigureAwait(false);
                nextTelemetry = now.AddMilliseconds(_config.ServiceTiming.TelemetrySendMs);
            }

            var line = await _port.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(line))
            {
                HandleIncoming(line);
            }
        }

        _forceReconnect = false;
    }

    private bool TryTakePendingConfigLine(out string line)
    {
        lock (_pendingConfigSync)
        {
            if (_pendingConfigLines.Count > 0)
            {
                line = _pendingConfigLines.Dequeue();
                return true;
            }
        }

        line = "";
        return false;
    }

    private void HandleIncoming(string line)
    {
        var decoded = _protocol.DecodeIncoming(line);
        if (!decoded.Success || decoded.Packet is null)
        {
            _statusStore.Update(s => s with
            {
                Pico = s.Pico with { LastError = decoded.Error, LastPacketAt = DateTimeOffset.Now }
            });
            return;
        }

        if (decoded.Packet.Kind == Core.Protocol.PacketKind.Status)
        {
            _statusStore.Update(s => s with
            {
                Pico = PicoProtocolClient.ToPicoStatus(decoded.Packet, SerialConnectionState.Connected, _config.Serial.PortName)
            });
        }
        else if (decoded.Packet.Kind == Core.Protocol.PacketKind.Ack)
        {
            var ok = decoded.Packet.Fields.GetValueOrDefault("ok") == "1";
            var err = decoded.Packet.Fields.GetValueOrDefault("err", "0");
            _statusStore.Update(s => s with
            {
                Pico = s.Pico with
                {
                    FirmwareState = ok ? "ack" : "config_rejected",
                    LastError = ok ? "" : $"pico rejected packet seq={decoded.Packet.Sequence} err={err}",
                    LastPacketAt = DateTimeOffset.Now
                }
            });
        }
        else if (decoded.Packet.Kind == Core.Protocol.PacketKind.Error)
        {
            var err = decoded.Packet.Fields.GetValueOrDefault("err", "unknown");
            var msg = decoded.Packet.Fields.GetValueOrDefault("msg", "error");
            _statusStore.Update(s => s with
            {
                Pico = s.Pico with
                {
                    FirmwareState = "error",
                    LastError = $"pico error seq={decoded.Packet.Sequence} err={err} msg={msg}",
                    LastPacketAt = DateTimeOffset.Now
                }
            });
        }
        else
        {
            _statusStore.Update(s => s with
            {
                Pico = s.Pico with { FirmwareState = decoded.Packet.Kind.ToString(), LastError = "", LastPacketAt = DateTimeOffset.Now }
            });
        }
    }
}
