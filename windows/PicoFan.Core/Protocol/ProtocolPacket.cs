namespace PicoFan.Core.Protocol;

public sealed record ProtocolPacket(
    string Direction,
    int Version,
    PacketKind Kind,
    uint Sequence,
    IReadOnlyDictionary<string, string> Fields);

public sealed record TelemetryPacket(
    uint Sequence,
    uint Milliseconds,
    double? Cpu,
    double? Gpu,
    double? Motherboard,
    double? Ram);

public sealed record StatusPacket(
    uint Sequence,
    string State,
    int CpuDuty,
    int CaseDuty,
    uint LastRxMs,
    string ConfigId,
    int ErrorCode);

public sealed record AckPacket(uint Sequence, bool Ok, int ErrorCode);

public sealed record ErrorPacket(uint Sequence, int ErrorCode, string Message);

public sealed record ConfigChunkPacket(uint Sequence, string ConfigId, int ChunkIndex, int ChunkCount, string Payload);
