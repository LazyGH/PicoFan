# Pico Fan Controller — Detailed Codex Implementation Plan

**Purpose:** give Codex a concrete, implementation-oriented plan for building the Windows + Raspberry Pi Pico fan controller from the improved engineering design.

**Target reader:** Codex or another implementation agent working inside the repository.

**Important constraint:** this is not a vague architecture document. Treat every phase below as an ordered task list. Implement incrementally, keep tests passing, and do not broaden MVP scope.

---

## 0. Project Decisions Codex Must Preserve

Do **not** redesign these unless explicitly asked.

### 0.1 Accepted architecture

```text
Windows Service + CLI + Pico firmware

Windows Service:
  - .NET Worker Service hosted as Windows Service
  - runs as LocalSystem in MVP
  - owns hardware sensor polling
  - owns serial connection to Pico
  - owns NVIDIA GPU fan control
  - owns logs and Event Log reporting
  - exposes local named-pipe API to CLI

CLI:
  - talks only to Windows Service through named pipe
  - never opens Pico serial port directly
  - validates/applies config
  - shows status, sensors, fans, logs
  - tests/releases GPU fan control

Pico firmware:
  - final authority for CPU/case fan PWM
  - stores last valid CPU/case config
  - applies fan curves, hysteresis, ramp limiting, fallback logic
  - survives Windows failure through fallback duty
```

### 0.2 MVP includes

- Windows Service, no tray app.
- CLI.
- Local named-pipe IPC.
- LocalSystem service privilege.
- LibreHardwareMonitor sensor polling.
- Required CPU package and NVIDIA GPU temperature detection.
- Optional motherboard/RAM sensor binding.
- USB CDC ASCII key-value protocol.
- CRC32, sequence number, heartbeat, protocol version.
- Pico-side CPU/case fan control.
- 25 kHz PWM.
- Direct Pico GPIO-to-fan PWM wiring, with bench validation.
- Boot fallback, USB timeout fallback, sensor-failure fallback, over-temperature fallback.
- Hysteresis and ramp-rate limiting.
- Pico watchdog.
- Pico dual-slot config persistence.
- Windows config with explicit CLI apply.
- Configurable log folder.
- Event Log + rotating JSONL logs.
- NVIDIA GPU fan control enabled by default, capability-gated, releasable.
- Manual UF2 firmware update.
- Four-stage validation checklist.

### 0.3 MVP excludes

- Tray app.
- Direct service toast notifications.
- Web UI.
- Network API.
- Remote management.
- MSI/MSIX packaging.
- Automatic firmware flashing.
- Automatic config file-watch reload.
- PID fan control.
- Adaptive/ML fan control.
- RPM-dependent safety logic.
- Open-drain transistor PWM interface.
- Multi-machine support.

---

## 1. Implementation Ground Rules for Codex

### 1.1 Development style

Codex must follow this loop:

```text
1. Inspect existing files before editing.
2. Implement the smallest coherent slice.
3. Add or update tests for that slice.
4. Run the relevant tests/build.
5. Fix failures before continuing.
6. Record any intentionally deferred work in TODO comments or docs.
```

### 1.2 Safety rules

This project controls physical cooling hardware. Codex must not introduce unsafe shortcuts.

Mandatory rules:

- Never make missing RPM a fatal error.
- Never make GPU fan-control failure stop CPU/case Pico fan control.
- Never apply invalid config partially.
- Never allow service config mutation through a network port.
- Never let CLI directly own the Pico serial port.
- Never make Pico depend on Windows to keep CPU/case fans spinning.
- Never write Pico flash during normal telemetry or heartbeat.
- Never silently disable fallback duty.
- Never make GPU fan override irreversible; always keep a release path.
- Never add auto config reload in MVP.

### 1.3 Preferred stack

Use the following unless the repository already has a clear alternative:

```text
Windows:
  - .NET 10 LTS target: net10.0-windows
  - C#
  - Worker Service / BackgroundService
  - System.IO.Ports for serial
  - System.IO.Pipes for named pipe IPC
  - LibreHardwareMonitorLib for sensors
  - Tomlyn or a similarly maintained TOML library for config
  - Microsoft.Extensions.Logging + EventLog provider
  - xUnit for tests

Pico:
  - C++17 or compatible C++ for Pico SDK
  - Raspberry Pi Pico C/C++ SDK
  - CMake
  - USB CDC stdio or TinyUSB path appropriate to Pico SDK
  - hardware_pwm
  - hardware_watchdog
  - flash_range_erase / flash_range_program or equivalent SDK APIs
```

### 1.4 Output discipline

Codex should produce:

- source code;
- tests;
- example config;
- PowerShell install/uninstall scripts;
- protocol documentation;
- validation checklist;
- concise README updates.

Codex should not produce:

- unrelated UI;
- cloud service integration;
- telemetry upload;
- package installer beyond PowerShell scripts;
- rewritten architecture without instruction.

### 1.5 Important Info

The target board is Waveshare RP2040-Zero. It uses the RP2040 microcontroller, Type-C USB, 2 MB onboard flash, 264 KB SRAM, exposes RP2040 GPIOs in a compact layout, supports USB mass-storage style UF2 flashing, has hardware PWM support, and supports PIO state machines. The onboard WS2812 RGB LED is on **GP16**.

---

## 2. Target Repository Layout

Create or converge on this layout:

```text
pico-fan/
  README.md
  docs/
    design.md
    wiring.md
    protocol.md
    validation.md
    codex-implementation-plan.md
  config/
    config.example.toml
  shared/
    protocol/
      protocol-v1.md
      examples/
        telemetry.txt
        status.txt
        config.txt
  windows/
    PicoFan.sln
    PicoFan.Core/
      PicoFan.Core.csproj
      Config/
      Protocol/
      FanControl/
      Sensors/
      Status/
      Ipc/
    PicoFan.Service/
      PicoFan.Service.csproj
      Program.cs
      Worker.cs
      Services/
      Logging/
      Serial/
      Sensors/
      Gpu/
      Ipc/
    PicoFan.Cli/
      PicoFan.Cli.csproj
      Program.cs
      Commands/
    PicoFan.Nvapi/
      PicoFan.Nvapi.csproj
      NvapiClient.cs
      Native/
    PicoFan.Tests/
      PicoFan.Tests.csproj
      Config/
      Protocol/
      FanControl/
      Ipc/
  firmware/
    pico/
      CMakeLists.txt
      include/
        config.h
        crc32.h
        fan_control.h
        protocol.h
        pwm_outputs.h
        storage.h
        watchdog_wrap.h
      src/
        main.cpp
        crc32.cpp
        fan_control.cpp
        protocol.cpp
        pwm_outputs.cpp
        storage.cpp
        watchdog_wrap.cpp
        led_status.cpp
  tools/
    install-service.ps1
    uninstall-service.ps1
    collect-diagnostics.ps1
    build-windows.ps1
    build-firmware.ps1
```

