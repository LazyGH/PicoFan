using System.Runtime.InteropServices;
using System.Text;

namespace PicoFan.Nvapi.Native;

internal sealed class NvapiNative : IDisposable
{
    private const int NvapiOk = 0;
    private const int NvapiIncompatibleStructVersion = -9;
    private const uint NvapiMaxPhysicalGpus = 64;
    private const uint NvapiThermalTargetAll = 15;
    private const uint NvapiCoolerIndexFirst = 0;
    private const uint NvapiCoolerPolicyNone = 0;
    private const uint NvapiCoolerPolicyManual = 1;
    private const uint NvapiQueryInitialize = 0x0150e828;
    private const uint NvapiQueryUnload = 0xd22bdd7e;
    private const uint NvapiQueryGetErrorMessage = 0x6c2d048c;
    private const uint NvapiQueryGetInterfaceVersionString = 0x01053fa5;
    private const uint NvapiQueryEnumPhysicalGpus = 0xe5ac921f;
    private const uint NvapiQueryGpuGetFullName = 0xceee8e9f;
    private const uint NvapiQueryGpuGetTachReading = 0x5f608315;
    private const uint NvapiQueryGpuGetThermalSettings = 0xe3640a56;

    // Deprecated/private cooler-control IDs. They are intentionally probed at
    // runtime because the open-source NVAPI headers no longer declare them.
    private const uint NvapiQueryGpuGetCoolerSettings = 0xda141340;
    private const uint NvapiQueryGpuSetCoolerLevels = 0x891fa0ae;

    private readonly IntPtr _library;
    private readonly NvapiUnloadDelegate? _unload;
    private readonly NvapiGetErrorMessageDelegate? _getErrorMessage;
    private readonly NvapiGetInterfaceVersionStringDelegate? _getInterfaceVersionString;
    private readonly NvapiEnumPhysicalGpusDelegate _enumPhysicalGpus;
    private readonly NvapiGpuGetFullNameDelegate? _getFullName;
    private readonly NvapiGpuGetTachReadingDelegate? _getTachReading;
    private readonly NvapiGpuGetThermalSettingsDelegate? _getThermalSettings;
    private readonly NvapiGpuGetCoolerSettingsDelegate? _getCoolerSettings;
    private readonly NvapiGpuSetCoolerLevelsDelegate? _setCoolerLevels;
    private bool _disposed;

    private NvapiNative(
        IntPtr library,
        NvapiUnloadDelegate? unload,
        NvapiGetErrorMessageDelegate? getErrorMessage,
        NvapiGetInterfaceVersionStringDelegate? getInterfaceVersionString,
        NvapiEnumPhysicalGpusDelegate enumPhysicalGpus,
        NvapiGpuGetFullNameDelegate? getFullName,
        NvapiGpuGetTachReadingDelegate? getTachReading,
        NvapiGpuGetThermalSettingsDelegate? getThermalSettings,
        NvapiGpuGetCoolerSettingsDelegate? getCoolerSettings,
        NvapiGpuSetCoolerLevelsDelegate? setCoolerLevels)
    {
        _library = library;
        _unload = unload;
        _getErrorMessage = getErrorMessage;
        _getInterfaceVersionString = getInterfaceVersionString;
        _enumPhysicalGpus = enumPhysicalGpus;
        _getFullName = getFullName;
        _getTachReading = getTachReading;
        _getThermalSettings = getThermalSettings;
        _getCoolerSettings = getCoolerSettings;
        _setCoolerLevels = setCoolerLevels;
    }

    public bool HasCoolerOverride => _getCoolerSettings is not null && _setCoolerLevels is not null;

