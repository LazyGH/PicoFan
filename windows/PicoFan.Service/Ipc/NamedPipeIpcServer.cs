using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PicoFan.Core.Config;
using PicoFan.Core.Ipc;
using PicoFan.Service.Gpu;
using PicoFan.Service.Logging;
using PicoFan.Service.Serial;
using PicoFan.Service.Services;

namespace PicoFan.Service.Ipc;

public sealed class NamedPipeIpcServer : BackgroundService
{
    private readonly StatusStore _statusStore;
    private readonly ConfigStore _configStore;
    private readonly SerialConnectionManager _serialManager;
    private readonly GpuFanControlService _gpuService;
    private readonly RotatingJsonlLogger _jsonlLogger;
    private readonly ILogger<NamedPipeIpcServer> _logger;

    public NamedPipeIpcServer(
        StatusStore statusStore,
        ConfigStore configStore,
        SerialConnectionManager serialManager,
        GpuFanControlService gpuService,
        RotatingJsonlLogger jsonlLogger,
        ILogger<NamedPipeIpcServer> logger)
    {
        _statusStore = statusStore;
        _configStore = configStore;
        _serialManager = serialManager;
        _gpuService = gpuService;
        _jsonlLogger = jsonlLogger;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await using var pipe = new NamedPipeServerStream(
                IpcConstants.PipeName,
                PipeDirection.InOut,
                16,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);

            await pipe.WaitForConnectionAsync(stoppingToken).ConfigureAwait(false);
            await HandleClientAsync(pipe, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
    {
        try
        {
            using var reader = new StreamReader(pipe, leaveOpen: true);
            await using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
            var text = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            var request = JsonSerializer.Deserialize<IpcRequest>(text, IpcJson.Options);
            var callerIsAdmin = IsPipeClientAdministrator(pipe);
            var response = request is null ? IpcResponse.Failure("invalid request") : await DispatchAsync(request, callerIsAdmin, cancellationToken).ConfigureAwait(false);
            await writer.WriteLineAsync(JsonSerializer.Serialize(response, IpcJson.Options)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "IPC request failed.");
        }
    }

    private async Task<IpcResponse> DispatchAsync(IpcRequest request, bool callerIsAdmin, CancellationToken cancellationToken)
    {
        return request.Command.ToLowerInvariant() switch
        {
            "status" => IpcResponse.Success("ok", _statusStore.Current),
            "sensors" => IpcResponse.Success("ok", _statusStore.Current, _statusStore.Current.Sensors.Select(s => $"{s.Role}: {Value(s.TemperatureC)} {s.Status} ({s.Binding})").ToList()),
            "fans" => IpcResponse.Success("ok", _statusStore.Current, _statusStore.Current.Fans.Select(f => $"{f.Name}: {f.DutyPercent}% source={f.Source} rpm={f.RpmStatus}").ToList()),
            "pico.status" => IpcResponse.Success("ok", _statusStore.Current),
            "pico.reconnect" => RequireAdmin(callerIsAdmin, () =>
            {
                _serialManager.RequestReconnect();
                return IpcResponse.Success("reconnect requested", _statusStore.Current);
            }),
            "logs.recent" => IpcResponse.Success("ok", _statusStore.Current, _jsonlLogger.Recent(GetInt(request, "count", 50))),
            "config.apply" => await ApplyConfigAsync(request, callerIsAdmin, cancellationToken).ConfigureAwait(false),
            "gpu.status" => IpcResponse.Success("ok", _statusStore.Current),
            "gpu.release" => await RequireAdminAsync(callerIsAdmin, async () =>
            {
                await _gpuService.ReleaseAsync(cancellationToken).ConfigureAwait(false);
                return IpcResponse.Success("gpu fan released", _statusStore.Current);
            }).ConfigureAwait(false),
            "gpu.test" => await RequireAdminAsync(callerIsAdmin, async () =>
            {
                await _gpuService.TestAsync(GetInt(request, "duty", 40), TimeSpan.FromSeconds(GetInt(request, "seconds", 10)), cancellationToken).ConfigureAwait(false);
                return IpcResponse.Success("gpu fan test completed", _statusStore.Current);
            }).ConfigureAwait(false),
            _ => IpcResponse.Failure($"unknown command '{request.Command}'")
        };
    }

    private async Task<IpcResponse> ApplyConfigAsync(IpcRequest request, bool callerIsAdmin, CancellationToken cancellationToken)
    {
        if (!callerIsAdmin)
        {
            return IpcResponse.Failure("administrator privileges are required.");
        }

        if (!request.Args.TryGetValue("path", out var path) || string.IsNullOrWhiteSpace(path))
        {
            return IpcResponse.Failure("config path is required.");
        }

        var config = await ConfigLoader.LoadFileAsync(path, cancellationToken).ConfigureAwait(false);
        var validation = _configStore.Apply(config);
        if (!validation.IsValid)
        {
            return IpcResponse.Failure("config rejected", ConfigValidationResultDto.From(validation));
        }

        _statusStore.Update(s => s with { ActiveConfigId = config.ConfigId });
        _serialManager.QueueConfig(config);
        return new IpcResponse(true, "config accepted", _statusStore.Current, ConfigValidationResultDto.From(validation));
    }

    private static IpcResponse RequireAdmin(bool callerIsAdmin, Func<IpcResponse> action)
    {
        return callerIsAdmin ? action() : IpcResponse.Failure("administrator privileges are required.");
    }

    private static async Task<IpcResponse> RequireAdminAsync(bool callerIsAdmin, Func<Task<IpcResponse>> action)
    {
        return callerIsAdmin ? await action().ConfigureAwait(false) : IpcResponse.Failure("administrator privileges are required.");
    }

    private static bool IsPipeClientAdministrator(NamedPipeServerStream pipe)
    {
        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        var isAdmin = false;
        try
        {
            pipe.RunAsClient(() =>
            {
                using var identity = WindowsIdentity.GetCurrent();
                var principal = new WindowsPrincipal(identity);
                isAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator);
            });
        }
        catch
        {
            isAdmin = false;
        }

        return isAdmin;
    }

    private static string Value(double? value) => value.HasValue ? $"{value.Value:0.0}C" : "unknown";

    private static int GetInt(IpcRequest request, string key, int fallback)
    {
        return request.Args.TryGetValue(key, out var text) && int.TryParse(text, out var value) ? value : fallback;
    }
}
