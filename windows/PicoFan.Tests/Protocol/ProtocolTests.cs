using PicoFan.Core.Protocol;

namespace PicoFan.Tests.Protocol;

public sealed class ProtocolTests
{
    [Fact]
    public void EncoderEmitsStableTelemetryLine()
    {
        var line = ProtocolEncoder.EncodeTelemetry(new TelemetryPacket(1042, 123456, 58.2, 63.5, 41.0, 45.0));

        Assert.StartsWith("PC2PICO v=1 kind=telemetry seq=1042 ms=123456 cpu=58.2 gpu=63.5 motherboard=41.0 ram=45.0 crc=", line);
        Assert.True(ProtocolDecoder.Decode(line).Success);
    }

    [Fact]
    public void DecoderRejectsBadCrc()
    {
        var line = ProtocolEncoder.EncodeHeartbeat(1, 2);
        line = line[..^1] + (line[^1] == '0' ? "1" : "0");

        Assert.False(ProtocolDecoder.Decode(line).Success);
    }

    [Fact]
    public void DecoderRejectsMissingRequiredField()
    {
        var prefix = "PC2PICO v=1 kind=heartbeat ms=2";
        var line = $"{prefix} crc={Crc32.ComputeAscii(prefix):X8}";

        Assert.False(ProtocolDecoder.Decode(line).Success);
    }

    [Fact]
    public void DecoderRejectsNonAscii()
    {
        Assert.False(ProtocolDecoder.Decode("PC2PICO v=1 kind=heartbeat seq=1 ms=2 µ crc=00000000").Success);
    }

    [Fact]
    public void DecoderRejectsOverlongLine()
    {
        Assert.False(ProtocolDecoder.Decode(new string('A', ProtocolConstants.MaxConfigLineLength + 1)).Success);
    }

    [Fact]
    public void SequenceTrackerRejectsDuplicate()
    {
        var tracker = new SequenceTracker();

        Assert.True(tracker.Accept(10));
        Assert.False(tracker.Accept(10));
    }

    [Fact]
    public void ConfigChunkPacketValidatesIndexAndCount()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ProtocolEncoder.EncodeConfigChunk(new ConfigChunkPacket(1, "abc", 3, 2, "x")));
        Assert.True(ProtocolDecoder.Decode(ProtocolEncoder.EncodeConfigChunk(new ConfigChunkPacket(1, "abc", 1, 2, "x"))).Success);
    }
}
