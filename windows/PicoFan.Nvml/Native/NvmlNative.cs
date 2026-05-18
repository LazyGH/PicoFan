using System.Runtime.InteropServices;
using System.Text;

namespace PicoFan.Nvml.Native;

internal sealed class NvmlNative : IDisposable
{
    public const string DllPath = @"C:\Windows\System32\nvml.dll";

    private const int NvmlSuccess = 0;
    private const int NvmlErrorUninitialized = 1;
    private const int NvmlErrorNoPermission = 4;
    private const int NvmlErrorAlreadyInitialized = 5;
    private const uint NvmlTemperatureGpu = 0;
    private const uint NvmlFanSpeedInfoV1Version = 0x01000000 | 12u;

    private readonly IntPtr _library;
    private readonly NvmlShutdownDelegate _shutdown;
    private readonly NvmlErrorStringDelegate? _errorString;
    private readonly NvmlSystemGetDriverVersionDelegate? _systemGetDriverVersion;
    private readonly NvmlDeviceGetCountDelegate _deviceGetCount;
    private readonly NvmlDeviceGetHandleByIndexDelegate _deviceGetHandleByIndex;
    private readonly NvmlDeviceGetNameDelegate? _deviceGetName;
    private readonly NvmlDeviceGetNumFansDelegate? _deviceGetNumFans;
    private readonly NvmlDeviceGetFanSpeedV2Delegate? _deviceGetFanSpeedV2;
    private readonly NvmlDeviceGetFanSpeedRpmDelegate? _deviceGetFanSpeedRpm;
    private readonly NvmlDeviceGetTargetFanSpeedDelegate? _deviceGetTargetFanSpeed;
    private readonly NvmlDeviceGetMinMaxFanSpeedDelegate? _deviceGetMinMaxFanSpeed;
    private readonly NvmlDeviceGetTemperatureDelegate? _deviceGetTemperature;
    private readonly NvmlDeviceSetFanSpeedV2Delegate? _deviceSetFanSpeedV2;
    private readonly NvmlDeviceSetDefaultFanSpeedV2Delegate? _deviceSetDefaultFanSpeedV2;
    private bool _disposed;

    private NvmlNative(
        IntPtr library,
        NvmlShutdownDelegate shutdown,
        NvmlErrorStringDelegate? errorString,
        NvmlSystemGetDriverVersionDelegate? systemGetDriverVersion,
        NvmlDeviceGetCountDelegate deviceGetCount,
        NvmlDeviceGetHandleByIndexDelegate deviceGetHandleByIndex,
        NvmlDeviceGetNameDelegate? deviceGetName,
        NvmlDeviceGetNumFansDelegate? deviceGetNumFans,
        NvmlDeviceGetFanSpeedV2Delegate? deviceGetFanSpeedV2,
        NvmlDeviceGetFanSpeedRpmDelegate? deviceGetFanSpeedRpm,
        NvmlDeviceGetTargetFanSpeedDelegate? deviceGetTargetFanSpeed,
        NvmlDeviceGetMinMaxFanSpeedDelegate? deviceGetMinMaxFanSpeed,
        NvmlDeviceGetTemperatureDelegate? deviceGetTemperature,
        NvmlDeviceSetFanSpeedV2Delegate? deviceSetFanSpeedV2,
        NvmlDeviceSetDefaultFanSpeedV2Delegate? deviceSetDefaultFanSpeedV2)
    {
        _library = library;
        _shutdown = shutdown;
        _errorString = errorString;
        _systemGetDriverVersion = systemGetDriverVersion;
        _deviceGetCount = deviceGetCount;
        _deviceGetHandleByIndex = deviceGetHandleByIndex;
        _deviceGetName = deviceGetName;
        _deviceGetNumFans = deviceGetNumFans;
        _deviceGetFanSpeedV2 = deviceGetFanSpeedV2;
        _deviceGetFanSpeedRpm = deviceGetFanSpeedRpm;
        _deviceGetTargetFanSpeed = deviceGetTargetFanSpeed;
        _deviceGetMinMaxFanSpeed = deviceGetMinMaxFanSpeed;
        _deviceGetTemperature = deviceGetTemperature;
        _deviceSetFanSpeedV2 = deviceSetFanSpeedV2;
        _deviceSetDefaultFanSpeedV2 = deviceSetDefaultFanSpeedV2;
    }

