namespace PicoFan.Core.Protocol;

public enum PacketKind
{
    Telemetry,
    Heartbeat,
    StatusRequest,
    Config,
    Status,
    Ack,
    Error
}
