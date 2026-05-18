using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PicoFan.Core.Config;
using PicoFan.Nvapi;
using PicoFan.Service.Gpu;
using PicoFan.Service.Ipc;
using PicoFan.Service.Logging;
using PicoFan.Service.Sensors;
using PicoFan.Service.Serial;
using PicoFan.Service.Services;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options => options.ServiceName = "PicoFanService");
builder.Logging.AddEventLog(settings => settings.SourceName = "PicoFanService");

var configPath = GetArg(args, "--config") ?? Environment.GetEnvironmentVariable("PICOFAN_CONFIG");
CoolingConfig config;
if (!string.IsNullOrWhiteSpace(configPath) && File.Exists(configPath))
{
    config = await ConfigLoader.LoadFileAsync(configPath);
}
else
{
    config = ConfigDefaults.Create();
    config.ConfigId = "compiled-default";
}

var validation = ConfigValidator.Validate(config);
if (!validation.IsValid)
{
    foreach (var error in validation.Errors)
    {
        Console.Error.WriteLine(error);
    }

    return 2;
}

builder.Services.AddSingleton(config);
builder.Services.AddSingleton(new ConfigStore(config));
builder.Services.AddSingleton<StatusStore>();
builder.Services.AddSingleton<ISerialPortFactory, SystemSerialPortFactory>();
builder.Services.AddSingleton<SerialConnectionManager>();
builder.Services.AddSingleton<INvidiaGpuFanController, NvapiGpuFanController>();
builder.Services.AddSingleton<GpuFanControlService>();
builder.Services.AddSingleton<ISensorProvider>(_ => new LibreHardwareSensorProvider(config));
builder.Services.AddSingleton(new RotatingJsonlLogger(config.Paths.LogDir, config.Logging.JsonlMaxFileMb, config.Logging.JsonlRetainedFiles));
builder.Services.AddHostedService<CoolingControlWorker>();
builder.Services.AddHostedService<NamedPipeIpcServer>();

var host = builder.Build();
await host.RunAsync();
return 0;

static string? GetArg(string[] args, string name)
{
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
        {
            return args[i + 1];
        }
    }

    return null;
}
