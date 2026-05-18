# PicoFan Development Handover

This document is for the next developer taking over PicoFan. It summarizes the current implementation, the safety model, verification already run, known gaps, and the most useful next work.

## Current Goal

PicoFan is a Windows + Raspberry Pi Pico cooling controller.

- Windows Service reads PC temperature sensors with LibreHardwareMonitor.
- Windows Service sends telemetry/config to a Raspberry Pi Pico over USB CDC serial.
- Pico firmware independently controls CPU and case PWM outputs and applies conservative fallback duties when Windows, USB, telemetry, sensors, or config become uncertain.
- Windows Service optionally controls NVIDIA GPU fan speed through NVML.
- CLI and tray monitor expose local status and manual operations through a local named pipe.

This is cooling-control software. Treat every change as safety-sensitive. A failure must bias toward visible failure, conservative fan duty, and driver/default GPU fan behavior.

## Repository Layout

Important paths:

```text
windows/PicoFan.sln                  .NET solution
windows/PicoFan.Core                 Config, status DTOs, protocol, fan curve logic
windows/PicoFan.Service              Windows Service, sensors, serial loop, IPC, logs
windows/PicoFan.Cli                  Local CLI for service named-pipe commands
windows/PicoFan.Tray                 User-session tray status monitor
windows/PicoFan.Nvml                 NVIDIA GPU fan controller through NVML
windows/PicoFan.Tests                Unit and serial integration tests
firmware/pico                        RP2040 Pico firmware
config/config.example.toml           Example production config
tools                                Build, install, diagnostics, verification scripts
docs                                 Setup, protocol, wiring, validation, verification docs
LibreHardwareMonitor.NET.10          Local LHM bundle used by the service
```

The cloned `nvapi` repository remains in the workspace but is no longer used by the build. The active NVIDIA backend is `windows/PicoFan.Nvml`.

## Windows Architecture

The service starts in `windows/PicoFan.Service/Program.cs`.

Registered singletons:

- `CoolingConfig`: loaded from `--config`, `PICOFAN_CONFIG`, or compiled defaults.
- `ConfigStore`: current runtime config used by service components.
- `StatusStore`: latest service/Pico/sensor/fan/GPU snapshot.
- `LibreHardwareSensorProvider`: production sensor provider.
- `SerialConnectionManager`: owns Pico serial port and protocol traffic.
- `GpuFanControlService`: owns NVIDIA GPU fan module lifecycle.
- `NamedPipeIpcServer`: local IPC for CLI/tray/config/GPU commands.
- `CoolingControlWorker`: main hosted worker.

`CoolingControlWorker` runs three logical loops:

- serial loop: `SerialConnectionManager.RunAsync`
- GPU fan loop: `GpuFanControlService.RunAsync`
- sensor/status/log loop: `RunSensorLoopAsync`

The CPU/case fan duty shown in service status is computed on Windows for visibility, but the real CPU/case PWM control is performed on the Pico firmware.

## Sensor Handling

Production sensors are in `windows/PicoFan.Service/Sensors/LibreHardwareSensorProvider.cs`.

Current behavior:

- Uses reflection to load `LibreHardwareMonitorLib`.
- Enables CPU, GPU, motherboard, and memory hardware.
- Selects CPU package first, then CPU core maximum.
- Selects NVIDIA GPU core or hot spot for GPU.
- Optional motherboard/RAM bindings can be disabled.
- If LHM fails or required CPU/GPU sensors are missing, readings are marked unavailable and temperature values are `null`.

There is no production fake sensor fallback. `FakeSensorProvider` exists only for test/development use and is not registered in `Program.cs`.

Important consequence: if required CPU/GPU readings are unavailable, the Pico receives missing sensor telemetry and enters sensor-failure fallback instead of silently controlling from fake data.

## Pico Serial Protocol

Protocol docs: `docs/protocol.md`.

Implementation:

- Core encoder/decoder: `windows/PicoFan.Core/Protocol`
- Service Pico client: `windows/PicoFan.Service/Serial/PicoProtocolClient.cs`
- Serial manager: `windows/PicoFan.Service/Serial/SerialConnectionManager.cs`
- Firmware parser/control: `firmware/pico/src/protocol.cpp`, `firmware/pico/src/fan_control.cpp`