---

## 3. Phase 1 — Repository Bootstrap

### Goal

Create the monorepo skeleton and basic build files without implementing hardware logic.

### Info

For now in the workspace, there are a pico example project `.\picofan_fw`, pico onboard RGB example program `.\WS2812-RGB-example`, and LibreHardwareMonitor `.\LibreHardwareMonitor.NET.10`. You can reuse them or create other new clean folders. .NET 10, Cmake, ninja and arm-none-eabi-gcc are installed in the environment. 

### Codex tasks

1. Create the directory structure in Section 2.
2. Create `windows/PicoFan.sln`.
3. Create projects:

```powershell
dotnet new classlib -n PicoFan.Core -o windows/PicoFan.Core
dotnet new worker   -n PicoFan.Service -o windows/PicoFan.Service
dotnet new console  -n PicoFan.Cli -o windows/PicoFan.Cli
dotnet new classlib -n PicoFan.Nvapi -o windows/PicoFan.Nvapi
dotnet new xunit    -n PicoFan.Tests -o windows/PicoFan.Tests
```

4. Add project references:

```text
Service -> Core, Nvapi
Cli     -> Core
Nvapi   -> Core if shared status DTOs are needed
Tests   -> Core, Service where practical, Nvapi only for pure abstractions
```

5. Create empty docs and example config.
6. Create firmware CMake skeleton.
7. Add `.gitignore` for .NET, CMake, build folders, logs, UF2 outputs.

### Acceptance criteria

```text
[ ] dotnet restore windows/PicoFan.sln succeeds.
[ ] dotnet build windows/PicoFan.sln succeeds.
[ ] dotnet test windows/PicoFan.sln succeeds with placeholder tests.
[ ] firmware/pico/CMakeLists.txt exists and configures a pico-fan target.
[ ] docs/protocol.md and shared/protocol/protocol-v1.md exist.
```

---

## 4. Phase 2 — Core Domain Model and Config Validation

### Goal

Implement the shared config model and validation before any service/firmware integration.

### Files to implement

```text
windows/PicoFan.Core/Config/
  CoolingConfig.cs
  PathConfig.cs
  ServiceTimingConfig.cs
  PicoTimingConfig.cs
  SensorBindingConfig.cs
  FanConfig.cs
  SafetyConfig.cs
  GpuFanControlConfig.cs
  LoggingConfig.cs
  ConfigLoader.cs
  ConfigValidator.cs
  ConfigValidationResult.cs
  ConfigDefaults.cs
```

### Config requirements

Support this TOML shape:

```toml
[paths]
config_path = "C:\\ProgramData\\PicoFan\\config.toml"
log_dir = "C:\\ProgramData\\PicoFan\\logs"

[service_timing]
sensor_poll_ms = 1000
telemetry_send_ms = 1000
serial_reconnect_ms = 2000
config_resend_after_connect = true

[pico_timing]
usb_timeout_ms = 5000
heartbeat_expect_ms = 1000
status_report_ms = 1000
control_tick_ms = 100
max_pwm_step_percent_per_second = 10

[sensors.cpu]
required = true
bind = "auto:cpu_package"
fallback = "max_cpu_core"

[sensors.gpu]
required = true
bind = "auto:nvidia_gpu_core"

[sensors.motherboard]
required = false
bind = "disabled"

[sensors.ram]
required = false
bind = "disabled"

[fan.cpu]
source = "max(cpu, motherboard)"
curve = [[35,25], [50,40], [70,70], [85,100]]
hysteresis_c = 2.0
min_duty_percent = 25
max_duty_percent = 100

[fan.case]
source = "max(gpu, motherboard)"
curve = [[35,25], [50,45], [70,75], [85,100]]
hysteresis_c = 2.0
min_duty_percent = 25
max_duty_percent = 100

[safety]
boot_duty_percent = 70
usb_timeout_duty_percent = 80
sensor_failure_duty_percent = 85
overtemp_duty_percent = 100
cpu_overtemp_c = 90
gpu_overtemp_c = 85
motherboard_overtemp_c = 75

[gpu_fan_control]
enabled = true
provider = "nvapi"
mode = "auto_curve"
require_capability_probe = true
restore_default_on_stop = true
restore_default_on_error = true
startup_delay_seconds = 20
update_ms = 2000
max_step_percent_per_update = 5
source = "gpu"
curve = [[35,25], [55,40], [70,65], [82,100]]
min_duty_percent = 25
max_duty_percent = 85

[logging]
level = "Information"
jsonl_max_file_mb = 20
jsonl_retained_files = 10
status_snapshot_interval_sec = 10
```

### Validation rules

Implement strict validation:

```text
Paths:
  - config_path may be absent if supplied by CLI/service startup.
  - log_dir must be absolute if present.

Timing:
  - sensor_poll_ms: 250..10000
  - telemetry_send_ms: 250..10000
  - serial_reconnect_ms: 500..30000
  - usb_timeout_ms must be > telemetry_send_ms * 2
  - control_tick_ms: 20..1000

Fan curves:
  - at least 2 points
  - temp values strictly increasing
  - temp range reasonable: -20..120 C
  - duty range: 0..100
  - practical min/max duty: min <= max
  - last duty should normally reach 100 for CPU/case fans; warn if not

Safety:
  - boot_duty_percent: 40..100
  - usb_timeout_duty_percent: 50..100
  - sensor_failure_duty_percent: 50..100
  - overtemp_duty_percent must be 100
  - cpu_overtemp_c: 70..110
  - gpu_overtemp_c: 70..100

GPU:
  - provider must be nvapi in MVP
  - mode must be auto_curve in MVP
  - max_duty_percent may be lower than 100, but overtemp path can command 100 when available

Expressions:
  - only identifiers cpu, gpu, motherboard, ram
  - only max(a,b,...) function
  - no arithmetic, variables, eval, dynamic code, nested unsupported functions
```

