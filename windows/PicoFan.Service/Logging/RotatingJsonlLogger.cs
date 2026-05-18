using System.Text.Json;
using PicoFan.Core.Ipc;

namespace PicoFan.Service.Logging;

public sealed class RotatingJsonlLogger
{
    private readonly string _directory;
    private readonly long _maxBytes;
    private readonly int _retainedFiles;
    private readonly object _sync = new();

    public RotatingJsonlLogger(string directory, int maxFileMb, int retainedFiles)
    {
        _directory = directory;
        _maxBytes = Math.Max(1, maxFileMb) * 1024L * 1024L;
        _retainedFiles = Math.Max(1, retainedFiles);
    }

    public void Write(string eventName, object payload)
    {
        try
        {
            Directory.CreateDirectory(_directory);
            lock (_sync)
            {
                RotateIfNeeded();
                var record = new { ts = DateTimeOffset.Now, eventName, payload };
                File.AppendAllText(CurrentPath(), JsonSerializer.Serialize(record, IpcJson.Options) + Environment.NewLine);
            }
        }
        catch
        {
            // Logging failure must not stop cooling control.
        }
    }

    public IReadOnlyList<string> Recent(int maxLines)
    {
        try
        {
            var path = CurrentPath();
            if (!File.Exists(path))
            {
                return [];
            }

            return File.ReadLines(path).TakeLast(Math.Clamp(maxLines, 1, 500)).ToList();
        }
        catch
        {
            return [];
        }
    }

    private string CurrentPath() => Path.Combine(_directory, "picofan.jsonl");

    private void RotateIfNeeded()
    {
        var path = CurrentPath();
        if (!File.Exists(path) || new FileInfo(path).Length < _maxBytes)
        {
            return;
        }

        for (var i = _retainedFiles - 1; i >= 1; i--)
        {
            var src = Path.Combine(_directory, $"picofan.{i}.jsonl");
            var dst = Path.Combine(_directory, $"picofan.{i + 1}.jsonl");
            if (File.Exists(dst))
            {
                File.Delete(dst);
            }

            if (File.Exists(src))
            {
                File.Move(src, dst);
            }
        }

        var first = Path.Combine(_directory, "picofan.1.jsonl");
        if (File.Exists(first))
        {
            File.Delete(first);
        }

        File.Move(path, first);
    }
}
