# NVML GPU Fan Verification

The NVML backend is fail-closed. It loads `C:\Windows\System32\nvml.dll`, initializes NVML, enumerates NVIDIA GPUs, checks exposed fan count, and only enables control when `nvmlDeviceSetFanSpeed_v2` and `nvmlDeviceSetDefaultFanSpeed_v2` are available.

Unsupported is an acceptable result. GPU fan module failure must not stop Pico CPU/case fan control.

## Status Check

Start the service and run:

```powershell
.\tools\verify-nvml.ps1
```

Expected results:

- `Available`: NVML loaded, a GPU with exposed fans was found, and the set/default fan APIs are exported.
- `Unsupported`: NVML loaded but no controllable fan was exposed, or required fan APIs are missing.
- `Failed`: an unexpected NVML call failed; inspect logs before retrying.

The status message should include GPU name, NVIDIA driver version, fan count, allowed fan range when available, current fan readback when available, and the NVML DLL path.

## Real Duty Test

Run from elevated PowerShell only after you can watch GPU fan RPM/temperature with an independent tool:

```powershell
.\tools\verify-nvml.ps1 -RunDutyTest -Duty 40 -Seconds 10
```

Verify:

- GPU fan target changes during the test if the module is `Available`.
- GPU temperature remains comfortably below the configured limit.
- `gpu release` returns control to driver/default.
- CPU/case Pico status remains normal throughout.
- If the test reports unsupported or failed, GPU driver/default fan control remains responsible for GPU cooling.

## Safety Notes

NVIDIA documents `nvmlDeviceSetFanSpeed_v2` as a manual fan override. After this call, PicoFan must keep monitoring GPU temperature and must restore default control with `nvmlDeviceSetDefaultFanSpeed_v2` on service stop, config disable, manual release, and errors where possible.

The reported fan percentage is the intended fan speed. It is not proof that the physical fan is spinning correctly. Use an independent monitor for the real duty test.

## Retest Required After Changes

Repeat this verification after:

- NVIDIA driver update
- GPU replacement
- Windows feature update
- `C:\Windows\System32\nvml.dll` replacement/hash change
- service binary rebuild that changes `PicoFan.Nvml`
- config changes to `[gpu_fan_control]`