### Tests to create

```text
Config/ConfigLoaderTests.cs
Config/ConfigValidatorTests.cs
FanControl/SourceExpressionParserTests.cs
```

Test cases:

```text
[ ] Loads config.example.toml.
[ ] Rejects descending fan curve.
[ ] Rejects duty > 100.
[ ] Rejects unsupported source expression.
[ ] Accepts disabled optional sensors.
[ ] Rejects usb_timeout_ms <= telemetry_send_ms * 2.
[ ] Warns on CPU/case curve not reaching 100.
[ ] Accepts custom absolute log_dir.
```

### Acceptance criteria

```text
[ ] config/config.example.toml exists and validates.
[ ] Config validation returns structured errors/warnings.
[ ] dotnet test passes.
```

---

## 5. Phase 3 — Fan Curve and Source Expression Engine

### Goal

Implement deterministic fan-duty computation shared by service-side GPU fan logic and tests. Pico will later reimplement the small subset in C++.

### Files to implement

```text
windows/PicoFan.Core/FanControl/
  FanCurve.cs
  FanCurvePoint.cs
  FanCurveEvaluator.cs
  SourceExpression.cs
  SourceExpressionParser.cs
  TemperatureSnapshot.cs
  DutyLimiter.cs
  HysteresisController.cs
```

### Behavior

`FanCurveEvaluator`:

- linearly interpolates between points;
- clamps below first point to first duty;
- clamps above last point to last duty;
- outputs integer percentage duty 0..100.

`SourceExpressionParser`:

- supports `cpu`, `gpu`, `motherboard`, `ram`;
- supports `max(cpu, motherboard)` and longer argument lists;
- ignores missing optional sources if at least one source is available;
- returns `SourceUnavailable` if no usable source exists.

`HysteresisController`:

- avoids oscillation around curve thresholds;
- MVP can implement simple temperature deadband or duty deadband;
- must be deterministic and unit-tested.

`DutyLimiter`:

- applies ramp-rate limiting;
- input: previous duty, target duty, elapsed time, max step per second;
- output: next duty.

### Tests

```text
[ ] Curve interpolation at exact points.
[ ] Curve interpolation between points.
[ ] Curve clamps below and above range.
[ ] max(cpu,motherboard) ignores missing optional motherboard.
[ ] max(gpu,motherboard) fails if all sources missing.
[ ] Ramp limiter limits upward and downward changes.
[ ] Hysteresis prevents immediate flip-flop near boundary.
```

### Acceptance criteria

```text
[ ] Fan logic is pure and has no hardware dependencies.
[ ] All fan-control tests pass.
```

---

## 6. Phase 4 — Protocol v1 in C#

### Goal

Implement line-based protocol encode/decode and CRC32 in C#.

### Files to implement

```text
windows/PicoFan.Core/Protocol/
  ProtocolConstants.cs
  PacketKind.cs
  ProtocolPacket.cs
  TelemetryPacket.cs
  StatusPacket.cs
  AckPacket.cs
  ErrorPacket.cs
  ConfigChunkPacket.cs
  ProtocolEncoder.cs
  ProtocolDecoder.cs
  Crc32.cs
  SequenceTracker.cs
```

### Packet format

Use ASCII line-delimited key-value packets.

Every packet:

```text
<DIR> v=1 kind=<kind> seq=<uint32> ... crc=<8 uppercase hex>
```

Examples:

```text
PC2PICO v=1 kind=telemetry seq=1042 ms=123456 cpu=58.2 gpu=63.5 motherboard=41.0 ram=45.0 crc=ABCD1234
PICO2PC v=1 kind=status seq=1042 state=normal cpuDuty=42 caseDuty=47 lastRxMs=123456 configId=20260516-001 err=0 crc=91F02D44
PICO2PC v=1 kind=ack seq=1043 ok=1 err=0 crc=8E1171AC
```

### Encoding rules

- ASCII only.
- One packet per line.
- `crc` is calculated over the line content before ` crc=...`.
- CRC output uppercase hex, 8 characters.
- Stable key order for generated packets.
- Floats formatted invariant culture with one decimal or compact controlled format.
- Max line length constant, recommended 512 bytes for telemetry/status and larger bounded size for config chunks.

### Decoding rules

- reject non-ASCII;
- reject overlong lines;
- reject missing `v`, `kind`, `seq`, `crc`;
- reject unsupported version;
- reject unknown kind;
- reject invalid CRC;
- reject invalid numeric fields;
- reject duplicate sequence in appropriate direction;
- return structured error, not exceptions for normal malformed input.

### Config chunks

MVP may send Pico CPU/case config as compressed or compact payload later, but initial version should define the mechanism:

```text
PC2PICO v=1 kind=config seq=200 configId=abc chunk=1/3 payload=<base64url> crc=...
PC2PICO v=1 kind=config seq=201 configId=abc chunk=2/3 payload=<base64url> crc=...
PC2PICO v=1 kind=config seq=202 configId=abc chunk=3/3 payload=<base64url> crc=...
```

Use base64url or another ASCII-safe encoding. Keep chunks small enough for Pico parser limits.

### Tests

```text
[ ] Encoder emits stable line.
[ ] Decoder accepts valid telemetry.
[ ] Decoder rejects bad CRC.
[ ] Decoder rejects missing required field.
[ ] Decoder rejects non-ASCII.
[ ] Decoder rejects overlong line.
[ ] SequenceTracker rejects duplicate seq.
[ ] Config chunk packet validates chunk index/count.
```

### Acceptance criteria

```text
[ ] Protocol docs match implementation examples.
[ ] dotnet test passes.
```

---

## 7. Phase 5 — Pico Firmware Protocol Parser and PWM Safe Boot

### Goal

Bring up Pico firmware enough to set safe PWM and parse basic telemetry/status packets.

