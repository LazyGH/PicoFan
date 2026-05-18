namespace PicoFan.Service.Serial;

public sealed record SerialConnectionOptions(string? PortName, int BaudRate, int ReconnectMs, int TelemetryMs);