    public bool HasFanSetters => _deviceSetFanSpeedV2 is not null && _deviceSetDefaultFanSpeedV2 is not null;

    public static bool TryCreate(out NvmlNative? client, out string message)
    {
        client = null;
        if (!OperatingSystem.IsWindows())
        {
            message = "NVML is only available on Windows.";
            return false;
        }

        if (!File.Exists(DllPath))
        {
            message = $"NVML DLL was not found at {DllPath}. Install or repair the NVIDIA driver.";
            return false;
        }

        IntPtr library = IntPtr.Zero;
        try
        {
            library = NativeLibrary.Load(DllPath);
            var init = Bind<NvmlInitDelegate>(library, "nvmlInit_v2");
            var shutdown = Bind<NvmlShutdownDelegate>(library, "nvmlShutdown");
            var temporary = new NvmlNative(
                library,
                shutdown,
                BindOptional<NvmlErrorStringDelegate>(library, "nvmlErrorString"),
                BindOptional<NvmlSystemGetDriverVersionDelegate>(library, "nvmlSystemGetDriverVersion"),
                Bind<NvmlDeviceGetCountDelegate>(library, "nvmlDeviceGetCount_v2"),
                Bind<NvmlDeviceGetHandleByIndexDelegate>(library, "nvmlDeviceGetHandleByIndex_v2"),
                BindOptional<NvmlDeviceGetNameDelegate>(library, "nvmlDeviceGetName"),
                BindOptional<NvmlDeviceGetNumFansDelegate>(library, "nvmlDeviceGetNumFans"),
                BindOptional<NvmlDeviceGetFanSpeedV2Delegate>(library, "nvmlDeviceGetFanSpeed_v2"),
                BindOptional<NvmlDeviceGetFanSpeedRpmDelegate>(library, "nvmlDeviceGetFanSpeedRPM"),
                BindOptional<NvmlDeviceGetTargetFanSpeedDelegate>(library, "nvmlDeviceGetTargetFanSpeed"),
                BindOptional<NvmlDeviceGetMinMaxFanSpeedDelegate>(library, "nvmlDeviceGetMinMaxFanSpeed"),
                BindOptional<NvmlDeviceGetTemperatureDelegate>(library, "nvmlDeviceGetTemperature"),
                BindOptional<NvmlDeviceSetFanSpeedV2Delegate>(library, "nvmlDeviceSetFanSpeed_v2"),
                BindOptional<NvmlDeviceSetDefaultFanSpeedV2Delegate>(library, "nvmlDeviceSetDefaultFanSpeed_v2"));

            var status = init();
            if (!IsInitSuccess(status))
            {
                message = $"NVML init failed: {temporary.ErrorMessage(status)}";
                temporary.Dispose(freeLibrary: true, callShutdown: false);
                return false;
            }

            client = temporary;
            message = "NVML initialized.";
            return true;
        }
        catch (Exception ex)
        {
            if (library != IntPtr.Zero)
            {
                NativeLibrary.Free(library);
            }

            message = $"NVML binding failed: {ex.Message}";
            return false;
        }
    }

    public string GetDriverVersion()
    {
        ThrowIfDisposed();
        if (_systemGetDriverVersion is null)
        {
            return "unknown";
        }

        var buffer = new byte[96];
        var status = _systemGetDriverVersion(buffer, (uint)buffer.Length);
        return IsSuccess(status) ? NullTerminatedAscii(buffer) : $"unknown ({ErrorMessage(status)})";
    }

    public uint GetDeviceCount()
    {
        ThrowIfDisposed();
        Check(_deviceGetCount(out var count), "nvmlDeviceGetCount_v2");
        return count;
    }

    public bool TryGetDeviceHandle(uint index, out IntPtr device, out string error)
    {
        ThrowIfDisposed();
        var status = _deviceGetHandleByIndex(index, out device);
        if (IsSuccess(status))
        {
            error = "";
            return true;
        }

        error = ErrorMessage(status);
        return false;
    }

