using PicoFan.Core.FanControl;
using PicoFan.Core.Protocol;
using PicoFan.Service.Serial;

namespace PicoFan.Tests.Service;

public sealed class PicoProtocolClientTests
{
    [Fact]
    public void CreatesTelemetryLine()
    {
        var client = new PicoProtocolClient();
        var line = client.CreateTelemetry(new TemperatureSnapshot(55, 60, 40, null, DateTimeOffset.Now));

        Assert.True(ProtocolDecoder.Decode(line).Success);
    }

    [Fact]
    public void HandlesAckAndRejectsDuplicate()
    {
        var client = new PicoProtocolClient();
        var ack = ProtocolEncoder.EncodeAck(new AckPacket(3, true, 0));

        Assert.True(client.DecodeIncoming(ack).Success);
        Assert.False(client.DecodeIncoming(ack).Success);
    }
}
