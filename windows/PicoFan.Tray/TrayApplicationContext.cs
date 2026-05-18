using System.Drawing.Drawing2D;
using PicoFan.Core.Config;
using PicoFan.Core.Status;
using Timer = System.Windows.Forms.Timer;

namespace PicoFan.Tray;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private const string DefaultConfigPath = @"C:\ProgramData\PicoFan\config.toml";

    private readonly ServiceStatusClient _client = new();
    private readonly NotifyIcon _notifyIcon;
    private readonly Timer _timer;
    private readonly Dictionary<string, DateTimeOffset> _lastNotificationAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<DateTimeOffset> _recentServiceStarts = new();
    private readonly string _configPath;
    private CoolingConfig _config;
    private int _serviceUnavailablePolls;
    private DateTimeOffset? _lastServiceStartedAt;
    private TraySeverity _lastSeverity = TraySeverity.Unknown;
    private string _lastSummary = "Starting PicoFan monitor...";
    private ServiceStatusSnapshot? _lastStatus;

    public TrayApplicationContext(string[] args)
    {
        _configPath = FindArg(args, "--config") ?? Environment.GetEnvironmentVariable("PICOFAN_CONFIG") ?? DefaultConfigPath;
        _config = LoadConfig();
        _notifyIcon = new NotifyIcon
        {
            Text = "PicoFan: starting",
            Icon = TrayIconFactory.Create(TraySeverity.Unknown),
            Visible = true,
            ContextMenuStrip = BuildMenu()
        };

        _notifyIcon.DoubleClick += (_, _) => ShowStatus();

        _timer = new Timer { Interval = Math.Max(1000, _config.Notifications.PollMs) };
        _timer.Tick += async (_, _) => await PollOnceAsync().ConfigureAwait(true);
        _timer.Start();
        _ = PollOnceAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }

        base.Dispose(disposing);
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Status", null, (_, _) => ShowStatus());
        menu.Items.Add("Reload Config", null, (_, _) =>
        {
            _config = LoadConfig();
            _timer.Interval = Math.Max(1000, _config.Notifications.PollMs);
            ShowInfo("PicoFan Monitor", $"Reloaded notification config from {_configPath}.");
        });
        menu.Items.Add("Open Config Folder", null, (_, _) => OpenFolder(Path.GetDirectoryName(_configPath)));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        return menu;
    }

    private async Task PollOnceAsync()
    {
        try
        {
            var response = await _client.GetStatusAsync(CancellationToken.None).ConfigureAwait(true);
            if (!response.Ok || response.Status is null)
            {
                MarkServiceUnavailable(response.Message);
                return;
            }

            _serviceUnavailablePolls = 0;
            _lastStatus = response.Status;
            TrackServiceStart(response.Status.StartedAt);

            var evaluation = TrayStatusEvaluator.Evaluate(response.Status, _config.Notifications, IsRestartingRepeatedly());
            UpdateIcon(evaluation);
            NotifyIssues(evaluation);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException or InvalidDataException)
        {
            MarkServiceUnavailable(ex.Message);
        }
    }

    private void MarkServiceUnavailable(string message)
    {
        _serviceUnavailablePolls++;
        var notify = _config.Notifications.Enabled &&
                     _config.Notifications.ServiceStopped &&
                     _serviceUnavailablePolls >= _config.Notifications.ServiceUnavailableConsecutivePolls;

        var issue = notify
            ? new TrayIssue("service_unavailable", "PicoFan service unavailable", $"PicoFanService did not respond: {message}", TraySeverity.Critical)
            : null;
        var evaluation = new TrayEvaluation(
            _serviceUnavailablePolls > 0 ? TraySeverity.Critical : TraySeverity.Unknown,
            issue is null ? "PicoFan service unavailable" : issue.Title,
            issue is null ? [] : [issue]);

        UpdateIcon(evaluation);
        if (issue is not null)
        {
            NotifyIssues(evaluation);
        }
    }

    private void TrackServiceStart(DateTimeOffset startedAt)
    {
        if (_lastServiceStartedAt.HasValue && _lastServiceStartedAt.Value != startedAt)
        {
            _recentServiceStarts.Enqueue(startedAt);
        }
        else if (!_lastServiceStartedAt.HasValue)
        {
            _recentServiceStarts.Enqueue(startedAt);
        }

        _lastServiceStartedAt = startedAt;
        var cutoff = DateTimeOffset.Now.AddMinutes(-10);
        while (_recentServiceStarts.Count > 0 && _recentServiceStarts.Peek() < cutoff)
        {
            _recentServiceStarts.Dequeue();
        }
    }

    private bool IsRestartingRepeatedly() => _recentServiceStarts.Count >= 3;

    private void UpdateIcon(TrayEvaluation evaluation)
    {
        if (_lastSeverity != evaluation.Severity)
        {
            var oldIcon = _notifyIcon.Icon;
            _notifyIcon.Icon = TrayIconFactory.Create(evaluation.Severity);
            oldIcon?.Dispose();
            _lastSeverity = evaluation.Severity;
        }

        _lastSummary = evaluation.Summary;
        _notifyIcon.Text = evaluation.Summary.Length > 63 ? evaluation.Summary[..63] : evaluation.Summary;
    }

    private void NotifyIssues(TrayEvaluation evaluation)
    {
        if (!_config.Notifications.Enabled)
        {
            return;
        }

        foreach (var issue in evaluation.Issues)
        {
            if (!ShouldNotify(issue.Key))
            {
                continue;
            }

            _notifyIcon.ShowBalloonTip(10000, issue.Title, issue.Message, issue.Severity == TraySeverity.Critical ? ToolTipIcon.Error : ToolTipIcon.Warning);
            _lastNotificationAt[issue.Key] = DateTimeOffset.Now;
        }
    }

    private bool ShouldNotify(string key)
    {
        if (!_lastNotificationAt.TryGetValue(key, out var last))
        {
            return true;
        }

        return DateTimeOffset.Now - last >= TimeSpan.FromSeconds(_config.Notifications.MinRepeatSeconds);
    }

    private CoolingConfig LoadConfig()
    {
        if (!File.Exists(_configPath))
        {
            return ConfigDefaults.Create();
        }

        try
        {
            return ConfigLoader.LoadFileAsync(_configPath).GetAwaiter().GetResult();
        }
        catch
        {
            return ConfigDefaults.Create();
        }
    }

    private void ShowStatus()
    {
        var statusText = _lastStatus is null
            ? _lastSummary
            : string.Join(Environment.NewLine,
                $"Service: {_lastStatus.Health} since {_lastStatus.StartedAt:yyyy-MM-dd HH:mm:ss}",
                $"Config: {_lastStatus.ActiveConfigId}",
                $"Pico: {_lastStatus.Pico.ConnectionState}, state={_lastStatus.Pico.FirmwareState}, config={_lastStatus.Pico.ConfigId}",
                $"Fans: {string.Join(", ", _lastStatus.Fans.Select(f => $"{f.Name}={f.DutyPercent}%"))}",
                $"GPU: {_lastStatus.Gpu.State}, duty={(_lastStatus.Gpu.DutyPercent?.ToString() ?? "n/a")}, {_lastStatus.Gpu.Message}",
                $"Warnings: {(_lastStatus.Warnings.Count == 0 ? "none" : string.Join("; ", _lastStatus.Warnings))}");

        MessageBox.Show(statusText, "PicoFan Status", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static string? FindArg(string[] args, string name)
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

    private static void OpenFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }
        catch
        {
            // Shell open is convenience only.
        }
    }

    private void ShowInfo(string title, string text)
    {
        _notifyIcon.ShowBalloonTip(5000, title, text, ToolTipIcon.Info);
    }
}

