# Pico Fan Controller Setup, Run, and Verification Guide

This guide explains how to build, configure, run, wire, and validate the Pico Fan Controller system.

The system has three parts:

- Windows Service: reads temperatures, owns Pico serial, exposes the local named-pipe API, writes logs, and manages the GPU fan module.
- CLI: talks to the service only. It never opens the Pico serial port directly.
- Pico firmware: owns CPU/case fan PWM and applies local fallback behavior if Windows, USB, telemetry, config, or sensors become uncertain.

Do not use this as an unattended daily cooling controller until all relevant validation stages pass on your actual hardware.

## 1. Safety First

This project controls physical PC cooling. Treat every setup step as hardware-affecting.

Hard rules:

- Never connect fan 12 V to the Pico.
- Never connect Pico GPIO, 3V3, VSYS, or VBUS to a fan 12 V line.
- Fan 12 V power must come from the motherboard/PSU fan power side.
- Pico GND and PC/fan GND must be common.
- Do not let both the motherboard and Pico drive the same PWM signal wire at the same time.
- Missing RPM/tach is valid and must not be treated as a cooling failure.
- Bench-test outside the PC case before installing inside the PC.

The MVP uses direct Pico GPIO-to-fan PWM because no transistor/open-drain stage is assumed. This may not work with every fan model. A transistor/open-drain interface is electrically preferred for a later hardware revision.

## 2. Repository Layout

Important paths:

```text
windows/PicoFan.sln                  Windows solution
windows/PicoFan.Core                 Config, fan logic, protocol, status DTOs
windows/PicoFan.Service              Windows Service
windows/PicoFan.Cli                  CLI
windows/PicoFan.Tray                 User-session tray status monitor
windows/PicoFan.Nvml                 GPU fan abstraction
windows/PicoFan.Tests                Unit tests
firmware/pico                        Pico firmware
config/config.example.toml           Example config
tools/build-windows.ps1              Build/test/publish Windows side
tools/build-firmware.ps1             Build Pico UF2
tools/install-service.ps1            Install service
tools/uninstall-service.ps1          Uninstall service
tools/install-tray-autostart.ps1     Start tray monitor after user logon
tools/uninstall-tray-autostart.ps1   Remove tray autostart
tools/collect-diagnostics.ps1        Collect logs/status/debug bundle
tools/record-known-good-versions.ps1 Record validated software/firmware versions
docs/validation.md                   Checklist-only validation view
```

## 3. Prerequisites

Windows side:

- Windows 10/11.
- PowerShell 7.
- .NET 10 SDK.
- Administrator shell for service install, config apply, GPU mutation commands, and Event Log/service operations.

Firmware side:

- Raspberry Pi Pico C/C++ SDK.
- CMake.
- Ninja.
- `arm-none-eabi-gcc`.
- Waveshare RP2040-Zero or compatible RP2040 board.

This repo's firmware CMake tries to use the Pico SDK installed under:

```text
%USERPROFILE%\.pico-sdk
```

If your SDK is elsewhere, set `PICO_SDK_PATH` before running CMake.

## 4. Build the Windows Software

From the repository root:

```powershell
.\tools\build-windows.ps1
```

This runs:

```powershell
dotnet restore .\windows\PicoFan.sln
dotnet build .\windows\PicoFan.sln -c Release
dotnet test .\windows\PicoFan.sln -c Release
dotnet publish .\windows\PicoFan.Service\PicoFan.Service.csproj -c Release -r win-x64 --self-contained true ...
dotnet publish .\windows\PicoFan.Cli\PicoFan.Cli.csproj -c Release -r win-x64 --self-contained true ...
```

Expected publish outputs:

```text
windows/publish/service/PicoFan.Service.exe
windows/publish/cli/PicoFan.Cli.exe
windows/publish/tray/PicoFan.Tray.exe
```

Quick verification:

```powershell
dotnet build .\windows\PicoFan.sln
dotnet test .\windows\PicoFan.sln
.\windows\publish\cli\PicoFan.Cli.exe --help
```

## 5. Build and Flash the Pico Firmware

Build:

```powershell
.\tools\build-firmware.ps1
```

Expected UF2:

```text
firmware/pico/build/pico-fan.uf2
```

Manual UF2 flashing:

1. Disconnect the Pico from the PC.
2. Hold BOOTSEL.
3. Plug the Pico into USB while holding BOOTSEL.
4. A mass-storage device should appear.
5. Copy `firmware\pico\build\pico-fan.uf2` to that drive.
6. The Pico reboots into the new firmware.