    public static bool TryCreate(out NvapiNative? client, out string message)
    {
        client = null;
        if (!OperatingSystem.IsWindows())
        {
            message = "NVAPI is only available on Windows.";
            return false;
        }

        var dll = Environment.Is64BitProcess ? "nvapi64.dll" : "nvapi.dll";
        if (!NativeLibrary.TryLoad(dll, out var library))
        {
            message = $"{dll} was not found. Install the NVIDIA display driver.";
            return false;
        }

        try
        {
            var queryPtr = NativeLibrary.GetExport(library, "nvapi_QueryInterface");
            var query = Marshal.GetDelegateForFunctionPointer<NvapiQueryInterfaceDelegate>(queryPtr);

            var initialize = Bind<NvapiInitializeDelegate>(query, NvapiQueryInitialize);
            var unload = BindOptional<NvapiUnloadDelegate>(query, NvapiQueryUnload);
            var getErrorMessage = BindOptional<NvapiGetErrorMessageDelegate>(query, NvapiQueryGetErrorMessage);
            var enumPhysicalGpus = Bind<NvapiEnumPhysicalGpusDelegate>(query, NvapiQueryEnumPhysicalGpus);
            var status = initialize();

            var temporary = new NvapiNative(
                library,
                unload,
                getErrorMessage,
                BindOptional<NvapiGetInterfaceVersionStringDelegate>(query, NvapiQueryGetInterfaceVersionString),
                enumPhysicalGpus,
                BindOptional<NvapiGpuGetFullNameDelegate>(query, NvapiQueryGpuGetFullName),
                BindOptional<NvapiGpuGetTachReadingDelegate>(query, NvapiQueryGpuGetTachReading),
                BindOptional<NvapiGpuGetThermalSettingsDelegate>(query, NvapiQueryGpuGetThermalSettings),
                BindOptional<NvapiGpuGetCoolerSettingsDelegate>(query, NvapiQueryGpuGetCoolerSettings),
                BindOptional<NvapiGpuSetCoolerLevelsDelegate>(query, NvapiQueryGpuSetCoolerLevels));

            if (status != NvapiOk)
            {
                message = $"NvAPI_Initialize failed: {temporary.ErrorMessage(status)}.";
                temporary.Dispose();
                return false;
            }

            client = temporary;
            message = $"Loaded {dll}.";
            return true;
        }
        catch (Exception ex)
        {
            NativeLibrary.Free(library);
            message = $"NVAPI binding failed: {ex.Message}";
            return false;
        }
    }

    public IReadOnlyList<IntPtr> EnumeratePhysicalGpus()
    {
        var handles = new IntPtr[NvapiMaxPhysicalGpus];
        var status = _enumPhysicalGpus(handles, out var count);
        ThrowIfError(status, "NvAPI_EnumPhysicalGPUs");
        return handles.Take((int)Math.Min(count, NvapiMaxPhysicalGpus)).Where(h => h != IntPtr.Zero).ToList();
    }

    public string GetInterfaceVersionString()
    {
        if (_getInterfaceVersionString is null)
        {
            return "unknown NVAPI interface version";
        }

        var buffer = new byte[64];
        var status = _getInterfaceVersionString(buffer);
        return status == NvapiOk ? NullTerminatedAscii(buffer) : ErrorMessage(status);
    }

    public string GetGpuName(IntPtr gpu)
    {
        if (_getFullName is null)
        {
            return "NVIDIA GPU";
        }

        var buffer = new byte[64];
        var status = _getFullName(gpu, buffer);
        return status == NvapiOk ? NullTerminatedAscii(buffer) : $"NVIDIA GPU ({ErrorMessage(status)})";
    }

    public int? GetTachRpm(IntPtr gpu)
    {
        if (_getTachReading is null)
        {
            return null;
        }

        var status = _getTachReading(gpu, out var rpm);
        return status == NvapiOk ? (int)rpm : null;
    }

    public int? GetGpuTemperatureC(IntPtr gpu)
    {
        if (_getThermalSettings is null)
        {
            return null;
        }

        var settings = NvGpuThermalSettings.Create();
        var status = _getThermalSettings(gpu, NvapiThermalTargetAll, ref settings);
        if (status != NvapiOk || settings.Sensor is null)
        {
            return null;
        }

        return settings.Sensor
            .Take((int)Math.Min(settings.Count, 3))
            .Where(sensor => sensor.Target == 1 && sensor.CurrentTemp > -100)
            .Select(sensor => (int?)sensor.CurrentTemp)
            .FirstOrDefault();
    }

    public bool TryGetCoolerSettings(IntPtr gpu, out NvGpuCoolerSettings settings, out string error)
    {
        settings = default;
        error = "";
        if (_getCoolerSettings is null)
        {
            error = "NvAPI_GPU_GetCoolerSettings interface is not exposed by this driver.";
            return false;
        }

        foreach (var version in new uint[] { 3, 2, 1 })
        {
            var candidate = NvGpuCoolerSettings.Create(version);
            var status = _getCoolerSettings(gpu, NvapiCoolerIndexFirst, ref candidate);
            if (status == NvapiOk)
            {
                settings = candidate;
                return true;
            }

            if (status != NvapiIncompatibleStructVersion)
            {
                error = ErrorMessage(status);
                return false;
            }

            error = ErrorMessage(status);
        }

        return false;
    }

    public void SetManualDuty(IntPtr gpu, int dutyPercent)
    {
        if (_setCoolerLevels is null)
        {
            throw new NotSupportedException("NvAPI_GPU_SetCoolerLevels interface is not exposed by this driver.");
        }

        var levels = NvGpuCoolerLevels.Create((uint)Math.Clamp(dutyPercent, 0, 100), NvapiCoolerPolicyManual);
        var status = _setCoolerLevels(gpu, NvapiCoolerIndexFirst, ref levels);
        ThrowIfError(status, "NvAPI_GPU_SetCoolerLevels");
    }