### Files to implement

```text
firmware/pico/include/
  protocol.h
  crc32.h
  pwm_outputs.h
  fan_control.h
  led_status.h

firmware/pico/src/
  main.cpp
  protocol.cpp
  crc32.cpp
  pwm_outputs.cpp
  fan_control.cpp
  led_status.cpp
```

### GPIO constants

Create explicit constants in `config.h`:

```cpp
#define CPU_FAN_PWM_GPIO  2
#define CASE_FAN_PWM_GPIO 3
#define PWM_FREQ_HZ       25000
#define BOOT_DUTY_PERCENT 70
#define USB_TIMEOUT_DUTY_PERCENT 80
#define SENSOR_FAILURE_DUTY_PERCENT 85
#define OVERTEMP_DUTY_PERCENT 100
```

Leave comments telling user to adjust GPIO pins before wiring.

### PWM behavior

At boot:

```text
1. initialize board/stdio as needed;
2. initialize PWM GPIOs immediately;
3. set CPU/case duty to 70%;
4. initialize LED status;
5. start main loop;
6. wait for telemetry/config without ever setting duty below safe defaults.
```

### Parser behavior

Implement minimal parser first:

- max line length;
- ASCII only;
- `v=1`;
- `kind=telemetry`, `kind=heartbeat`, `kind=status_request`;
- CRC32 verification;
- sequence duplicate handling;
- numeric bounds;
- send ACK/status.

### Timeout behavior

- track last valid telemetry time;
- if no valid telemetry for 5000 ms, set CPU/case duty to 80%;
- LED fast blink for timeout;
- when valid telemetry resumes, return to normal curve evaluation.

### Acceptance criteria

```text
[ ] Pico boots to 70% duty.
[ ] Pico builds UF2.
[ ] Pico accepts valid telemetry line.
[ ] Pico rejects bad CRC.
[ ] Pico enters 80% timeout fallback after 5 seconds without telemetry.
[ ] LED state reflects boot/waiting/normal/timeout.
```

---

## 8. Phase 6 — Windows Serial Loop with Fake Sensors

### Goal

Implement service serial communication before real sensor polling.

### Files to implement

```text
windows/PicoFan.Service/Serial/
  ISerialPort.cs
  SystemSerialPortAdapter.cs
  SerialConnectionOptions.cs
  SerialConnectionManager.cs
  PicoProtocolClient.cs

windows/PicoFan.Service/Services/
  CoolingControlWorker.cs
```

### Design

- Service owns serial port exclusively.
- Use `System.IO.Ports.SerialPort` or `BaseStream` wrappers.
- Serial loop handles reconnect every `serial_reconnect_ms`.
- Initial implementation can use configured COM port.
- Later add auto-detect if desired, but do not block MVP on auto-detect.

### Serial loop behavior

```text
Startup:
  - load config
  - open serial port
  - request Pico status
  - send config if available
  - start telemetry loop using fake snapshot

Normal:
  - send telemetry every telemetry_send_ms
  - read status/ack/error lines
  - update service state cache

Disconnect:
  - log warning
  - close/dispose port
  - retry after serial_reconnect_ms

Reconnect:
  - open port
  - request status
  - resend config
  - verify configId if available
  - resume telemetry
```

### Fake sensors

Create `ISensorProvider` and `FakeSensorProvider`:

```csharp
public interface ISensorProvider
{
    Task<TemperatureSnapshot> ReadAsync(CancellationToken ct);
}
```

Fake snapshot:

```text
cpu = 55.0
gpu = 60.0
motherboard = 40.0
ram = null
```

### Tests

Mock serial adapter:

```text
[ ] Serial manager sends telemetry line.
[ ] Serial manager handles ACK.
[ ] Serial manager marks disconnected on IOException.
[ ] Serial manager retries after failure.
```

### Acceptance criteria

```text
[ ] Service can run with fake sensors.
[ ] CLI status can later show last fake snapshot.
[ ] Pico receives telemetry and exits timeout fallback.
```

---

## 9. Phase 7 — Named Pipe IPC and CLI Skeleton

### Goal

Make the CLI talk to the service through named pipe.

### Files to implement

```text
windows/PicoFan.Core/Ipc/
  IpcRequest.cs
  IpcResponse.cs
  IpcCommand.cs
  IpcJsonSerializer.cs
  ServiceStatusDto.cs
  SensorStatusDto.cs
  FanStatusDto.cs
  GpuStatusDto.cs

windows/PicoFan.Service/Ipc/
  NamedPipeServer.cs
  IpcCommandHandler.cs
  PipeSecurityFactory.cs

windows/PicoFan.Cli/Commands/
  StatusCommand.cs
  SensorsCommand.cs
  FansCommand.cs
  ConfigCommand.cs
  PicoCommand.cs
  GpuCommand.cs
  LogsCommand.cs
```

### Pipe name

```text
PicoFanService
```

### IPC format

Use length-prefixed JSON messages or newline-delimited JSON. Prefer length-prefixed if implementing robustly; newline-delimited is acceptable for MVP if payloads are small and escaped JSON is handled correctly.

Request example:

```json
{"command":"status","args":{}}
```

Response example:

```json
{"ok":true,"data":{"serviceState":"Running","picoState":"Normal"},"error":null}
```

### Commands to implement first

```text
pico-coolctl status
pico-coolctl sensors
pico-coolctl fans
pico-coolctl pico status
```

Then implement mutation commands later.

### Security

- Read-only commands may be accessible to normal local user.
- Mutation commands require Administrator.
- No network sockets.
- Do not expose HTTP.

### Acceptance criteria

```text
[ ] Service starts named pipe server.
[ ] CLI status receives service status.
[ ] CLI exits with nonzero code if service unavailable.
[ ] Mutation commands are stubbed as NotImplemented or require admin.
[ ] Tests cover IPC serialization.
```

---

## 10. Phase 8 — Logging and Configurable Log Folder

### Goal

Implement Event Log + rotating JSONL logs with configurable log directory.

### Files to implement

```text
windows/PicoFan.Service/Logging/
  JsonlTelemetryLogger.cs
  LogRotationOptions.cs
  EventLogIds.cs
  LoggingSetup.cs
```