Protocol v1 is line-delimited ASCII key/value text with CRC32:

```text
<DIR> v=1 kind=<kind> seq=<uint32> ... crc=<8 uppercase hex>
```

PC to Pico:

- `telemetry`
- `heartbeat`
- `status_request`
- `config`

Pico to PC:

- `status`
- `ack`
- `error`

Config is sent as base64url chunks. Pico validates the full decoded config before storing or applying it.

Serial integration tests currently cover reconnect, config resend, Pico reject, duplicate sequence, bad CRC, timeout recovery, and service restart-style config resend.

## Pico Firmware

Firmware path: `firmware/pico`.

Key files:

- `src/main.cpp`: startup and main loop.
- `src/pwm_outputs.cpp`: PWM output setup.
- `src/fan_control.cpp`: local control and fallback state machine.
- `src/protocol.cpp`: ASCII protocol parser/encoder.
- `src/storage.cpp`: flash persistence for valid config.
- `src/led_status.cpp`: WS2812 status LED.
- `include/config.h`: default pins/timing constants.

Default RP2040-Zero pins:

- CPU fan PWM: GP29
- Case fan PWM: GP28
- WS2812 status LED: GP16

Firmware safety behavior:

- Boot duty defaults to 70%.
- USB/telemetry timeout fallback defaults to 80%.
- Sensor failure fallback defaults to 85%.
- Over-temperature fallback forces 100%.
- Bad/malformed/duplicate packets must not change active duty or config.
- Flash writes are only for validated config changes, never telemetry.

The MVP still assumes direct Pico GPIO-to-fan PWM. The preferred unattended hardware design is an open-drain/open-collector interface so unpowered/disconnected Pico does not hold the fan PWM line in an unsafe state.

## NVIDIA GPU Fan Control

Active module: `windows/PicoFan.Nvml`.

The previous NVAPI backend was removed from the solution. Config default is:

```toml
[gpu_fan_control]
enabled = true
provider = "nvml"
```

NVML implementation:

- Loads `C:\Windows\System32\nvml.dll` directly.
- Uses `nvmlInit_v2` / `nvmlShutdown`.
- Enumerates GPUs through `nvmlDeviceGetCount_v2` and `nvmlDeviceGetHandleByIndex_v2`.
- Probes device name, fan count, min/max fan speed, fan percent, fan RPM, target fan speed, and GPU temperature where supported.
- Requires `nvmlDeviceSetFanSpeed_v2` and `nvmlDeviceSetDefaultFanSpeed_v2`.
- Sets all exposed fans to the requested duty.
- Clamps requested duty to config limits and NVML min/max range when available.
- Attempts default restore on service stop, config disable, manual release, errors, partial set failure, and controller dispose.
- `NoPermission` becomes an `UnauthorizedAccessException` with an elevation hint.

Important safety detail: NVIDIA documents `nvmlDeviceSetFanSpeed_v2` as a manual override. After it is called, this software is responsible for monitoring GPU temperature and restoring default control. Do not run long manual tests without an independent temperature/RPM monitor.

User hardware target already stated:

- NVIDIA RTX A2000 12GB
- NVIDIA driver 582.16
- NVML fan control verified by user when elevated

During the NVML rewrite, a read-only runtime probe against `C:\Windows\System32\nvml.dll` confirmed the `nvmlFanSpeedInfo_v1_t` binding layout on this machine by successfully reading fan RPM. No real fan override was run by Codex.

Verification doc: `docs/nvml-verification.md`.

Helper:

```powershell
.\tools\verify-nvml.ps1
.\tools\verify-nvml.ps1 -RunDutyTest -Duty 40 -Seconds 10
```

Run duty tests only from elevated PowerShell while watching GPU fan RPM/temperature independently.

## CLI and IPC

CLI entry: `windows/PicoFan.Cli/Program.cs`.

IPC server: `windows/PicoFan.Service/Ipc/NamedPipeIpcServer.cs`.

