using System.Text.Json;
using System.Text.Json.Serialization;
using PicoFan.Core.Config;
using PicoFan.Core.Status;

namespace PicoFan.Core.Ipc;

public static class IpcConstants
{
    public const string PipeName = "PicoFanService";
}

public sealed record IpcRequest(string Command, Dictionary<string, string> Args)
{
    public static IpcRequest Create(string command, params (string Key, string Value)[] args)
    {
        return new IpcRequest(command, args.ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase));
    }
}

public sealed record IpcResponse(
    bool Ok,
    string Message,
    ServiceStatusSnapshot? Status = null,
    ConfigValidationResultDto? Validation = null,
    IReadOnlyList<string>? Lines = null)
{
    public static IpcResponse Success(string message, ServiceStatusSnapshot? status = null, IReadOnlyList<string>? lines = null)
    {
        return new IpcResponse(true, message, status, null, lines);
    }

    public static IpcResponse Failure(string message, ConfigValidationResultDto? validation = null)
    {
        return new IpcResponse(false, message, null, validation, null);
    }
}

public sealed record ConfigValidationResultDto(bool IsValid, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public static ConfigValidationResultDto From(ConfigValidationResult result)
    {
        return new ConfigValidationResultDto(result.IsValid, result.Errors, result.Warnings);
    }
}

public static class IpcJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}