### Behavior

Event Log:

```text
- service start/stop
- serial disconnected/reconnected
- Pico timeout
- sensor failure
- GPU fan-control unavailable/failed/released
- config accepted/rejected
- over-temperature event
```

JSONL logs:

```text
- timestamp
- service state
- pico state
- sensor values
- fan duties
- serial packet errors
- configId
- GPU module status
```

Config:

```toml
[paths]
log_dir = "D:\\Logs\\PicoFan"

[logging]
level = "Information"
jsonl_max_file_mb = 20
jsonl_retained_files = 10
status_snapshot_interval_sec = 10
```

Fallback behavior:

- If custom log directory is invalid or inaccessible, write Event Log error.
- Do not crash the cooling loop solely because JSONL logging fails.
- Continue operating with Event Log only if possible.

### Acceptance criterias

```text
[ ] Logs are written to configured log_dir.
[ ] Log rotation works in tests with small max size.
[ ] Service events appear through ILogger/EventLog provider when installed.
[ ] Logging failure does not stop cooling control loop.
```

---

## 11. Phase 9 — LibreHardwareMonitor Sensor Provider

### Goal

Replace fake sensors with real sensor discovery and binding.

### Files to implement

```text
windows/PicoFan.Service/Sensors/
  LibreHardwareMonitorSensorProvider.cs
  SensorDiscoveryService.cs
  SensorBindingResolver.cs
  SensorReading.cs
  SensorRole.cs
  SensorSnapshotMapper.cs
```

### Required behavior

Use `LibreHardwareMonitorLib` to discover:

```text
CPU package temp or CPU core max fallback
NVIDIA GPU core temp
Optional motherboard temp
Optional RAM temp
Optional fan RPM
```

Discovery command output should show:

```text
Role candidate
Sensor identifier/path
Hardware name
Sensor name
Type
Current value
Required/optional relevance
```

Sensor binding config:

```toml
[sensors.cpu]
required = true
bind = "auto:cpu_package"
fallback = "max_cpu_core"

[sensors.gpu]
required = true
bind = "auto:nvidia_gpu_core"
```

### Missing sensor behavior

```text
Required CPU/GPU missing:
  - service status = Degraded
  - affected fan path uses sensor-failure fallback
  - log Event Log Warning/Error

Optional motherboard/RAM missing:
  - value = unknown
  - ignore in max() expression if other sources available
  - no fatal error

RPM missing:
  - status = UnknownNotConnected or Unsupported
  - not a failure
```

### CLI commands

```text
pico-coolctl sensors list
pico-coolctl sensors bind cpu "auto:cpu_package"
pico-coolctl sensors bind gpu "auto:nvidia_gpu_core"
pico-coolctl sensors bind motherboard "disabled"
pico-coolctl sensors test
```

For MVP, `sensors bind` may edit config file through service only if run as Administrator. If direct file editing is simpler, keep it explicit and document that `config apply` is still required.

### Acceptance criteria

```text
[ ] sensors list shows discovered sensor identifiers.
[ ] auto CPU package binding works or falls back to max CPU core.
[ ] auto NVIDIA GPU temperature binding works when available.
[ ] optional sensors can be disabled.
[ ] missing RPM is displayed as unknown, not error.
[ ] sensor failure triggers correct fallback state.
```

---

## 12. Phase 10 — Config Apply Path: CLI → Service → Pico

### Goal

Implement explicit config validation/apply and Pico ACK/reject handling.

### Data flow

```text
CLI config validate <path>
  -> load TOML
  -> run Core validation
  -> print errors/warnings

CLI config apply <path>
  -> require Administrator
  -> load TOML
  -> run Core validation
  -> send full config to service through named pipe
  -> service validates again
  -> service persists/copies if needed
  -> service builds Pico CPU/case config payload
  -> service sends config chunks to Pico
  -> Pico validates and ACKs or rejects
  -> service updates active config status only after Pico ACK
```

### Pico config payload

Do **not** send the whole Windows config to Pico. Send only CPU/case relevant config:

```json
{
  "configId":"20260517-001",
  "protocol":1,
  "picoTiming":{...},
  "safety":{...},
  "fans":{
    "cpu":{...},
    "case":{...}
  }
}
```

For MVP, this can be compact JSON encoded as base64url chunks, or a custom compact key-value payload. Keep parser complexity reasonable.

### Failure behavior

- CLI validation failure: do not contact service.
- Service validation failure: reject, previous config remains active.
- Pico rejection: previous Pico config remains active.
- Serial unavailable: service stores pending config and sends on reconnect only if already validated.
- No automatic file-watch reload.

### Tests

```text
[ ] Invalid config rejected by CLI.
[ ] Invalid config rejected by service.
[ ] Pico reject keeps previous configId.
[ ] Config apply requires admin.
[ ] Valid config updates service status after ACK.
```

### Acceptance criteria

```text
[ ] pico-coolctl config validate works.
[ ] pico-coolctl config apply works with service running.
[ ] previous config remains active on rejection.
[ ] configId is visible in CLI status.
```

---

## 13. Phase 11 — Pico Fan Curve, Hysteresis, Ramp Limiting, Safety

### Goal

Complete Pico local CPU/case control logic.

### Firmware files

```text
firmware/pico/include/fan_control.h
firmware/pico/src/fan_control.cpp
```

### State machine

```text
BootFallback:
  - duty = 70%
  - waiting for valid telemetry/config

Normal:
  - valid telemetry fresh
  - evaluate fan source expressions
  - evaluate fan curves
  - apply hysteresis
  - apply ramp limit

UsbTimeoutFallback:
  - no valid telemetry for 5000 ms
  - duty = 80%

SensorFailureFallback:
  - service marks required sensor unavailable or sends NaN/invalid status
  - duty = 85%

OverTempFallback:
  - cpu >= 90 or gpu >= 85 or motherboard >= 75
  - duty = 100%

ConfigRejected:
  - keep previous valid config
  - report error/status
```

### Rules

- Over-temperature has highest priority.
- Sensor-failure fallback outranks normal curve.
- USB timeout outranks normal curve.
- Boot fallback applies before first valid telemetry.
- Malformed packets never modify active control state.

### Acceptance criteria