Named pipe commands include:

- `status`
- `sensors`
- `fans`
- `pico.status`
- `pico.reconnect`
- `config.apply`
- `gpu.status`
- `gpu.test`
- `gpu.release`
- `logs.recent`

Mutation commands require Administrator:

- config apply
- pico reconnect
- GPU test/release

CLI examples:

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

## Tray Monitor

Project: `windows/PicoFan.Tray`.

It runs in the logged-in user session and polls service status over the named pipe.

Current notification conditions are controlled by `[notifications]` in config:

- service stopped/unavailable
- service restarting repeatedly
- Pico disconnected/faulted/not configured
- Pico timeout fallback
- Pico sensor-failure fallback
- Pico over-temperature fallback
- required CPU/GPU sensor unavailable
- GPU module failed

Current icons are generated dynamically in `TrayIconFactory` as colored circles:

- green: OK
- amber: warning
- red: critical
- gray: unknown

When replacing icons later, replace `TrayIconFactory.Create` with loading `.ico` assets from the tray publish directory or embedded resources. Keep the same severity mapping and dispose old icons after replacement to avoid handle leaks.

## Config

Example config: `config/config.example.toml`.

Validation: `windows/PicoFan.Core/Config/ConfigValidator.cs`.

Current constraints:

- log directory must be absolute
- timing ranges are bounded
- USB timeout must be greater than twice telemetry send interval
- CPU/case curves are validated
- GPU provider must be `nvml`
- GPU mode must be `auto_curve`
- notification intervals are bounded

Runtime config apply:

- CLI validates locally first.
- Service validates again in `ConfigStore.Apply`.
- On accepted config, service queues Pico config chunks.
- Invalid config must leave the prior config active.

No automatic file-watch reload exists. Config changes require explicit `config apply`.

## Build and Test

Windows build:

```powershell
.\tools\build-windows.ps1
```

Direct build/test:

```powershell
dotnet build .\windows\PicoFan.sln
dotnet test .\windows\PicoFan.sln
```

Firmware build:

```powershell
.\tools\build-firmware.ps1
```

Serial integration tests:

```powershell
.\tools\test-serial-integration.ps1
```

Service recovery verification:

```powershell
.\tools\verify-service-recovery.ps1
```

Known-good version capture:

```powershell
.\tools\record-known-good-versions.ps1
```

The .NET SDK is pinned by `global.json` to `10.0.300` with latest patch roll-forward. NuGet source is `nuget.org` in `NuGet.config`.

Known environment quirk: PowerShell profile currently tries to run `mise`, which is missing and prints a warning at the start of commands. This has not blocked builds/tests, but it is noisy.

## Last Verification Performed

After the NVML rewrite:

```powershell
dotnet build .\windows\PicoFan.sln
dotnet test .\windows\PicoFan.sln
```

Results:

- build passed with 0 warnings and 0 errors
- tests passed: 30/30

There was an initial sandbox NuGet TLS/credential restore failure on `dotnet test`; rerunning outside the sandbox succeeded. This appears environmental, not a project failure.

Firmware was not rebuilt during the NVML handover work because the change was Windows-side only. Previous context indicated firmware build had passed before the NVML rewrite, but rerun it before a release bundle.

## Documents to Read First

For a new developer, read these in order:

1. `README.md`
2. `docs/setup-run-verify-guide.md`
3. `docs/validation.md`
4. `docs/protocol.md`
5. `docs/integration-test-guide.md`
6. `docs/nvml-verification.md`
7. `docs/future-todo.md`

The original design/implementation plan files were updated from NVAPI terminology to NVML, but they are still planning documents. Prefer the current code and current docs for exact behavior.

## Current Risks

The biggest remaining risks for unattended use:

1. Direct Pico GPIO PWM wiring
   Direct GPIO-to-fan PWM may not fail safely when Pico is unpowered or disconnected. Build and validate an open-drain/open-collector PWM interface before unattended use.

2. Hardware-in-the-loop coverage
   Automated tests use fake serial ports. They exercise real protocol and service logic, but they do not prove physical Pico/fan behavior.

