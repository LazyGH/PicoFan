using System.IO.Pipes;
using System.Text.Json;
using PicoFan.Core.Ipc;

namespace PicoFan.Tray;

internal sealed class ServiceStatusClient
{
    public async Task<IpcResponse> GetStatusAsync(CancellationToken cancellationToken)
    {
        using var pipe = new NamedPipeClientStream(".", IpcConstants.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(1000, cancellationToken).ConfigureAwait(false);

        await using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, leaveOpen: true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(IpcRequest.Create("status"), IpcJson.Options)).ConfigureAwait(false);

        var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(line))
        {
            throw new IOException("No response from PicoFanService.");
        }

        return JsonSerializer.Deserialize<IpcResponse>(line, IpcJson.Options)
               ?? throw new InvalidDataException("Invalid response from PicoFanService.");
    }
}
