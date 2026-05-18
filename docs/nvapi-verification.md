# NVAPI GPU Fan Verification

The NVAPI backend is fail-closed. It uses public NVAPI calls for initialization, GPU enumeration, GPU name, thermal settings, and tach reading. Real cooler override is enabled only if the driver exposes the older cooler get/set interfaces and a cooler-settings probe succeeds.

Unsupported is an acceptable result. GPU fan module failure must not stop Pico CPU/case fan control.

## Status Check

Start the service and run:

```powershell
.\tools\verify-nvapi.ps1
```

Expected results:

- `Available`: the driver exposed cooler override and the probe succeeded.
- `Unsupported`: NVAPI loaded but cooler override is not exposed or probe failed cleanly.
- `Failed`: NVAPI call failed unexpectedly; inspect logs before retrying.

## Real Duty Test

Run from elevated PowerShell only after you can watch GPU fan RPM/temperature with an independent tool:

```powershell
.\tools\verify-nvapi.ps1 -RunDutyTest -Duty 40 -Seconds 10
```

Verify:

- GPU fan speed changes during the test if the module is `Available`.
- `gpu release` returns control to driver/default.
- CPU/case Pico status remains normal throughout.
- If the test reports unsupported or failed, GPU driver/default fan control remains responsible for GPU cooling.

## Retest Required After Changes

Repeat this verification after:

- NVIDIA driver update
- GPU replacement
- Windows feature update
- NVAPI repo/header replacement
- service binary rebuild that changes `PicoFan.Nvapi`

## Notes

The cloned open-source NVAPI package does not declare the cooler override structs/functions. This project binds those legacy interface IDs dynamically and refuses to claim support unless the runtime probe works. Do not assume support on a new GPU/driver without running the real duty test.