3. Sensor binding fragility
   LibreHardwareMonitor sensor names/paths can change after driver, BIOS, hardware, or LHM changes. Required CPU/GPU missing now fails visibly, but unattended reliability still needs stable binding and alert review.

4. NVML manual override risk
   GPU fan override puts fans under software control. Any bug, service stall, permission problem, or driver behavior change can affect GPU cooling. Driver/default GPU cooling remains the safest baseline until the NVML path is validated on the actual machine.

5. Sleep/resume and crash recovery
   The service has release/reconnect behavior, but long soak testing across sleep/resume, service crash, Windows restart, and Pico unplug/replug is still needed.

6. Tray monitor only runs in user session
   Tray notifications do not appear before user logon. For unattended use, add Event Log alerts, Task Scheduler actions, or another watchdog channel.

## Recommended Next Work

Priority order:

1. Run hardware validation end-to-end
   Flash the Pico, wire the fans through the final hardware, install the service, apply config, and complete `docs/validation.md`.

2. Validate NVML on the target GPU
   Run `tools\verify-nvml.ps1`, then the elevated duty test while watching RPM/temp independently. Archive the result with the known-good version record.

3. Add open-drain/open-collector PWM hardware
   Update `docs/wiring.md` with the chosen circuit and verify fan behavior with Pico powered, reset, disconnected, and fully unpowered.

4. Add hardware-in-the-loop test scripts
   A useful next script would repeatedly stop/start service, unplug/replug Pico manually, apply config, request status, and collect JSONL/CLI evidence.

5. Improve sensor binding diagnostics
   Add a CLI command to list all LHM temperature sensor identifiers and names. Then allow exact binding in config for CPU/GPU, not only auto heuristics.

6. Add service watchdog/alerting outside tray
   Event Log entries exist, but unattended use needs an alert path independent of a logged-in tray app.

7. Harden NVML lifecycle further
   Consider a named mutex around GPU fan override to prevent competing controllers. Detect common third-party controllers and document that they must be disabled.

8. Add GPU emergency override behavior
   If GPU temp is above the configured overtemp threshold while NVML control is active, force 100% GPU fan before failing/releasing.

9. Add release-on-process-exit safety hook
   The controller disposes on DI disposal, but an explicit process-exit handler for GPU release would be a useful additional belt.

10. Package release artifacts
    The current build scripts publish self-contained executables. Add checksum generation and a release manifest that includes config ID, firmware hash, `nvml.dll` hash, LHM hashes, and test evidence paths.

## Change Rules for Future Development

Follow these rules to keep the system safe:

- Never add fake sensors to production registration.
- Never make GPU fan failure stop Pico CPU/case control.
- Never allow invalid config to replace the last valid config.
- Never let malformed serial input change fan duty or stored config.
- Always preserve conservative fallback duties.
- Always release NVML GPU fan override on stop/error/test completion where possible.
- Always run `dotnet build` and `dotnet test` after Windows changes.
- Run firmware build after firmware/protocol/config-payload changes.
- Re-run validation after changing pins, fan models, wiring, driver, LHM bundle, Windows version, firmware, or config.

## Useful Commands

Build and test:

```powershell
dotnet build .\windows\PicoFan.sln
dotnet test .\windows\PicoFan.sln
.\tools\build-firmware.ps1
```

Publish:

```powershell
.\tools\build-windows.ps1
```

Install service:

```powershell
.\tools\install-service.ps1 -Start
```

Install tray autostart:

```powershell
.\tools\install-tray-autostart.ps1
```

Collect diagnostics:

```powershell
.\tools\collect-diagnostics.ps1
```

Record validated versions:

```powershell
.\tools\record-known-good-versions.ps1
```

NVML verification:

```powershell
.\tools\verify-nvml.ps1
.\tools\verify-nvml.ps1 -RunDutyTest -Duty 40 -Seconds 10
```

## Handover State

At handover, the active codebase is Windows build/test clean with the NVML backend in place. The remaining work is mostly hardware validation, unattended-use hardening, and operational packaging rather than basic feature implementation.