At boot, the firmware initializes fan PWM immediately and sets both fan outputs to 70% duty before waiting for Windows telemetry.

## 6. Hardware Wiring

Default firmware pins for Waveshare RP2040-Zero:

| Function | RP2040 GPIO |
|---|---:|
| CPU fan PWM | GP29 |
| Case fan PWM | GP28 |
| Onboard WS2812 status LED | GP16 |

Per fan:

```text
Fan 12 V power -> motherboard/PSU fan power
Fan ground     -> shared PC/Pico ground
Fan PWM input  -> Pico GPIO PWM output
Fan tach/RPM   -> optional or disconnected
```

Typical 4-pin PC fan colors are often:

```text
black = ground
yellow = 12 V
green = tach/RPM
blue = PWM
```

Do not rely on color alone. Check the fan's documentation or pinout. Some fans or extension cables use different colors.

Important wiring notes:

- If the fan is powered from a motherboard fan header, do not also let that motherboard header drive the fan PWM pin. The Pico should be the only active PWM driver for that fan.
- The Pico and the fan power source need a common ground reference.
- Keep the Pico USB connected to the Windows machine that runs the service.
- Route wires so they cannot contact fan blades, heatsinks, GPU backplates, or sharp case edges.
- Bench-test with the fan outside the case first.

## 7. Firmware Functional Verification

Use this before integrating with the Windows service.

### 7.1 Boot Fallback

After flashing and wiring only the PWM/control side:

- Power the fan from the safe fan power source.
- Power the Pico by USB.
- Verify the fan starts at the boot fallback duty, 70%.
- Verify the LED shows boot/waiting telemetry state: dim blue slow blink.

If the fan does not spin:

- Disconnect immediately.
- Recheck ground sharing.
- Recheck PWM wire vs 12 V wire.
- Confirm the fan can run from the same power source without Pico PWM.
- Confirm GP29/GP28 match your firmware and physical wiring.

### 7.2 PWM Duty Behavior

The MVP firmware does not include a standalone manual duty CLI. To bench-test multiple duty points, use one of these approaches:

- Temporarily change the compiled fallback constants in `firmware/pico/include/config.h`, rebuild, and flash.
- Send valid telemetry/config packets from a serial terminal or test utility.
- Add a temporary local bench-test firmware branch that calls `pwm_outputs_set_all(25)`, `50`, `75`, and `100`.

Required observed checks:

- 25% changes fan behavior.
- 50% changes fan behavior.
- 75% changes fan behavior.
- 100% changes fan behavior.
- 25 kHz PWM can be verified with an oscilloscope, logic analyzer, or frequency-capable meter.

### 7.3 USB Timeout Fallback

After the Pico has received valid telemetry once:

1. Stop sending telemetry or stop the Windows service.
2. Wait longer than `usb_timeout_ms`, default 5000 ms.
3. Confirm both CPU/case outputs move to 80%.
4. Confirm LED shows timeout fallback: dim amber fast blink.

### 7.4 Protocol Rejection

Using a serial terminal or test program:

- Send a line with bad CRC.
- Send an overlong/malformed line.
- Send the same sequence number twice.

Expected behavior:

- Pico sends an error or reject response.
- Active duty/config does not change.
- Repeated malformed packets do not disable fallback behavior.

## 8. Windows Config

Default installed config path:

```text
C:\ProgramData\PicoFan\config.toml
```

Example source:

```text
config/config.example.toml
```

Key sections:

```toml
[serial]
port_name = "COM5"
baud_rate = 115200

[service_timing]
sensor_poll_ms = 1000
telemetry_send_ms = 1000
serial_reconnect_ms = 2000

[pico_timing]
usb_timeout_ms = 5000
control_tick_ms = 100
max_pwm_step_percent_per_second = 10

[sensors.cpu]
required = true
bind = "auto:cpu_package"
fallback = "max_cpu_core"

[sensors.gpu]
required = true
bind = "auto:nvidia_gpu_core"

[fan.cpu]
source = "max(cpu, motherboard)"
curve = [[35,25], [50,40], [70,70], [85,100]]

[fan.case]
source = "max(gpu, motherboard)"
curve = [[35,25], [50,45], [70,75], [85,100]]
```

Set the Pico serial port:

1. Open Device Manager.
2. Find the Pico USB serial device under Ports.
3. Note the COM port, for example `COM5`.
4. Edit `[serial].port_name`.

If no Pico is connected yet, leave:

```toml
port_name = "disabled"
```

The service will still run in dry mode and CLI status will work, but serial telemetry will be `NotConfigured`.

## 9. Validate and Apply Config

Validate without contacting the service:

```powershell
.\windows\publish\cli\PicoFan.Cli.exe config validate C:\ProgramData\PicoFan\config.toml
```

Apply through the service:

```powershell
.\windows\publish\cli\PicoFan.Cli.exe config apply C:\ProgramData\PicoFan\config.toml
```

Config apply requires Administrator.

Apply behavior:

- CLI validates first.
- Service validates again.
- Service queues Pico-relevant CPU/case config chunks.
- Serial reconnect resends the latest accepted config.
- Pico rejects malformed config and keeps the previous valid config.
- Pico flash is written only for changed valid config payloads, never for telemetry.

## 10. Install and Run the Windows Service

Build/publish first:

```powershell
.\tools\build-windows.ps1
```

Install from elevated PowerShell:

```powershell
.\tools\install-service.ps1 -Start
```

Custom paths:

```powershell
.\tools\install-service.ps1 `
  -ServiceExe ".\windows\publish\service\PicoFan.Service.exe" `
  -ConfigPath "C:\ProgramData\PicoFan\config.toml" `
  -LogPath "D:\Logs\PicoFan" `
  -Start
```

Check service:

```powershell
Get-Service PicoFanService
```

Stop/start:

```powershell
Stop-Service PicoFanService
Start-Service PicoFanService
```

Uninstall while preserving data:

```powershell
.\tools\uninstall-service.ps1
```

Uninstall and remove data:

```powershell
.\tools\uninstall-service.ps1 -PurgeData
```

## 11. CLI Commands

Read-only commands:

```powershell
.\windows\publish\cli\PicoFan.Cli.exe status
.\windows\publish\cli\PicoFan.Cli.exe sensors list
.\windows\publish\cli\PicoFan.Cli.exe fans
.\windows\publish\cli\PicoFan.Cli.exe pico status
.\windows\publish\cli\PicoFan.Cli.exe gpu status
.\windows\publish\cli\PicoFan.Cli.exe logs recent
```

Mutation commands requiring Administrator:

```powershell
.\windows\publish\cli\PicoFan.Cli.exe config apply C:\ProgramData\PicoFan\config.toml
.\windows\publish\cli\PicoFan.Cli.exe pico reconnect
.\windows\publish\cli\PicoFan.Cli.exe gpu release
.\windows\publish\cli\PicoFan.Cli.exe gpu test --duty 40 --seconds 10
```

Current implementation note:

- Sensor binding is config-file driven in this build. Edit `config.toml`, validate, then apply.
- The NVML backend is capability-gated. It loads `C:\Windows\System32\nvml.dll` and performs real fan override only when the driver exposes controllable fans and the probe succeeds. CPU/case Pico control is independent and continues normally if NVML is unsupported or failed.

## 12. Tray Monitor

Start manually:

```powershell
.\windows\publish\tray\PicoFan.Tray.exe --config C:\ProgramData\PicoFan\config.toml
```

Install current-user autostart:

```powershell
.\tools\install-tray-autostart.ps1
```

Remove autostart:

```powershell
.\tools\uninstall-tray-autostart.ps1
```

The tray monitor polls the service named pipe. It does not open the Pico serial port and has no cooling authority.

Notification settings are in `[notifications]`:

```toml
[notifications]
enabled = true
poll_ms = 5000
min_repeat_seconds = 300
service_unavailable_consecutive_polls = 3
service_stopped = true
service_restarting_repeatedly = true
pico_disconnected = true
pico_timeout = true
pico_sensor_failure = true
pico_overtemp = true
sensor_failure = true
gpu_failed = true
```

Icon status:

- green: normal
- amber: warning
- red: critical
- gray: unknown/starting

The current icons are generated in code by `TrayIconFactory` in `windows\PicoFan.Tray\TrayApplicationContext.cs`. To replace them later, add `.ico` files under `windows\PicoFan.Tray\Assets`, include them as resources/content in `PicoFan.Tray.csproj`, and change `TrayIconFactory.Create(...)` to load the matching `.ico` instead of drawing the temporary status icon.

## 13. Module Verification