```text
[ ] Firmware controls CPU/case fan independently.
[ ] source=max(cpu,motherboard) works.
[ ] optional missing source is ignored.
[ ] all-source-missing triggers sensor failure.
[ ] ramp limit caps duty change per second.
[ ] over-temp forces 100% duty.
[ ] malformed packet does not change duty.
```

---

## 14. Phase 12 — Pico Watchdog and Dual-Slot Flash Config Persistence

### Goal

Make Pico recover from firmware stalls and persist last valid CPU/case config safely.

### Watchdog

Implement wrapper:

```text
watchdog_init(timeout_ms)
watchdog_feed_after_successful_loop()
```

Feed the watchdog only after:

- serial processing returns;
- control tick returns;
- LED update returns;
- status handling does not detect fatal internal state.

### Flash storage

Data layout:

```text
Slot A:
  magic
  version
  generation
  configId
  payloadLength
  payload
  crc32

Slot B:
  magic
  version
  generation
  configId
  payloadLength
  payload
  crc32
```

Boot selection:

```text
If both valid -> use higher generation
If one valid -> use valid slot
If none valid -> use compiled defaults
```

Write flow:

```text
1. Validate config fully in RAM.
2. If configId equals active stored configId, do not write.
3. Select inactive slot.
4. Erase target sector.
5. Program candidate slot.
6. Read back and verify CRC.
7. Mark generation as latest by writing complete slot only after full payload ready.
8. Continue using active runtime config.
```

Do not write flash for:

- telemetry;
- heartbeat;
- status;
- repeated identical config;
- malformed config.

### Acceptance criteria

```text
[ ] Pico boots compiled defaults if no valid slot.
[ ] Pico loads valid higher-generation slot.
[ ] Corrupt slot is ignored.
[ ] Valid changed config is persisted.
[ ] Repeated same config does not write flash.
[ ] Watchdog reset returns to boot fallback.
```

---

## 15. Phase 13 — NVIDIA NVAPI GPU Fan Module

### Goal

Implement default-enabled, capability-gated NVIDIA GPU fan control.

### Files

```text
windows/PicoFan.Nvapi/
  INvidiaGpuFanController.cs
  NvapiGpuFanController.cs
  NvapiStatus.cs
  NvapiCapabilityResult.cs
  GpuFanState.cs
  Native/NvapiNative.cs

windows/PicoFan.Service/Gpu/
  GpuFanControlService.cs
  GpuFanCurveLoop.cs
```

### Interface

```csharp
public interface INvidiaGpuFanController
{
    Task<NvapiCapabilityResult> ProbeAsync(CancellationToken ct);
    Task<GpuFanState> GetStateAsync(CancellationToken ct);
    Task SetDutyAsync(int dutyPercent, CancellationToken ct);
    Task ReleaseAsync(CancellationToken ct);
}
```

### Required behavior

Config default:

```toml
[gpu_fan_control]
enabled = true
provider = "nvapi"
require_capability_probe = true
restore_default_on_stop = true
restore_default_on_error = true
startup_delay_seconds = 20
min_duty_percent = 25
max_duty_percent = 85
update_ms = 2000
max_step_percent_per_update = 5
```

Service behavior:

```text
Startup:
  - wait startup_delay_seconds
  - probe NVAPI
  - if unsupported, set module status Unsupported and do not retry aggressively
  - if supported, enter fan curve loop

Loop:
  - use GPU temp source
  - evaluate GPU fan curve
  - apply max_step_percent_per_update
  - set GPU fan duty

Failure:
  - release/default if possible
  - mark module Failed
  - log Event Log Error
  - do not stop Pico control loop

Shutdown/sleep/config disable:
  - call ReleaseAsync best-effort
```

### CLI commands

```text
pico-coolctl gpu status
pico-coolctl gpu test --duty 40 --seconds 10
pico-coolctl gpu release
```

Mutation commands require Administrator.

### Testing approach

Use fake implementation for most tests:

```text
FakeNvidiaGpuFanController
  - Probe returns Available/Unsupported/Failed based on test setup
  - SetDuty records values
  - Release records call count
```

Do not require real NVIDIA hardware for unit tests.

### Acceptance criteria

```text
[ ] Unsupported NVAPI does not fail service.
[ ] Failed set triggers release and module failure.
[ ] GPU test command works against fake implementation.
[ ] GPU release command calls release path.
[ ] Service stop calls release if configured.
[ ] GPU failure does not affect Pico telemetry loop.
```

---

## 16. Phase 14 — Installation, Service Recovery, Diagnostics Scripts

### Goal

Make installation repeatable on Windows 11.

### Files

```text
tools/install-service.ps1
tools/uninstall-service.ps1
tools/collect-diagnostics.ps1
tools/build-windows.ps1
tools/build-firmware.ps1
```

### install-service.ps1

Parameters:

```powershell
param(
  [string]$ServiceExe = ".\publish\PicoFan.Service.exe",
  [string]$ServiceName = "PicoFanService",
  [string]$DisplayName = "Pico Fan Service",
  [string]$ConfigPath = "C:\ProgramData\PicoFan\config.toml",
  [string]$LogPath = "C:\ProgramData\PicoFan\logs",
  [switch]$Start
)
```

Responsibilities:

- require Administrator;
- create ProgramData folder;
- copy example config if missing;
- create configurable log path;
- set ACLs:
  - Administrators: full control;
  - SYSTEM: full control;
  - Users: read for config, append/read for logs if appropriate;
- install service with `sc.exe create` or PowerShell service cmdlets;
- configure recovery:

```powershell
sc.exe failure PicoFanService reset= 86400 actions= restart/5000/restart/10000/restart/30000
sc.exe failureflag PicoFanService 1
```

- optionally start service;
- print next commands.

### uninstall-service.ps1

Responsibilities:

- require Administrator;
- call CLI/service GPU release if possible;
- stop service;
- delete service registration;
- preserve config/logs by default;
- support `-PurgeData`.

### collect-diagnostics.ps1

Collect:

```text
- service status
- Event Log entries from PicoFanService
- latest JSONL logs
- config file with sensitive fields redacted if any
- CLI status output
- Windows version
- dotnet --info
```

### Acceptance criteria

