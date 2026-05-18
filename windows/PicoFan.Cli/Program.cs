using System.IO.Pipes;
using System.Text.Json;
using PicoFan.Core.Config;
using PicoFan.Core.Ipc;

if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
{
    PrintHelp();
    return 0;
}

try
{
    return await DispatchAsync(args);
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static async Task<int> DispatchAsync(string[] args)
{
    return args[0].ToLowerInvariant() switch
    {
        "status" => await SendAndPrintAsync(IpcRequest.Create("status")),
        "sensors" => await SendAndPrintAsync(IpcRequest.Create("sensors")),
        "fans" => await SendAndPrintAsync(IpcRequest.Create("fans")),
        "pico" => await PicoAsync(args),
        "gpu" => await GpuAsync(args),
        "logs" => await SendAndPrintAsync(IpcRequest.Create("logs.recent", ("count", "50"))),
        "config" => await ConfigAsync(args),
        var command => Unknown(command)
    };
}

static async Task<int> ConfigAsync(string[] args)
{
    if (args.Length < 3)
    {
        Console.Error.WriteLine("Usage: pico-coolctl config validate|apply <path>");
        return 2;
    }

    var action = args[1].ToLowerInvariant();
    var path = args[2];
    var config = await ConfigLoader.LoadFileAsync(path);
    var result = ConfigValidator.Validate(config);

    if (action == "validate")
    {
        PrintValidation(result.IsValid, result.Errors, result.Warnings);
        return result.IsValid ? 0 : 1;
    }

    if (action == "apply")
    {
        if (!result.IsValid)
        {
            PrintValidation(false, result.Errors, result.Warnings);
            return 1;
        }

        return await SendAndPrintAsync(IpcRequest.Create("config.apply", ("path", Path.GetFullPath(path))));
    }

    Console.Error.WriteLine("Usage: pico-coolctl config validate|apply <path>");
    return 2;
}

static async Task<int> PicoAsync(string[] args)
{
    if (args.Length < 2)
    {
        Console.Error.WriteLine("Usage: pico-coolctl pico status|reconnect");
        return 2;
    }

    return args[1].ToLowerInvariant() switch
    {
        "status" => await SendAndPrintAsync(IpcRequest.Create("pico.status")),
        "reconnect" => await SendAndPrintAsync(IpcRequest.Create("pico.reconnect")),
        _ => 2
    };
}

static async Task<int> GpuAsync(string[] args)
{
    if (args.Length < 2)
    {
        Console.Error.WriteLine("Usage: pico-coolctl gpu status|test|release");
        return 2;
    }

    return args[1].ToLowerInvariant() switch
    {
        "status" => await SendAndPrintAsync(IpcRequest.Create("gpu.status")),
        "release" => await SendAndPrintAsync(IpcRequest.Create("gpu.release")),
        "test" => await SendAndPrintAsync(IpcRequest.Create(
            "gpu.test",
            ("duty", FindOption(args, "--duty", "40")),
            ("seconds", FindOption(args, "--seconds", "10")))),
        _ => 2
    };
}

static async Task<int> SendAndPrintAsync(IpcRequest request)
{
    try
    {
        using var pipe = new NamedPipeClientStream(".", IpcConstants.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await pipe.ConnectAsync(cts.Token);
        await using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, leaveOpen: true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(request, IpcJson.Options));
        var line = await reader.ReadLineAsync(cts.Token);
        if (line is null)
        {
            Console.Error.WriteLine("No response from PicoFan service.");
            return 1;
        }

        var response = JsonSerializer.Deserialize<IpcResponse>(line, IpcJson.Options);
        if (response is null)
        {
            Console.Error.WriteLine("Invalid response from PicoFan service.");
            return 1;
        }

        PrintResponse(response);
        return response.Ok ? 0 : 1;
    }
    catch (TimeoutException)
    {
        Console.Error.WriteLine("PicoFan service is unavailable.");
        return 1;
    }
    catch (IOException)
    {
        Console.Error.WriteLine("PicoFan service is unavailable.");
        return 1;
    }
}

static void PrintResponse(IpcResponse response)
{
    Console.WriteLine(response.Message);
    if (response.Validation is not null)
    {
        PrintValidation(response.Validation.IsValid, response.Validation.Errors, response.Validation.Warnings);
    }

    if (response.Lines is not null)
    {
        foreach (var line in response.Lines)
        {
            Console.WriteLine(line);
        }
    }
    else if (response.Status is not null)
    {
        Console.WriteLine(JsonSerializer.Serialize(response.Status, IpcJson.Options));
    }
}

static void PrintValidation(bool valid, IReadOnlyList<string> errors, IReadOnlyList<string> warnings)
{
    Console.WriteLine(valid ? "Config is valid." : "Config is invalid.");
    foreach (var warning in warnings)
    {
        Console.WriteLine($"warning: {warning}");
    }

    foreach (var error in errors)
    {
        Console.Error.WriteLine($"error: {error}");
    }
}

static string FindOption(string[] args, string name, string fallback)
{
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
        {
            return args[i + 1];
        }
    }

    return fallback;
}

static int Unknown(string command)
{
    Console.Error.WriteLine($"Unknown command '{command}'.");
    PrintHelp();
    return 2;
}

static void PrintHelp()
{
    Console.WriteLine("pico-coolctl status");
    Console.WriteLine("pico-coolctl sensors list");
    Console.WriteLine("pico-coolctl fans");
    Console.WriteLine("pico-coolctl config validate <path>");
    Console.WriteLine("pico-coolctl config apply <path>");
    Console.WriteLine("pico-coolctl pico status|reconnect");
    Console.WriteLine("pico-coolctl gpu status|test --duty 40 --seconds 10|release");
    Console.WriteLine("pico-coolctl logs recent");
}