internal enum TraySeverity
{
    Unknown,
    Ok,
    Warning,
    Critical
}

internal sealed record TrayIssue(string Key, string Title, string Message, TraySeverity Severity);

internal sealed record TrayEvaluation(TraySeverity Severity, string Summary, IReadOnlyList<TrayIssue> Issues);

internal static class TrayStatusEvaluator
{
    public static TrayEvaluation Evaluate(ServiceStatusSnapshot status, NotificationConfig config, bool restartingRepeatedly)
    {
        var issues = new List<TrayIssue>();

        if (config.ServiceRestartingRepeatedly && restartingRepeatedly)
        {
            issues.Add(new TrayIssue("service_restarting", "PicoFan service restarting repeatedly", "PicoFanService has restarted at least three times in the last 10 minutes.", TraySeverity.Critical));
        }

        if (config.ServiceStopped && status.Health is ServiceHealth.Failed or ServiceHealth.Stopped)
        {
            issues.Add(new TrayIssue("service_health", "PicoFan service unhealthy", $"Service health is {status.Health}.", TraySeverity.Critical));
        }

        if (config.PicoDisconnected && status.Pico.ConnectionState is SerialConnectionState.Disconnected or SerialConnectionState.Faulted or SerialConnectionState.NotConfigured)
        {
            issues.Add(new TrayIssue("pico_disconnected", "Pico disconnected", $"Pico connection state is {status.Pico.ConnectionState}.", TraySeverity.Warning));
        }

        var firmwareState = status.Pico.FirmwareState.Replace("-", "_", StringComparison.OrdinalIgnoreCase);
        if (config.PicoTimeout && firmwareState.Contains("timeout", StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new TrayIssue("pico_timeout", "Pico timeout fallback", "Pico reports USB/telemetry timeout fallback.", TraySeverity.Critical));
        }

        if (config.PicoSensorFailure && firmwareState.Contains("sensor_failure", StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new TrayIssue("pico_sensor_failure", "Pico sensor-failure fallback", "Pico reports sensor-failure fallback.", TraySeverity.Critical));
        }

        if (config.PicoOvertemp && firmwareState.Contains("overtemp", StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new TrayIssue("pico_overtemp", "Pico over-temperature fallback", "Pico reports over-temperature fallback.", TraySeverity.Critical));
        }

        if (config.SensorFailure && status.Sensors.Any(s => s.Required && !s.Available))
        {
            var failed = string.Join(", ", status.Sensors.Where(s => s.Required && !s.Available).Select(s => s.Role));
            issues.Add(new TrayIssue("sensor_failure", "Required sensor unavailable", $"Required sensor unavailable: {failed}.", TraySeverity.Critical));
        }

        if (config.GpuFailed && status.Gpu.State == GpuFanModuleState.Failed)
        {
            issues.Add(new TrayIssue("gpu_failed", "GPU fan module failed", status.Gpu.Message, TraySeverity.Warning));
        }

        if (issues.Count == 0)
        {
            return new TrayEvaluation(TraySeverity.Ok, "PicoFan normal", []);
        }

        var severity = issues.Any(i => i.Severity == TraySeverity.Critical) ? TraySeverity.Critical : TraySeverity.Warning;
        return new TrayEvaluation(severity, issues[0].Title, issues);
    }
}

internal static class TrayIconFactory
{
    public static Icon Create(TraySeverity severity)
    {
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Color.Transparent);

        var color = severity switch
        {
            TraySeverity.Ok => Color.FromArgb(46, 160, 67),
            TraySeverity.Warning => Color.FromArgb(210, 135, 20),
            TraySeverity.Critical => Color.FromArgb(210, 45, 45),
            _ => Color.FromArgb(110, 118, 129)
        };

        using var outer = new SolidBrush(Color.FromArgb(38, 38, 38));
        using var inner = new SolidBrush(color);
        graphics.FillEllipse(outer, 1, 1, 30, 30);
        graphics.FillEllipse(inner, 5, 5, 22, 22);

        if (severity == TraySeverity.Critical)
        {
            using var pen = new Pen(Color.White, 3);
            graphics.DrawLine(pen, 11, 11, 21, 21);
            graphics.DrawLine(pen, 21, 11, 11, 21);
        }
        else if (severity == TraySeverity.Warning)
        {
            using var pen = new Pen(Color.White, 3);
            graphics.DrawLine(pen, 16, 9, 16, 18);
            graphics.DrawLine(pen, 16, 22, 16, 23);
        }

        return Icon.FromHandle(bitmap.GetHicon());
    }
}