```text
[ ] install script creates config/log directories.
[ ] custom log path is supported.
[ ] service recovery is configured.
[ ] uninstall preserves data by default.
[ ] collect-diagnostics produces a zip or folder.
```

---

## 17. Phase 15 — Sleep, Resume, Shutdown, Reconnect Handling

### Goal

Handle common Windows lifecycle interruptions.

### Service lifecycle behavior

On service start:

```text
1. Load config.
2. Initialize logging.
3. Initialize sensor provider.
4. Initialize serial manager.
5. Start named pipe server.
6. Start GPU module after delay.
```

On sleep/hibernate/shutdown notification if implemented:

```text
1. Best-effort GPU release.
2. Stop telemetry loop.
3. Dispose serial cleanly.
4. Let Pico timeout fallback if still powered.
```

On resume:

```text
1. Reopen sensors.
2. Reopen serial.
3. Request Pico status.
4. Verify protocol version.
5. Resend current config.
6. Verify configId.
7. Resume telemetry.
8. Re-probe NVAPI before GPU control.
```

If direct OS power-event hooks are not implemented in MVP, ensure the reconnect loop still recovers after resume.

### Acceptance criteria

```text
[ ] unplug/replug Pico recovers.
[ ] serial exceptions do not crash service.
[ ] reconnect resends config.
[ ] service stop calls GPU release.
[ ] service restart resumes telemetry.
```

---

## 18. Phase 16 — Documentation and Validation Checklists

### docs/wiring.md

Must include:

- direct wiring constraint;
- warning not to connect 12 V to Pico;
- common ground requirement;
- PWM GPIO pin mapping;
- optional tach/RPM behavior;
- bench validation before PC installation.

### docs/protocol.md and shared/protocol/protocol-v1.md

Must include:

- packet format;
- CRC calculation definition;
- sequence number behavior;
- packet type definitions;
- examples;
- parser limits;
- error codes.

### docs/validation.md

Must include four validation stages:

```text
Stage A — Firmware bench test
Stage B — Windows service dry run
Stage C — Integrated safety test
Stage D — GPU module test
```

Include the exact checkboxes from the improved engineering plan.

### README.md

Must include:

- project purpose;
- warning about physical cooling risk;
- quick build commands;
- quick install commands;
- status command examples;
- MVP limitations.

### Acceptance criteria

```text
[ ] README explains hardware risk.
[ ] wiring doc explicitly warns against fan 12 V -> Pico.
[ ] validation doc has checkboxes.
[ ] protocol doc matches code examples.
```

---

## 19. Detailed Build Commands

### Windows build

```powershell
cd windows
dotnet restore .\PicoFan.sln
dotnet build .\PicoFan.sln -c Release
dotnet test .\PicoFan.sln -c Release
```

Publish service:

```powershell
dotnet publish .\PicoFan.Service\PicoFan.Service.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  /p:PublishSingleFile=true `
  /p:EnableCompressionInSingleFile=true `
  -o .\publish\service
```

Publish CLI:

```powershell
dotnet publish .\PicoFan.Cli\PicoFan.Cli.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  /p:PublishSingleFile=true `
  -o .\publish\cli