    public string GetDeviceName(IntPtr device)
    {
        ThrowIfDisposed();
        if (_deviceGetName is null)
        {
            return "NVIDIA GPU";
        }

        var buffer = new byte[96];
        var status = _deviceGetName(device, buffer, (uint)buffer.Length);
        return IsSuccess(status) ? NullTerminatedAscii(buffer) : $"NVIDIA GPU ({ErrorMessage(status)})";
    }

    public bool TryGetNumFans(IntPtr device, out uint fanCount, out string error)
    {
        ThrowIfDisposed();
        fanCount = 0;
        if (_deviceGetNumFans is null)
        {
            error = "nvmlDeviceGetNumFans is not exported";
            return false;
        }

        var status = _deviceGetNumFans(device, out fanCount);
        if (IsSuccess(status))
        {
            error = "";
            return true;
        }

        error = ErrorMessage(status);
        return false;
    }

    public bool TryGetFanSpeedPercent(IntPtr device, uint fan, out uint speed, out string error)
    {
        ThrowIfDisposed();
        speed = 0;
        if (_deviceGetFanSpeedV2 is null)
        {
            error = "nvmlDeviceGetFanSpeed_v2 is not exported";
            return false;
        }

        var status = _deviceGetFanSpeedV2(device, fan, out speed);
        if (IsSuccess(status))
        {
            error = "";
            return true;
        }

        error = ErrorMessage(status);
        return false;
    }

    public bool TryGetFanSpeedRpm(IntPtr device, uint fan, out uint rpm, out string error)
    {
        ThrowIfDisposed();
        rpm = 0;
        if (_deviceGetFanSpeedRpm is null)
        {
            error = "nvmlDeviceGetFanSpeedRPM is not exported";
            return false;
        }

        var info = new NvmlFanSpeedInfo
        {
            Version = NvmlFanSpeedInfoV1Version,
            Fan = fan,
            Speed = 0
        };
        var status = _deviceGetFanSpeedRpm(device, ref info);
        if (IsSuccess(status))
        {
            rpm = info.Speed;
            error = "";
            return true;
        }

        error = ErrorMessage(status);
        return false;
    }

    public bool TryGetTargetFanSpeed(IntPtr device, uint fan, out uint targetSpeed, out string error)
    {
        ThrowIfDisposed();
        targetSpeed = 0;
        if (_deviceGetTargetFanSpeed is null)
        {
            error = "nvmlDeviceGetTargetFanSpeed is not exported";
            return false;
        }

        var status = _deviceGetTargetFanSpeed(device, fan, out targetSpeed);
        if (IsSuccess(status))
        {
            error = "";
            return true;
        }

        error = ErrorMessage(status);
        return false;
    }

    public bool TryGetMinMaxFanSpeed(IntPtr device, out uint minSpeed, out uint maxSpeed, out string error)
    {
        ThrowIfDisposed();
        minSpeed = 0;
        maxSpeed = 100;
        if (_deviceGetMinMaxFanSpeed is null)
        {
            error = "nvmlDeviceGetMinMaxFanSpeed is not exported";
            return false;
        }

        var status = _deviceGetMinMaxFanSpeed(device, out minSpeed, out maxSpeed);
        if (IsSuccess(status))
        {
            error = "";
            return true;
        }

        error = ErrorMessage(status);
        return false;
    }

    public bool TryGetTemperatureC(IntPtr device, out uint temperatureC, out string error)
    {
        ThrowIfDisposed();
        temperatureC = 0;
        if (_deviceGetTemperature is null)
        {
            error = "nvmlDeviceGetTemperature is not exported";
            return false;
        }

        var status = _deviceGetTemperature(device, NvmlTemperatureGpu, out temperatureC);
        if (IsSuccess(status))
        {
            error = "";
            return true;
        }

        error = ErrorMessage(status);
        return false;
    }

    public void SetFanSpeed(IntPtr device, uint fan, uint speed)
    {
        ThrowIfDisposed();
        if (_deviceSetFanSpeedV2 is null)
        {
            throw new NotSupportedException("nvmlDeviceSetFanSpeed_v2 is not exported by this NVIDIA driver.");
        }

        Check(_deviceSetFanSpeedV2(device, fan, speed), $"nvmlDeviceSetFanSpeed_v2 fan {fan} speed {speed}%");
    }