### 13.1 Core Config Validation

Run:

```powershell
.\windows\publish\cli\PicoFan.Cli.exe config validate .\config\config.example.toml
```

Expected:

```text
Config is valid.
```

Test invalid config deliberately before trusting apply behavior:

- Descending fan curve should fail.
- Duty above 100 should fail.
- `usb_timeout_ms <= telemetry_send_ms * 2` should fail.
- Unsupported source expressions like `avg(cpu,gpu)` should fail.

### 13.2 Fan Logic

Unit tests cover:

- fan curve interpolation and clamping
- `max(...)` source expression behavior
- missing optional source handling
- all-source-missing failure
- hysteresis
- ramp limiting

Run:

```powershell
dotnet test .\windows\PicoFan.sln
```

### 13.3 Protocol

Unit tests cover:

- stable telemetry encode/decode
- CRC rejection
- missing required fields
- non-ASCII rejection
- overlong line rejection
- duplicate sequence rejection
- config chunk validation

Run:

```powershell
dotnet test .\windows\PicoFan.sln --filter Protocol
```

### 13.4 Serial Integration Tests

Run:

```powershell
.\tools\test-serial-integration.ps1
```

Covered cases include reconnect, config resend, Pico reject, duplicate sequence, bad CRC, timeout recovery, and service restart-style config resend. See `docs/integration-test-guide.md`.

### 13.5 Service Dry Run Without Pico

Use config with:

```toml
[serial]
port_name = "disabled"
```

Start service:

```powershell
Start-Service PicoFanService
```

Run:

```powershell
.\windows\publish\cli\PicoFan.Cli.exe status
.\windows\publish\cli\PicoFan.Cli.exe sensors list
.\windows\publish\cli\PicoFan.Cli.exe fans
.\windows\publish\cli\PicoFan.Cli.exe logs recent
```

Expected:

- CLI reaches the service through the named pipe.
- Serial/Pico state says not configured.
- LibreHardwareMonitor-derived sensor status is visible. If LHM fails or required CPU/GPU sensors are unavailable, required sensors are marked unavailable so Pico can enter sensor-failure fallback.
- Logs are written to the configured log directory.

### 13.6 Service With Pico Connected

Set:

```toml
[serial]
port_name = "COMx"
```

Then:

```powershell
.\windows\publish\cli\PicoFan.Cli.exe config validate C:\ProgramData\PicoFan\config.toml
.\windows\publish\cli\PicoFan.Cli.exe config apply C:\ProgramData\PicoFan\config.toml
Restart-Service PicoFanService
.\windows\publish\cli\PicoFan.Cli.exe pico status
```

Expected:

- Service opens the serial port.
- Service sends status request, config chunks, and telemetry.
- Pico returns ACK/status.
- Pico state eventually becomes `normal`.
- Config ID appears in service/Pico status.

### 13.7 NVML GPU Module

Status-only check:

```powershell
.\tools\verify-nvml.ps1
```

Real duty test from elevated PowerShell:

```powershell
.\tools\verify-nvml.ps1 -RunDutyTest -Duty 40 -Seconds 10
```

Watch GPU fan RPM/temperature with an independent tool. The NVML set call switches the selected fans to manual control during the test, so verify `gpu release` returns driver/default behavior afterward. If the module reports `Unsupported`, keep GPU fan cooling under driver/default control. See `docs/nvml-verification.md`.

### 13.8 Logging

JSONL logs:

```text
C:\ProgramData\PicoFan\logs
```

or your custom `[paths].log_dir`.

Event Log:

```powershell
Get-EventLog -LogName Application -Source PicoFanService -Newest 20
```

Diagnostics bundle:

```powershell
.\tools\collect-diagnostics.ps1
```

## 14. Integrated Hardware + Software Validation

Do this with the PC side open and observable. Keep a manual way to power off or revert fan wiring.

### 14.1 Pre-Integration

- [ ] Pico firmware flashed.
- [ ] Pico boot fallback verified at 70%.
- [ ] Fan PWM response verified on bench.
- [ ] Common ground verified.
- [ ] No fan 12 V is connected to Pico.
- [ ] Windows service dry run works with serial disabled.
- [ ] Config validates.
- [ ] Pico COM port identified.

### 14.2 First Integrated Run

