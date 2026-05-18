using System.Globalization;
using System.Text;

namespace PicoFan.Core.Protocol;

public static class ProtocolEncoder
{
    public static string EncodeTelemetry(TelemetryPacket packet)
    {
        var fields = new List<(string Key, string Value)>
        {
            ("v", "1"),
            ("kind", "telemetry"),
            ("seq", packet.Sequence.ToString(CultureInfo.InvariantCulture)),
            ("ms", packet.Milliseconds.ToString(CultureInfo.InvariantCulture)),
        };

        AddTemp(fields, "cpu", packet.Cpu);
        AddTemp(fields, "gpu", packet.Gpu);
        AddTemp(fields, "motherboard", packet.Motherboard);
        AddTemp(fields, "ram", packet.Ram);
        return WithCrc(ProtocolConstants.PcToPico, fields);
    }

    public static string EncodeHeartbeat(uint sequence, uint ms)
    {
        return WithCrc(ProtocolConstants.PcToPico,
        [
            ("v", "1"),
            ("kind", "heartbeat"),
            ("seq", sequence.ToString(CultureInfo.InvariantCulture)),
            ("ms", ms.ToString(CultureInfo.InvariantCulture))
        ]);
    }

    public static string EncodeStatusRequest(uint sequence)
    {
        return WithCrc(ProtocolConstants.PcToPico,
        [
            ("v", "1"),
            ("kind", "status_request"),
            ("seq", sequence.ToString(CultureInfo.InvariantCulture))
        ]);
    }

    public static string EncodeConfigChunk(ConfigChunkPacket packet)
    {
        if (packet.ChunkIndex < 1 || packet.ChunkCount < 1 || packet.ChunkIndex > packet.ChunkCount)
        {
            throw new ArgumentOutOfRangeException(nameof(packet), "Config chunk index/count are invalid.");
        }

        return WithCrc(ProtocolConstants.PcToPico,
        [
            ("v", "1"),
            ("kind", "config"),
            ("seq", packet.Sequence.ToString(CultureInfo.InvariantCulture)),
            ("configId", packet.ConfigId),
            ("chunk", $"{packet.ChunkIndex}/{packet.ChunkCount}"),
            ("payload", packet.Payload)
        ]);
    }

    public static string EncodeStatus(StatusPacket packet)
    {
        return WithCrc(ProtocolConstants.PicoToPc,
        [
            ("v", "1"),
            ("kind", "status"),
            ("seq", packet.Sequence.ToString(CultureInfo.InvariantCulture)),
            ("state", packet.State),
            ("cpuDuty", packet.CpuDuty.ToString(CultureInfo.InvariantCulture)),
            ("caseDuty", packet.CaseDuty.ToString(CultureInfo.InvariantCulture)),
            ("lastRxMs", packet.LastRxMs.ToString(CultureInfo.InvariantCulture)),
            ("configId", packet.ConfigId),
            ("err", packet.ErrorCode.ToString(CultureInfo.InvariantCulture))
        ]);
    }

    public static string EncodeAck(AckPacket packet)
    {
        return WithCrc(ProtocolConstants.PicoToPc,
        [
            ("v", "1"),
            ("kind", "ack"),
            ("seq", packet.Sequence.ToString(CultureInfo.InvariantCulture)),
            ("ok", packet.Ok ? "1" : "0"),
            ("err", packet.ErrorCode.ToString(CultureInfo.InvariantCulture))
        ]);
    }

    public static string EncodeError(ErrorPacket packet)
    {
        return WithCrc(ProtocolConstants.PicoToPc,
        [
            ("v", "1"),
            ("kind", "error"),
            ("seq", packet.Sequence.ToString(CultureInfo.InvariantCulture)),
            ("err", packet.ErrorCode.ToString(CultureInfo.InvariantCulture)),
            ("msg", packet.Message.Replace(' ', '_'))
        ]);
    }

    private static void AddTemp(List<(string Key, string Value)> fields, string key, double? value)
    {
        fields.Add((key, value.HasValue ? value.Value.ToString("0.0", CultureInfo.InvariantCulture) : "nan"));
    }

    private static string WithCrc(string direction, IEnumerable<(string Key, string Value)> fields)
    {
        var builder = new StringBuilder(direction);
        foreach (var (key, value) in fields)
        {
            builder.Append(' ').Append(key).Append('=').Append(value);
        }

        var prefix = builder.ToString();
        var crc = Crc32.ComputeAscii(prefix);
        return $"{prefix} crc={crc:X8}";
    }
}