    public void SetDefaultFanSpeed(IntPtr device, uint fan)
    {
        ThrowIfDisposed();
        if (_deviceSetDefaultFanSpeedV2 is null)
        {
            throw new NotSupportedException("nvmlDeviceSetDefaultFanSpeed_v2 is not exported by this NVIDIA driver.");
        }

        Check(_deviceSetDefaultFanSpeedV2(device, fan), $"nvmlDeviceSetDefaultFanSpeed_v2 fan {fan}");
    }

    public void Dispose()
    {
        Dispose(freeLibrary: true, callShutdown: true);
        GC.SuppressFinalize(this);
    }

    private void Dispose(bool freeLibrary, bool callShutdown)
    {
        if (_disposed)
        {
            return;
        }

        if (callShutdown)
        {
            try
            {
                _shutdown();
            }
            catch
            {
                // Best effort during process shutdown.
            }
        }

        if (freeLibrary && _library != IntPtr.Zero)
        {
            NativeLibrary.Free(_library);
        }

        _disposed = true;
    }

    private void Check(int status, string operation)
    {
        if (IsSuccess(status))
        {
            return;
        }

        var message = ErrorMessage(status);
        if (status == NvmlErrorNoPermission)
        {
            throw new UnauthorizedAccessException($"{operation} failed: {message}. Run PicoFanService elevated/as LocalSystem or from an elevated shell.");
        }

        throw new NvmlException($"{operation} failed: {message}", status);
    }

    private string ErrorMessage(int status)
    {
        if (_errorString is null)
        {
            return status == NvmlErrorUninitialized ? "NVML is uninitialized" : $"NVML status {status}";
        }

        var pointer = _errorString(status);
        var message = pointer == IntPtr.Zero ? null : Marshal.PtrToStringAnsi(pointer);
        return string.IsNullOrWhiteSpace(message) ? $"NVML status {status}" : message;
    }

    private static bool IsSuccess(int status)
    {
        return status == NvmlSuccess;
    }

    private static bool IsInitSuccess(int status)
    {
        return status is NvmlSuccess or NvmlErrorAlreadyInitialized;
    }

    private static T Bind<T>(IntPtr library, string name)
        where T : Delegate
    {
        if (!NativeLibrary.TryGetExport(library, name, out var pointer) || pointer == IntPtr.Zero)
        {
            throw new MissingMethodException($"Required NVML export '{name}' was not found.");
        }

        return Marshal.GetDelegateForFunctionPointer<T>(pointer);
    }

    private static T? BindOptional<T>(IntPtr library, string name)
        where T : Delegate
    {
        return NativeLibrary.TryGetExport(library, name, out var pointer) && pointer != IntPtr.Zero
            ? Marshal.GetDelegateForFunctionPointer<T>(pointer)
            : null;
    }

    private static string NullTerminatedAscii(byte[] buffer)
    {
        var length = Array.IndexOf(buffer, (byte)0);
        if (length < 0)
        {
            length = buffer.Length;
        }

        return Encoding.ASCII.GetString(buffer, 0, length).Trim();
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlInitDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlShutdownDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr NvmlErrorStringDelegate(int status);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlSystemGetDriverVersionDelegate([Out] byte[] version, uint length);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetCountDelegate(out uint deviceCount);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetHandleByIndexDelegate(uint index, out IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetNameDelegate(IntPtr device, [Out] byte[] name, uint length);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetNumFansDelegate(IntPtr device, out uint numFans);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetFanSpeedV2Delegate(IntPtr device, uint fan, out uint speed);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetFanSpeedRpmDelegate(IntPtr device, ref NvmlFanSpeedInfo fanSpeed);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetTargetFanSpeedDelegate(IntPtr device, uint fan, out uint targetSpeed);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetMinMaxFanSpeedDelegate(IntPtr device, out uint minSpeed, out uint maxSpeed);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetTemperatureDelegate(IntPtr device, uint sensorType, out uint temp);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceSetFanSpeedV2Delegate(IntPtr device, uint fan, uint speed);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceSetDefaultFanSpeedV2Delegate(IntPtr device, uint fan);

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlFanSpeedInfo
    {
        public uint Version;
        public uint Fan;
        public uint Speed;
    }
}

internal sealed class NvmlException : Exception
{
    public NvmlException(string message, int status)
        : base(message)
    {
        Status = status;
    }

    public int Status { get; }
}