    public void RestoreDefaultPolicy(IntPtr gpu, uint policy)
    {
        if (_setCoolerLevels is null)
        {
            return;
        }

        var levels = NvGpuCoolerLevels.Create(0, policy);
        var status = _setCoolerLevels(gpu, NvapiCoolerIndexFirst, ref levels);
        ThrowIfError(status, "NvAPI_GPU_SetCoolerLevels(default)");
    }

    public string ErrorMessage(int status)
    {
        if (_getErrorMessage is null)
        {
            return $"NVAPI status {status}";
        }

        var buffer = new byte[64];
        var messageStatus = _getErrorMessage(status, buffer);
        return messageStatus == NvapiOk ? NullTerminatedAscii(buffer) : $"NVAPI status {status}";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _unload?.Invoke();
        }
        catch
        {
            // Best effort during service shutdown.
        }

        NativeLibrary.Free(_library);
    }

    private void ThrowIfError(int status, string operation)
    {
        if (status != NvapiOk)
        {
            throw new InvalidOperationException($"{operation} failed: {ErrorMessage(status)}.");
        }
    }

    private static T Bind<T>(NvapiQueryInterfaceDelegate query, uint id)
        where T : Delegate
    {
        var pointer = query(id);
        if (pointer == IntPtr.Zero)
        {
            throw new MissingMethodException($"NVAPI interface 0x{id:X8} is not available.");
        }

        return Marshal.GetDelegateForFunctionPointer<T>(pointer);
    }

    private static T? BindOptional<T>(NvapiQueryInterfaceDelegate query, uint id)
        where T : Delegate
    {
        var pointer = query(id);
        return pointer == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(pointer);
    }

    private static uint MakeVersion<T>(uint version)
    {
        return (uint)Marshal.SizeOf<T>() | (version << 16);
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

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr NvapiQueryInterfaceDelegate(uint interfaceId);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvapiInitializeDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvapiUnloadDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvapiGetErrorMessageDelegate(int status, [Out] byte[] message);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvapiGetInterfaceVersionStringDelegate([Out] byte[] version);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvapiEnumPhysicalGpusDelegate([Out] IntPtr[] gpuHandles, out uint gpuCount);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvapiGpuGetFullNameDelegate(IntPtr gpu, [Out] byte[] name);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvapiGpuGetTachReadingDelegate(IntPtr gpu, out uint rpm);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvapiGpuGetThermalSettingsDelegate(IntPtr gpu, uint sensorIndex, ref NvGpuThermalSettings settings);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvapiGpuGetCoolerSettingsDelegate(IntPtr gpu, uint coolerIndex, ref NvGpuCoolerSettings settings);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvapiGpuSetCoolerLevelsDelegate(IntPtr gpu, uint coolerIndex, ref NvGpuCoolerLevels levels);

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct NvThermalSensor
    {
        public int Controller;
        public int DefaultMinTemp;
        public int DefaultMaxTemp;
        public int CurrentTemp;
        public int Target;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct NvGpuThermalSettings
    {
        public uint Version;
        public uint Count;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
        public NvThermalSensor[] Sensor;

        public static NvGpuThermalSettings Create()
        {
            return new NvGpuThermalSettings
            {
                Version = MakeVersion<NvGpuThermalSettings>(2),
                Sensor = new NvThermalSensor[3]
            };
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct NvGpuCooler
    {
        public uint Type;
        public uint Controller;
        public uint DefaultMinLevel;
        public uint DefaultMaxLevel;
        public uint CurrentMinLevel;
        public uint CurrentMaxLevel;
        public uint CurrentLevel;
        public uint DefaultPolicy;
        public uint CurrentPolicy;
        public uint Target;
        public uint ControlType;
        public uint Active;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct NvGpuCoolerSettings
    {
        public uint Version;
        public uint Count;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 20)]
        public NvGpuCooler[] Cooler;

        public static NvGpuCoolerSettings Create(uint version)
        {
            return new NvGpuCoolerSettings
            {
                Version = MakeVersion<NvGpuCoolerSettings>(version),
                Cooler = new NvGpuCooler[20]
            };
        }

        public uint FirstDefaultPolicy()
        {
            return Cooler is { Length: > 0 } && Cooler[0].DefaultPolicy != NvapiCoolerPolicyNone
                ? Cooler[0].DefaultPolicy
                : NvapiCoolerPolicyNone;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct NvGpuCoolerLevel
    {
        public uint Level;
        public uint Policy;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct NvGpuCoolerLevels
    {
        public uint Version;
        public uint Count;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 20)]
        public NvGpuCoolerLevel[] Levels;

        public static NvGpuCoolerLevels Create(uint level, uint policy)
        {
            var levels = new NvGpuCoolerLevel[20];
            levels[0] = new NvGpuCoolerLevel { Level = level, Policy = policy };
            return new NvGpuCoolerLevels
            {
                Version = MakeVersion<NvGpuCoolerLevels>(1),
                Count = 1,
                Levels = levels
            };
        }
    }
}
