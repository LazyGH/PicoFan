using PicoFan.Core.Config;

namespace PicoFan.Tests.Config;

public sealed class ConfigLoaderTests
{
    [Fact]
    public async Task LoadsExampleConfig()
    {
        var config = await ConfigLoader.LoadFileAsync(Path.Combine("..", "..", "..", "..", "..", "config", "config.example.toml"));

        Assert.True(ConfigValidator.Validate(config).IsValid);
        Assert.Equal(1000, config.ServiceTiming.TelemetrySendMs);
        Assert.Equal("max(cpu, motherboard)", config.Fan.Cpu.Source);
    }

    [Fact]
    public void AcceptsCustomAbsoluteLogDir()
    {
        var config = ConfigDefaults.Create();
        config.Paths.LogDir = @"D:\Logs\PicoFan";

        Assert.True(ConfigValidator.Validate(config).IsValid);
    }
}
