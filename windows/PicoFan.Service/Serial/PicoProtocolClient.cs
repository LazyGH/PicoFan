using PicoFan.Core.FanControl;
using PicoFan.Core.Protocol;
using PicoFan.Core.Status;

namespace PicoFan.Service.Serial;

public sealed class PicoProtocolClient
{
    private uint _sequence = 1;
    private readonly SequenceTracker _incomingSequences = new();

    public string CreateTelemetry(TemperatureSnapshot snapshot)
    {
        return ProtocolEncoder.EncodeTelemetry(new TelemetryPacket(
            NextSequence(),
            (uint)Environment.TickCount64,
            snapshot.Cpu,
            snapshot.Gpu,
            snapshot.Motherboard,
            snapshot.Ram));
    }

    public string CreateStatusRequest() => ProtocolEncoder.EncodeStatusRequest(NextSequence());

    public string CreateHeartbeat() => ProtocolEncoder.EncodeHeartbeat(NextSequence(), (uint)Environment.TickCount64);

    public IReadOnlyList<string> CreateConfigChunks(string configId, string base64UrlPayload, int chunkPayloadSize = 360)
    {
        var lines = new List<string>();
        var count = Math.Max(1, (int)Math.Ceiling(base64UrlPayload.Length / (double)chunkPayloadSize));
        for (var i = 0; i < count; i++)
        {
            var start = i * chunkPayloadSize;
            var length = Math.Min(chunkPayloadSize, base64UrlPayload.Length - start);
            var payload = base64UrlPayload.Substring(start, length);
            lines.Add(ProtocolEncoder.EncodeConfigChunk(new ConfigChunkPacket(NextSequence(), configId, i + 1, count, payload)));
        }

        return lines;
    }

    public ProtocolDecodeResult DecodeIncoming(string line)
    {
        var decoded = ProtocolDecoder.Decode(line);
        if (!decoded.Success || decoded.Packet is null)
        {
            return decoded;
        }

        if (!_incomingSequences.Accept(decoded.Packet.Sequence))
        {
            return ProtocolDecodeResult.Fail("duplicate seq");
        }

        return decoded;
    }

    public static PicoRuntimeStatus ToPicoStatus(ProtocolPacket packet, SerialConnectionState connectionState, string? portName)
    {
        if (packet.Kind != PacketKind.Status)
        {
            return new PicoRuntimeStatus(connectionState, portName, packet.Kind.ToString(), 0, 0, "", "", DateTimeOffset.Now);
        }

        var fields = packet.Fields;
        return new PicoRuntimeStatus(
            connectionState,
            portName,
            fields.GetValueOrDefault("state", "unknown"),
            ParseInt(fields.GetValueOrDefault("cpuDuty"), 0),
            ParseInt(fields.GetValueOrDefault("caseDuty"), 0),
            fields.GetValueOrDefault("configId", "unknown"),
            fields.GetValueOrDefault("err", "0"),
            DateTimeOffset.Now);
    }

    private uint NextSequence() => _sequence++;

    private static int ParseInt(string? text, int fallback)
    {
        return int.TryParse(text, out var value) ? value : fallback;
    }
}
