# Pico Fan Controller

Pico Fan Controller is a Windows Service + CLI + tray monitor + Raspberry Pi Pico firmware project for controlling PC CPU and case fan PWM from a Waveshare RP2040-Zero. Windows reads hardware temperatures and sends telemetry over USB CDC serial; the Pico independently computes CPU/case fan duty and falls back to conservative duty levels when USB, config, telemetry, or sensors become uncertain.

## Hardware Risk

This project controls physical cooling hardware. Do not use it as an unattended daily cooling controller until the validation checklist in `docs/validation.md` passes on your hardware.

Hard rules:

- Never connect fan 12 V to the Pico.
- Fan 12 V power stays on the motherboard/PSU fan header side.
- Pico GND and PC/fan GND must be common.
- Direct Pico GPIO-to-fan PWM is fan-model-dependent and must be bench tested.
- Missing RPM/tach is valid and must not be treated as a fatal error.

Default RP2040-Zero pins:

- CPU fan PWM: GP29
- Case fan PWM: GP28
- Onboard WS2812 status LED: GP16

## Build

For a full setup, run, wiring, and validation walkthrough, see `docs/setup-run-verify-guide.md`.

Windows:

```powershell
.\tools\build-windows.ps1
```

Firmware:

```powershell
.\tools\build-firmware.ps1
```

The firmware UF2 is written under `firmware\pico\build\pico-fan.uf2`.

## Install

Publish first with `tools\build-windows.ps1`, then run elevated:

```powershell
.\tools\install-service.ps1 -Start
```

The default config is copied to `C:\ProgramData\PicoFan\config.toml`. Set `[serial].port_name` to the Pico COM port before integrated testing.

Uninstall, preserving config/logs:

```powershell
.\tools\uninstall-service.ps1
```

## CLI

```powershell
.\windows\publish\cli\PicoFan.Cli.exe status
.\windows\publish\cli\PicoFan.Cli.exe sensors list
.\windows\publish\cli\PicoFan.Cli.exe fans
.\windows\publish\cli\PicoFan.Cli.exe config validate C:\ProgramData\PicoFan\config.toml
.\windows\publish\cli\PicoFan.Cli.exe config apply C:\ProgramData\PicoFan\config.toml
.\windows\publish\cli\PicoFan.Cli.exe pico status
.\windows\publish\cli\PicoFan.Cli.exe gpu status
.\windows\publish\cli\PicoFan.Cli.exe gpu release
```

Mutation commands require Administrator and go through the service named pipe. The CLI never opens the Pico serial port directly.

## Tray Monitor

The tray monitor is read-only and runs in the logged-in user session:

```powershell
.\windows\publish\tray\PicoFan.Tray.exe --config C:\ProgramData\PicoFan\config.toml
.\tools\install-tray-autostart.ps1
```

It watches service, Pico, sensor, and GPU-module status and shows configurable notifications from `[notifications]`.

## MVP Limitations

- No web UI, network API, MSI/MSIX, or automatic firmware flashing.
- GPU fan control is capability-gated. The NVML backend uses `C:\Windows\System32\nvml.dll` and performs real fan override only if the driver exposes controllable fans and the probe succeeds; CPU/case Pico control continues regardless.
- Pico flash config persistence stores valid changed CPU/case config payloads only; telemetry never writes flash.
- Bench validation is still required for direct GPIO PWM electrical compatibility.