1. Stop the service.
2. Wire the fans and Pico.
3. Power the fans from motherboard/PSU fan power.
4. Connect Pico USB.
5. Confirm fans go to boot fallback.
6. Set `[serial].port_name`.
7. Start service.
8. Run `pico status`, `status`, `sensors list`, and `fans`.
9. Watch Pico LED move from boot/waiting to normal.
10. Confirm fan duty changes conservatively as temperatures change.

### 14.3 Failure Mode Checks

Stop service:

```powershell
Stop-Service PicoFanService
```

Expected:

- Pico times out after about 5 seconds.
- CPU/case fans move to 80%.
- LED changes to timeout pattern.

Restart service:

```powershell
Start-Service PicoFanService
```

Expected:

- Service reconnects.
- Latest accepted config is resent.
- Telemetry resumes.
- Pico returns to normal state.

Unplug/replug Pico USB:

- Service should mark serial disconnected/faulted.
- Pico reboots to 70%.
- Service reconnects after the configured interval when the COM port returns.
- Pico receives config and telemetry again.

Invalid config:

- Apply should fail at CLI or service validation.
- Pico active config should remain previous valid config.

Sensor failure:

- If required CPU/GPU source is unavailable, affected logic should move to sensor-failure fallback.
- Missing RPM alone must not trigger fallback.

Over-temperature:

- Simulate high telemetry or use a controlled test.
- Pico should force 100% duty.

## 15. Version Pinning

After a successful validation run:

```powershell
.\tools\record-known-good-versions.ps1
```

Archive `diagnostics\known-good-versions.md` with the exact config, firmware UF2, and logs. Re-run after Windows updates, NVIDIA driver changes, LibreHardwareMonitor bundle changes, firmware rebuilds, or config edits. See `docs/known-good-versions.md`.

## 16. LED State Reference

| State | LED |
|---|---|
| Boot/waiting telemetry | dim blue slow blink |
| Normal | dim green solid |
| Config rejected | dim yellow double flash |
| USB timeout fallback | dim amber fast blink |
| Sensor failure fallback | dim purple blink |
| Over-temperature fallback | medium red very fast blink |
| Watchdog recovered | dim magenta triple flash |

LED status is diagnostic only. Fan safety does not depend on LED updates.

## 17. Operational Notes

- Keep a known-good config backup and known-good version report.
- Apply config explicitly; there is no automatic file-watch reload in MVP.
- Avoid aggressive fan curves until the full fallback behavior is verified.
- Use conservative minimum duty values. Many PC fans stall or behave poorly at very low duty.
- Keep JSONL logs on a reliable path. If using a custom log directory, make sure LocalSystem can write it.
- After GPU driver updates, retest GPU module status before relying on GPU fan override behavior.
- After BIOS/motherboard firmware updates, retest sensor names and serial reconnect behavior.
- After changing fan models, repeat the full firmware bench test.

## 18. Troubleshooting

CLI says service unavailable:

- Check `Get-Service PicoFanService`.
- Confirm the service is installed and running.
- Check Event Log and JSONL logs.

Service runs but Pico is not connected:

- Check `[serial].port_name`.
- Confirm Device Manager COM port.
- Close other serial terminals. The service owns the port exclusively.
- Try `pico reconnect` from elevated CLI.

Fans stay at 70%:

- Pico is in boot/waiting telemetry.
- Service may not be connected to serial.
- Telemetry may not be reaching the Pico.

Fans move to 80%:

- Pico entered USB timeout fallback.
- Check service state, serial cable, COM port, sleep/resume, and logs.

Fans move to 85%:

- Sensor-failure fallback is active.
- Check CPU/GPU temperature availability.

Fans move to 100%:

- Over-temperature fallback is active or config explicitly drives high duty.
- Treat as a real cooling event until proven otherwise.

Config apply fails:

- Run `config validate` first.
- Check fan curve ordering and duty range.
- Check source expressions use only `cpu`, `gpu`, `motherboard`, `ram`, or `max(...)`.
- Run apply from an elevated shell.

Firmware does not build:

- Confirm `PICO_SDK_PATH` or `%USERPROFILE%\.pico-sdk`.
- Confirm CMake and Ninja are installed.
- Confirm the ARM GCC toolchain is installed.

## 19. What Is Not Implemented in MVP

- Web UI.
- Network API.
- Automatic firmware flashing.
- Automatic config file reload.
- PID/adaptive fan control.
- RPM-dependent safety logic.
- MSI/MSIX installer.

These omissions are intentional for the safety-focused MVP.
