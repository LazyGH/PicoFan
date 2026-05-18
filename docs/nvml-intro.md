## Method: NVML, fixed fan-speed API

NVIDIA Management Library (NVML) is a C API included with NVIDIA drivers. NVIDIA documents it as a monitoring and management library available on Linux and Windows, and as the underlying library used by `nvidia-smi`.

Relevant calls:

| Purpose                          | NVML call                                                    |
| -------------------------------- | ------------------------------------------------------------ |
| Initialize/shutdown              | `nvmlInit_v2`, `nvmlShutdown`                                |
| Enumerate GPUs                   | `nvmlDeviceGetCount_v2`, `nvmlDeviceGetHandleByIndex_v2`     |
| Count fans                       | `nvmlDeviceGetNumFans`                                       |
| Read fan percent                 | `nvmlDeviceGetFanSpeed_v2`                                   |
| Read fan RPM                     | `nvmlDeviceGetFanSpeedRPM`                                   |
| Read target fan speed            | `nvmlDeviceGetTargetFanSpeed`                                |
| Read min/max user speed          | `nvmlDeviceGetMinMaxFanSpeed`                                |
| Read temperature                 | `nvmlDeviceGetTemperatureV` or older `nvmlDeviceGetTemperature` |
| Set fan policy                   | `nvmlDeviceSetFanControlPolicy`                              |
| Set fixed fan speed              | `nvmlDeviceSetFanSpeed_v2`                                   |
| Restore default fan speed/policy | `nvmlDeviceSetDefaultFanSpeed_v2`                            |

Important behavior:

- `nvmlDeviceSetFanSpeed_v2(device, fan, speed)` takes a fan index and a target percentage from `0` to `100`.
- NVIDIA explicitly warns that this changes fan control to manual. Your program must monitor temperature and adjust the speed; too-low speed can damage the GPU.
- `nvmlDeviceSetFanControlPolicy` requires a privileged user.
- The set APIs are documented for CUDA-capable discrete products with fans, Maxwell or newer.
- `nvmlDeviceGetNumFans` can discover how many fans the device exposes through NVML.
- `nvmlDeviceGetFanSpeed_v2` reports the intended operating speed, not necessarily proof that the physical fan is spinning correctly.

### .NET implementation shape

Use C# P/Invoke against `nvml.dll`.

Minimal controller logic:

```csharp
// Pseudocode only: define exact P/Invoke signatures and error checking.
Nvml.Init();
var gpu = Nvml.DeviceGetHandleByIndex(0);
var fanCount = Nvml.DeviceGetNumFans(gpu);

try
{
    while (!stopping)
    {
        var tempC = Nvml.DeviceGetTemperature(gpu);
        var targetPercent = Curve.Evaluate(tempC);

        for (uint fan = 0; fan < fanCount; fan++)
            Nvml.DeviceSetFanSpeed(gpu, fan, targetPercent);

        Thread.Sleep(TimeSpan.FromSeconds(1));
    }
}
finally
{
    for (uint fan = 0; fan < fanCount; fan++)
        Nvml.DeviceSetDefaultFanSpeed(gpu, fan);

    Nvml.Shutdown();
}
```

For a real program, add:

- a minimum fan floor,
- emergency 100% fan if temperature exceeds a threshold,
- automatic restore on process exit, service stop, crash recovery/startup,
- rejection of impossible curve points,
- single-controller locking so Afterburner/FanControl/your app do not fight each other.