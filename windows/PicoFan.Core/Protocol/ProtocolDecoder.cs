using System.Globalization;

namespace PicoFan.Core.Protocol;

public static class ProtocolDecoder
{
    public static ProtocolDecodeResult Decode(string line)
    {
        if (line.Any(c => c > 0x7F))
        {
            return ProtocolDecodeResult.Fail("non-ASCII input");
        }

        if (line.Length > ProtocolConstants.MaxConfigLineLength)
        {
            return ProtocolDecodeResult.Fail("line too long");
        }

        var trimmed = line.Trim();
        var crcPos = trimmed.LastIndexOf(" crc=", StringComparison.Ordinal);
        if (crcPos <= 0)
        {
            return ProtocolDecodeResult.Fail("missing crc");
        }

        var prefix = trimmed[..crcPos];
        var crcText = trimmed[(crcPos + 5)..];
        if (crcText.Length != 8 || !uint.TryParse(crcText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var expectedCrc))
        {
            return ProtocolDecodeResult.Fail("invalid crc field");
        }

        var actualCrc = Crc32.ComputeAscii(prefix);
        if (actualCrc != expectedCrc)
        {
            return ProtocolDecodeResult.Fail("crc mismatch");
        }

        var tokens = prefix.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 4)
        {
            return ProtocolDecodeResult.Fail("packet too short");
        }

        var direction = tokens[0];
        if (direction is not ProtocolConstants.PcToPico and not ProtocolConstants.PicoToPc)
        {
            return ProtocolDecodeResult.Fail("invalid direction");
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 1; i < tokens.Length; i++)
        {
            var equals = tokens[i].IndexOf('=');
            if (equals <= 0)
            {
                return ProtocolDecodeResult.Fail("invalid field");
            }

            fields[tokens[i][..equals]] = tokens[i][(equals + 1)..];
        }

        if (!fields.TryGetValue("v", out var versionText) || !int.TryParse(versionText, out var version))
        {
            return ProtocolDecodeResult.Fail("missing v");
        }

        if (version != ProtocolConstants.Version)
        {
            return ProtocolDecodeResult.Fail("unsupported version");
        }

        if (!fields.TryGetValue("kind", out var kindText) || !TryKind(kindText, out var kind))
        {
            return ProtocolDecodeResult.Fail("unknown kind");
        }

        if (!fields.TryGetValue("seq", out var seqText) || !uint.TryParse(seqText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seq))
        {
            return ProtocolDecodeResult.Fail("missing seq");
        }

        if (kind == PacketKind.Config && !ValidateConfigChunk(fields, out var configError))
        {
            return ProtocolDecodeResult.Fail(configError);
        }

        return ProtocolDecodeResult.Ok(new ProtocolPacket(direction, version, kind, seq, fields));
    }

    private static bool TryKind(string text, out PacketKind kind)
    {
        kind = text switch
        {
            "telemetry" => PacketKind.Telemetry,
            "heartbeat" => PacketKind.Heartbeat,
            "status_request" => PacketKind.StatusRequest,
            "config" => PacketKind.Config,
            "status" => PacketKind.Status,
            "ack" => PacketKind.Ack,
            "error" => PacketKind.Error,
            _ => default
        };

        return text is "telemetry" or "heartbeat" or "status_request" or "config" or "status" or "ack" or "error";
    }

    private static bool ValidateConfigChunk(IReadOnlyDictionary<string, string> fields, out string error)
    {
        error = "";
        if (!fields.TryGetValue("chunk", out var chunk) || !fields.TryGetValue("payload", out var payload) || !fields.ContainsKey("configId"))
        {
            error = "missing config chunk field";
            return false;
        }

        var parts = chunk.Split('/');
        if (parts.Length != 2 ||
            !int.TryParse(parts[0], out var index) ||
            !int.TryParse(parts[1], out var count) ||
            index < 1 ||
            count < 1 ||
            index > count)
        {
            error = "invalid config chunk index/count";
            return false;
        }

        if (payload.Length > 512)
        {
            error = "config payload too long";
            return false;
        }

        return true;
    }
}

public sealed record ProtocolDecodeResult(bool Success, ProtocolPacket? Packet, string Error)
{
    public static ProtocolDecodeResult Ok(ProtocolPacket packet) => new(true, packet, "");
    public static ProtocolDecodeResult Fail(string error) => new(false, null, error);
}