```

### Firmware build

Example; adjust to local Pico SDK setup:

```powershell
cd firmware\pico
mkdir build
cd build
cmake .. -G "NMake Makefiles" -DPICO_BOARD=pico
cmake --build . --config Release
```

Expected output:

```text
pico-fan.uf2
```

---

## 20. Suggested Codex Task Prompts

Use these prompts sequentially. Do not ask Codex to implement the whole project in one step.

### Prompt 1 — Bootstrap

```text
Create the repository skeleton for the Pico Fan Controller according to docs/codex-implementation-plan.md sections 2 and 3. Create the .NET solution with Core, Service, Cli, Nvapi, and Tests projects. Add project references. Add placeholder firmware CMake project. Add config/config.example.toml. Make dotnet build and dotnet test pass. Do not implement hardware logic yet.
```

### Prompt 2 — Config model

```text
Implement the TOML config model and strict validator in PicoFan.Core according to Phase 2 of docs/codex-implementation-plan.md. Add tests for valid config, invalid fan curves, timing bounds, source expressions, and custom log_dir. Make config/config.example.toml validate. Run dotnet test.
```

### Prompt 3 — Fan curve engine

```text
Implement fan curve evaluation, max() source expression parsing, missing-source behavior, hysteresis, and ramp limiting in PicoFan.Core according to Phase 3. Add unit tests for interpolation, clamping, missing optional sources, all-source-missing failure, hysteresis, and ramp limiting. Run dotnet test.
```

### Prompt 4 — Protocol C#

```text
Implement protocol-v1 C# encoder/decoder and CRC32 in PicoFan.Core according to Phase 4. Use ASCII key-value line packets with v, kind, seq, and crc. Add tests for valid packets, bad CRC, non-ASCII, overlong lines, unknown kind, and duplicate seq. Update docs/protocol.md examples to match generated output. Run dotnet test.
```

### Prompt 5 — Pico safe boot

```text
Implement initial Pico firmware for 25 kHz PWM safe boot and protocol parsing according to Phase 5. On boot set CPU/case PWM to 70%. Parse valid telemetry packets and reject bad CRC. Enter 80% fallback after 5 seconds without valid telemetry. Add LED blink state handling. Keep code small and documented.
```

### Prompt 6 — Service serial loop with fake sensors

```text
Implement the Windows Service serial connection manager and telemetry loop using a fake sensor provider according to Phase 6. The service must own the serial port, reconnect on failure, send telemetry every configured interval, parse Pico status/ACK lines, and keep an in-memory service status snapshot. Add mock serial tests. Run dotnet test.
```

### Prompt 7 — Named pipe CLI

```text
Implement named-pipe IPC and CLI status commands according to Phase 7. CLI must not open the serial port. Implement status, sensors, fans, and pico status read-only commands. Use structured JSON request/response over the named pipe. Add IPC serialization tests and service-unavailable CLI behavior.
```

### Prompt 8 — Logging

```text
Implement Event Log integration and rotating JSONL logging with configurable log_dir according to Phase 8. Logging failure must not stop cooling control. Add tests for JSONL rotation using a temporary directory. Update config.example.toml and README.
```

### Prompt 9 — Real sensors

```text
Implement LibreHardwareMonitorLib sensor discovery and binding according to Phase 9. Support CPU package auto binding, max CPU core fallback, NVIDIA GPU temperature auto binding, disabled optional sensors, and RPM unknown status. Add CLI sensors list/test/bind behavior where practical. Missing RPM must not be an error.
```

### Prompt 10 — Config apply path

```text
Implement explicit config validate/apply flow according to Phase 10. CLI validates first, service validates again, service sends only Pico-relevant config to Pico in chunks, and previous valid config remains active on rejection. Config apply requires Administrator. Add tests for rejection and configId behavior.
```

### Prompt 11 — Pico complete fan control

```text
Complete Pico local fan control according to Phase 11. Implement CPU/case source expressions, fan curves, hysteresis, ramp limiting, USB timeout fallback, sensor failure fallback, over-temperature fallback, malformed-packet safety, and status reporting. Over-temperature must force 100% duty.
```

### Prompt 12 — Pico watchdog and flash

```text
Implement Pico watchdog and dual-slot flash persistence according to Phase 12. Persist only changed valid CPU/case config, never telemetry. Use CRC/generation slot selection. Add internal tests or host-side testable logic where practical.
```

### Prompt 13 — NVAPI module

```text
Implement NVIDIA GPU fan-control abstraction according to Phase 13. The module is enabled by default but capability-gated. Unsupported/failing NVAPI must not stop the service or Pico control loop. Implement gpu status/test/release commands with Administrator requirement for mutation. Use fake controller for unit tests.
```

### Prompt 14 — Install scripts

```text
Implement install-service.ps1, uninstall-service.ps1, collect-diagnostics.ps1, build-windows.ps1, and build-firmware.ps1 according to Phase 14. Support custom log path. Configure service recovery. Preserve config/logs by default on uninstall. Add README usage.
```

### Prompt 15 — Final validation docs

```text
Update docs/wiring.md, docs/protocol.md, docs/validation.md, and README.md according to Phase 16. Include physical safety warnings, protocol examples, and full validation checklists. Ensure code, config examples, and docs are consistent.
```

---

## 21. MVP Validation Gate

Do not declare MVP complete until all of these pass.

### Stage A — Firmware bench test

```text
[ ] Pico boots and immediately sets 70% duty.
[ ] PWM frequency is 25 kHz.
[ ] 25% duty visibly changes fan behavior.
[ ] 50% duty visibly changes fan behavior.
[ ] 75% duty visibly changes fan behavior.
[ ] 100% duty visibly changes fan behavior.
[ ] USB timeout after 5 s moves fans to 80%.
[ ] Bad CRC packet is rejected.
[ ] Malformed line is rejected.
[ ] Duplicate seq is ignored.
[ ] LED states match firmware state.
```

### Stage B — Windows service dry run

```text
[ ] Service installs successfully.
[ ] Service runs as LocalSystem.
[ ] Service starts after boot.
[ ] LibreHardwareMonitor sensors are visible.
[ ] CPU sensor binding works.
[ ] GPU sensor binding works.
[ ] Optional motherboard/RAM sensors can be disabled or bound.
[ ] CLI status works through named pipe.
[ ] Config validate works.
[ ] Config apply works.
[ ] Event Log receives service events.
[ ] JSONL logs are written to configured log folder.
```

### Stage C — Integrated safety test

```text
[ ] Stop service -> Pico falls back to 80%.
[ ] Kill service process -> Windows restarts service.
[ ] Unplug/replug Pico -> service reconnects and resends config.
[ ] Sleep/resume -> service performs full re-handshake.
[ ] Invalid config -> previous valid config remains active.
[ ] Simulated sensor failure -> 85% fallback.
[ ] Simulated over-temperature -> 100% duty.
[ ] Missing RPM -> status unknown, not error.
```

### Stage D — GPU module test

```text
[ ] NVAPI probe reports Available/Unsupported/Failed clearly.
[ ] If supported, gpu test --duty 40 --seconds 10 works.
[ ] gpu release restores/defaults driver fan behavior.
[ ] GPU fan-control failure does not stop CPU/case Pico control.
[ ] GPU module logs capability and errors.
[ ] Service stop attempts GPU fan release.
```

---

## 22. Reference Links for Codex

Use official or primary references first.

```text
.NET Worker Services:
https://learn.microsoft.com/en-us/dotnet/core/extensions/workers

Create Windows Service using BackgroundService:
https://learn.microsoft.com/en-us/dotnet/core/extensions/windows-service

.NET lifecycle / support:
https://learn.microsoft.com/en-us/lifecycle/products/microsoft-net-and-net-core

System.IO.Ports SerialPort:
https://learn.microsoft.com/en-us/dotnet/api/system.io.ports.serialport

NamedPipeServerStream:
https://learn.microsoft.com/en-us/dotnet/api/system.io.pipes.namedpipeserverstream

LibreHardwareMonitor:
https://github.com/LibreHardwareMonitor/LibreHardwareMonitor

NVIDIA NVAPI GPU Cooler Interface:
https://docs.nvidia.com/nvapi/group__gpucooler.html

Waveshare RP2040-Zero documentation (Chinese): 
https://www.waveshare.net/wiki/RP2040-Zero

Raspberry Pi Pico SDK hardware APIs:
https://www.raspberrypi.com/documentation/pico-sdk/hardware.html

Raspberry Pi Pico C/C++ SDK PDF:
https://pip.raspberrypi.com/documents/RP-009085-KB-raspberry-pi-pico-c-sdk.pdf

Noctua 4-pin PWM fan guide:
https://www.noctua.at/en/support/faqs/microcontroller-guide-pwm-setup-and-rpm-monitoring

Noctua PWM white paper:
https://cdn.noctua.at/media/Noctua_PWM_specifications_white_paper.pdf

Tomlyn TOML parser:
https://github.com/xoofx/Tomlyn
```

---

## 23. Final Instruction to Codex

Build this project in small verified increments. The correct implementation is not the one with the most features; it is the one that keeps the fans in a conservative safe state whenever software, USB, config, sensors, or GPU fan control becomes uncertain.
