# Pico-Based PC Cooling Controller — Improved Engineering Plan

**Project goal:** build a long-term stable Windows + Raspberry Pi Pico cooling-control system. Windows reads hardware sensors and sends telemetry to the Pico over USB CDC/serial. The Pico independently controls CPU and case fan PWM. The Windows side also controls NVIDIA GPU fan speed through NVAPI when supported.

**Baseline:** this plan refines the original function design: Windows .NET component, Pico C++ firmware, USB CDC/serial protocol, sequence numbers, CRC/checksum, heartbeat, version field, independent config update package, fan curves stored on Pico, hysteresis, ramp-rate limiting, fallback duty, watchdog, boot defaults, malformed-packet handling, and ACK/status behavior.

---

## 1. Final MVP Decisions

### 1.1 Application split

Use **Windows Service + CLI only**.

No tray app in MVP.

Components:

```text
Windows Service
  - Runs automatically after boot
  - Runs as LocalSystem
  - Owns hardware sensor polling
  - Owns serial connection to Pico
  - Owns NVIDIA GPU fan-control module
  - Owns logging and Event Log reporting
  - Exposes local named-pipe API to CLI

CLI
  - Reads status
  - Lists/binds sensors
  - Validates/applies config
  - Tests GPU fan control
  - Releases GPU fan override
  - Requests Pico reconnect/status

Pico firmware
  - Final authority for CPU/case fan PWM
  - Stores last valid CPU/case config
  - Applies fan curves, hysteresis, ramp limiting, fallback logic
  - Survives Windows failure through fallback duty
```

Rationale: the system is intended to run unattended. A Windows Service is the correct control process; a tray app would introduce GUI-session dependency.

---

### 1.2 Control authority

The **Pico is the final authority** for CPU and case fan PWM.

Windows sends:

- telemetry values;
- validated config updates;
- heartbeat/status requests.

Windows does **not** directly command CPU/case PWM during normal operation. The Pico computes CPU/case fan duty locally from stored config and current telemetry.

Exception: a protected manual test mode may be added later, but not required for MVP.

---

### 1.3 NVIDIA GPU fan control

NVIDIA GPU fan control is **included in MVP** and **enabled by default**, but it is capability-gated.

MVP behavior:

- Service attempts NVAPI capability probe at startup.
- If supported, service controls GPU fan from Windows-side GPU fan curve.
- If unsupported, partially supported, or failed, only the GPU fan-control module is disabled.
- CPU/case fan control continues normally through Pico.
- GPU fan override must be releasable by CLI.
- On service stop, config disable, error, shutdown, or sleep entry, the service attempts to restore/release GPU fan control to driver/default behavior.

Default config:

```toml
[gpu_fan_control]
enabled = true
provider = "nvapi"
mode = "auto_curve"
require_capability_probe = true
restore_default_on_stop = true
restore_default_on_error = true
startup_delay_seconds = 20
min_duty_percent = 25
max_duty_percent = 85
update_ms = 2000
max_step_percent_per_update = 5
source = "gpu"
curve = [[35,25], [55,40], [70,65], [82,100]]
```

If GPU fan control fails:

```text
NVAPI init fails
  -> CPU/case fan control continues
  -> GPU fan control = Unsupported/Failed
  -> log warning/error

GPU temp read works but fan set fails
  -> use GPU temperature for case fan source if available
  -> do not override GPU fan

GPU fan set initially works but later fails
  -> attempt release/default restore
  -> disable GPU module
  -> CPU/case fan control continues
```

---

## 2. Hardware Design

### 2.1 Physical fan control layout

There are two controlled external fans:

- CPU fan;
- case fan.

Fans are powered by PC motherboard/PSU fan power, not by Pico.

The Pico supplies PWM control only.

### 2.2 Board facts

The target board is Waveshare RP2040-Zero. It uses the RP2040 microcontroller, Type-C USB, 2 MB onboard flash, 264 KB SRAM, exposes RP2040 GPIOs in a compact layout, supports USB mass-storage style UF2 flashing, has hardware PWM support, and supports PIO state machines. The onboard WS2812 RGB LED is on **GP16**.

### 2.3 Accepted pin assignment

| Function               | RP2040-Zero pin | Direction                       | Notes                                             |
| ---------------------- | --------------: | ------------------------------- | ------------------------------------------------- |
| CPU fan PWM control    |            GP29 | output                          | Direct GPIO-to-fan PWM wire; 25 kHz hardware PWM. |
| Case fan PWM control   |            GP28 | output                          | Direct GPIO-to-fan PWM wire; 25 kHz hardware PWM. |
| Onboard RGB status LED |            GP16 | output                          | WS2812 DIN. Occupied pin. Do not use for fans.    |
| USB CDC serial         |      USB Type-C | bidirectional                   | Windows telemetry/config/status channel.          |
| GND                    |             GND | common reference                | Must share ground with PC fan power side.         |
| Fan 12 V power         |        Not Pico | external                        | Fan power remains motherboard/PSU supplied.       |
| Fan tach/RPM           |        optional | input elsewhere or disconnected | Missing RPM is valid and shown as unknown.        |

GP29 and GP28 are selected as default fan PWM outputs because they are adjacent, exposed, easy to wire, and do not conflict with the onboard WS2812 LED. Both fans need the same PWM frequency, so using adjacent PWM-capable GPIOs is acceptable as long as duty levels remain independently controlled.

### 2.4 Direct wiring constraint

The preferred electrical design would use an open-drain/open-collector transistor or MOSFET stage. However, the accepted MVP constraint is:

> Only Pico, wires, USB cable, fans, and existing PC fan headers are available. Therefore, the fan PWM wire will connect directly to a Pico GPIO pin.

This is allowed for MVP with a strict bench-validation requirement.

Per fan:

```text
Fan 12 V power  -> motherboard/PSU fan power
Fan ground      -> shared PC/Pico ground
Fan PWM input   -> Pico GPIO PWM output
Fan tach/RPM    -> optional / likely disconnected
```

Hard safety rules:

- Never connect fan 12 V to Pico.
- Never connect Pico GPIO, 3V3, VSYS, or VBUS to the fan 12 V line.
- Pico and PC/fan ground must be common.
- Treat direct GPIO PWM as fan-model-dependent.
- Bench-test before installation in the PC case.

### 2.5 PWM signal

Firmware target:

```text
PWM frequency: 25 kHz
Duty range: 0–100%, but config should enforce practical minimums
Logic level: Pico 3.3 V GPIO output
```

Bench validation must test:

```text
25% duty
50% duty
75% duty
100% duty
USB timeout fallback
Pico reboot fallback
```

### 2.6 RPM monitoring

RPM monitoring is optional.

Because one motherboard header may power multiple fans and tach/RPM may be disconnected, missing RPM must not be treated as a failure.

Status model:

```text
FanRpmStatus =
  UnknownNotConnected
  Unsupported
  PresentValid
  PresentInvalid
```

Rules:

- `RPM: unknown` is valid.
- Missing RPM must not block service startup.
- Missing RPM must not block Pico control.
- Missing RPM must not trigger safety fallback by itself.
- Temperature and telemetry freshness are the safety inputs.

---

## 3. Windows Software Design

### 3.1 Windows Service

Project: `PicoCooling.Service`

Runtime model:

- .NET Worker Service hosted as Windows Service.
- Runs as `LocalSystem` in MVP.
- Starts automatically at boot.
- Owns serial port exclusively.
- Owns sensor polling.
- Owns GPU fan control.
- Owns logs.
- Exposes local named-pipe API for CLI.

Security constraints:

- No network API.
- No remote control.
- Config mutation requires Administrator.
- Config file writable only by Administrators.
- Read-only status may be accessible to normal local user.
- Logs must not include unnecessary personal data.

### 3.2 Service recovery policy

Configure Windows Service Control Manager recovery actions:

```powershell
sc.exe failure PicoCoolingService reset= 86400 actions= restart/5000/restart/10000/restart/30000
sc.exe failureflag PicoCoolingService 1
```

Policy:

```text
First crash  -> restart after 5 s
Second crash -> restart after 10 s
Third crash  -> restart after 30 s
Failure counter reset -> 24 h
```

Pico fallback covers any gap while the service is down.

### 3.3 Service timing

Default timing:

```toml
[service_timing]
sensor_poll_ms = 1000
telemetry_send_ms = 1000
serial_reconnect_ms = 2000
config_resend_after_connect = true

[gpu_fan_control]
update_ms = 2000
max_step_percent_per_update = 5
```

### 3.4 Sensor polling

Use `LibreHardwareMonitorLib`.

Sensor categories:

```text
Required:
  - CPU package temperature or CPU core max fallback
  - NVIDIA GPU temperature

Optional:
  - motherboard temperature
  - RAM temperature
  - fan RPM, if available
```

Use explicit binding with auto-discovery assistance.

CLI flow:

```powershell
pico-coolctl sensors list
pico-coolctl sensors bind cpu "auto:cpu_package"
pico-coolctl sensors bind gpu "auto:nvidia_gpu_core"
pico-coolctl sensors bind motherboard "/lpc/.../temperature/1"
pico-coolctl sensors test
```

Config model:

```toml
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
```

Sensor failure behavior:

```text
Required CPU/GPU source unavailable
  -> sensor-failure fallback for affected fan logic
  -> log Event Log Warning/Error

Optional source unavailable
  -> ignore optional source
  -> status shows unknown/disabled
```

### 3.5 Named-pipe CLI API

The CLI must not open the Pico serial port directly.

Only the service owns serial.

CLI communicates with the service through local ACL-protected named pipe.

CLI commands:

```text
pico-coolctl status
pico-coolctl sensors
pico-coolctl sensors list
pico-coolctl sensors bind <role> <sensor>
pico-coolctl fans
pico-coolctl config validate <path>
pico-coolctl config apply <path>
pico-coolctl pico status
pico-coolctl pico reconnect
pico-coolctl gpu status
pico-coolctl gpu test --duty 40 --seconds 10
pico-coolctl gpu release
pico-coolctl logs recent
```

Access policy:

```text
Allowed for normal local user:
  - status
  - sensors
  - fans
  - logs recent

Requires Administrator:
  - config apply
  - gpu test
  - gpu release
  - pico reconnect
  - service install/uninstall
```

### 3.6 Windows notifications

No direct Windows toast notifications in MVP.

MVP reporting:

```text
Critical state -> Windows Event Log Error + JSONL log
Recoverable warning -> Windows Event Log Warning + JSONL log
Routine status -> JSONL log only
User inspection -> pico-coolctl status
```

Optional Phase 2:

```text
PicoCoolingNotifier.exe
  - runs in user session
  - subscribes to service status
  - shows toast notifications
  - has no cooling authority
```

---

## 4. Pico Firmware Design

### 4.1 Firmware responsibilities

Project: `firmware/pico`

Responsibilities:

- Configure PWM GPIOs immediately at boot.
- Set boot-safe duty before waiting for Windows telemetry.
- Parse USB CDC line protocol.
- Validate version, sequence number, CRC32, and packet type.
- Reject malformed packets.
- Send ACK/status packets.
- Store last valid CPU/case config.
- Evaluate fan curves locally.
- Apply hysteresis and ramp-rate limiting.
- Detect telemetry timeout.
- Enter fallback duty on timeout/failure.
- Use watchdog.
- Report firmware version, protocol version, build date, and active config ID.

### 4.2 Pico timing

Default timing:

```toml
[pico_timing]
usb_timeout_ms = 5000
heartbeat_expect_ms = 1000
status_report_ms = 1000
control_tick_ms = 100
max_pwm_step_percent_per_second = 10
```

### 4.3 Boot and fallback behavior

Fallback table:

| Failure class | CPU fan | Case fan | NVIDIA GPU fan | User reporting |
|---|---:|---:|---|---|
| Pico boot before telemetry | 70% | 70% | unchanged | no |
| Windows service not running / USB timeout | 80% | 80% | release/default if possible from Windows | Event Log when service notices |
| Malformed packet / CRC failure | keep last valid for 5 s, then 80% | keep last valid for 5 s, then 80% | unchanged unless GPU module error | log repeated errors |
| Sensor read failure | 85% | 85% | release/default if possible | Event Log Error |
| Pico watchdog reboot | boot 70%, then normal after telemetry | boot 70%, then normal after telemetry | Windows handles separately | log if repeated |
| Over-temperature | 100% | 100% | 100% if GPU module available, else driver/default | Event Log Error |
| Config invalid | reject; keep previous valid | reject; keep previous valid | keep previous or release | Event Log Warning/Error |

Safety defaults:

```toml
[safety]
boot_duty_percent = 70
usb_timeout_duty_percent = 80
sensor_failure_duty_percent = 85
overtemp_duty_percent = 100
cpu_overtemp_c = 90
gpu_overtemp_c = 85
motherboard_overtemp_c = 75
```

### 4.4 Watchdog

Enable Pico watchdog after boot initialization.

Rules:

- Watchdog is fed only after the main loop successfully executes core tasks.
- If firmware stalls, watchdog reset returns fans to boot-safe duty.
- On reboot, firmware reports reset reason if available.

### 4.5 LED state indicator

#### 4.5.1 Implementation rules

- Use the onboard WS2812 on **GP16**.
- Use PIO, not bit-banged timing.
- Use `pio0`, state machine `0`, and 800 kHz by default.
- Use low or medium brightness only.
- Keep normal diagnostic brightness roughly in the `0..32` range per RGB channel.
- LED update must be non-critical; fan safety must never wait on LED animation.
- LED update cadence should be bounded, for example 10–20 Hz maximum.
- If the PIO LED driver fails, continue fan control and report LED failure in status/logs if possible.
- RGB LED Code reference: `.\WS2812-RGB-example`

#### 4.5.2 Color-state table

| State visible to firmware                |   RGB value | Color            | Pattern                | Fan behavior                               |
| ---------------------------------------- | ----------: | ---------------- | ---------------------- | ------------------------------------------ |
| Firmware not running / unpowered         |   `(0,0,0)` | Off              | Off                    | Unknown / no firmware.                     |
| Boot fallback / waiting telemetry        |  `(0,0,16)` | Dim blue         | Slow blink, 1 Hz       | CPU/case fans at 70%.                      |
| Normal control                           |  `(0,16,0)` | Dim green        | Solid                  | Fan curves active.                         |
| Config apply in progress                 | `(0,16,16)` | Dim cyan         | Slow pulse             | Continue previous valid config until ACK.  |
| Config rejected / malformed packet burst | `(24,16,0)` | Dim yellow       | Double flash every 2 s | Previous valid config remains active.      |
| USB timeout fallback                     |  `(24,8,0)` | Dim amber/orange | Fast blink, 4 Hz       | CPU/case fans at 80%.                      |
| Sensor-failure fallback                  | `(16,0,16)` | Dim purple       | Blink, 2 Hz            | CPU/case fans at 85%.                      |
| Over-temperature fallback                |  `(32,0,0)` | Medium red       | Very fast blink, 8 Hz  | CPU/case fans at 100%.                     |
| Watchdog/internal fault marker           | `(24,0,12)` | Dim magenta      | Triple flash every 2 s | Boot fallback, then normal after recovery. |

#### 4.5.3 Suggested LED wrapper API

```cpp
enum class LedState {
    Off,
    BootWaitingTelemetry,
    Normal,
    ConfigApplying,
    ConfigRejected,
    UsbTimeoutFallback,
    SensorFailureFallback,
    OverTempFallback,
    WatchdogRecovered
};

void status_led_init();
void status_led_set_rgb(uint8_t r, uint8_t g, uint8_t b);
void status_led_task(uint32_t now_ms, LedState state);
```

The wrapper should translate state to color/pattern. Other firmware modules should not push raw WS2812 pixels directly.

---

## 5. USB Serial Protocol

### 5.1 Protocol format

Use ASCII line-delimited key-value packets.

Do not use JSON or binary in MVP.

Every packet includes:

```text
v     -> protocol version
kind  -> packet type
seq   -> sequence number
crc   -> CRC32 of packet content before crc field
```

Example telemetry packet:

```text
PC2PICO v=1 kind=telemetry seq=1042 ms=123456 cpu=58.2 gpu=63.5 motherboard=41.0 ram=45.0 crc=ABCD1234
```

Example Pico status packet:

```text
PICO2PC v=1 kind=status seq=1042 state=normal cpuDuty=42 caseDuty=47 lastRxMs=123456 configId=20260516-001 err=0 crc=91F02D44
```

Example config packet:

```text
PC2PICO v=1 kind=config seq=1043 configId=20260516-001 chunk=1/3 payload=... crc=...
```

Example ACK:

```text
PICO2PC v=1 kind=ack seq=1043 ok=1 err=0 crc=...
```

### 5.2 Parser rules

Pico parser must enforce:

- maximum line length;
- ASCII only;
- supported protocol version;
- known packet kind;
- valid sequence number;
- duplicate sequence rejection;
- CRC32 verification;
- numeric bounds checking;
- payload size limits;
- config validation before apply.

Malformed packets must be rejected without changing active config or duty.

### 5.3 Packet types

```text
PC -> Pico:
  - telemetry
  - heartbeat
  - config
  - status_request

Pico -> PC:
  - status
  - ack
  - error
```

---

## 6. Config Model

### 6.1 Config ownership

Use dual storage with Pico runtime authority.

Ownership:

```text
Windows config file
  - human-editable source of truth
  - stored by default at C:\ProgramData\PicoCooling\config.toml
  - applied explicitly through CLI

Pico config
  - last valid CPU/case fan config
  - used for runtime fan control
  - stored in dual-slot flash

GPU config
  - Windows-only
  - not stored on Pico
  - executed by Windows Service through NVAPI
```

### 6.2 Config reload policy

No automatic file-watch reload in MVP.

Apply flow:

```powershell
pico-coolctl config validate C:\ProgramData\PicoCooling\config.toml
pico-coolctl config apply C:\ProgramData\PicoCooling\config.toml
pico-coolctl status
```

Validation layers:

```text
CLI validates file
Service validates received config
Pico validates safety-critical config
Pico ACKs or rejects config
Previous valid config remains active on rejection
```

### 6.3 Example config

```toml
[paths]
config_path = "C:\\ProgramData\\PicoCooling\\config.toml"
log_dir = "C:\\ProgramData\\PicoCooling\\logs"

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
```

### 6.4 Fan source expressions

MVP supports only simple source expressions:

```text
cpu
gpu
motherboard
ram
max(a,b,...)
```

Default fan logic:

```text
CPU fan source  = max(cpu, motherboard)
Case fan source = max(gpu, motherboard)
GPU fan source  = gpu
```

Missing-source rules:

```text
Optional source missing
  -> ignored

Required source missing
  -> sensor-failure fallback

All sources for a fan missing
  -> sensor-failure fallback
```

No PID, weighted-average, adaptive, or ML fan control in MVP.

---

## 7. Logging and Diagnostics

### 7.1 Logging channels

Use two logging channels:

```text
Windows Event Log
  - service start/stop
  - serial disconnected/reconnected
  - Pico timeout
  - sensor failure
  - GPU fan-control unavailable/failed/released
  - config accepted/rejected
  - over-temperature event

Rotating JSONL logs
  - periodic status snapshot
  - sensor readings
  - fan duties
  - serial packet errors
  - configId transitions
  - NVAPI probe/capability result
```

Default log folder:

```text
C:\ProgramData\PicoCooling\logs\
```

But log folder must be configurable:

```toml
[paths]
log_dir = "D:\\Logs\\PicoCooling"
```

### 7.2 Log rotation

Recommended MVP defaults:

```toml
[logging]
level = "Information"
jsonl_max_file_mb = 20
jsonl_retained_files = 10
status_snapshot_interval_sec = 10
```

Avoid logging every raw packet unless debug mode is enabled.

---

## 8. Sleep, Resume, Shutdown, and Reconnect

### 8.1 Sleep/hibernate/shutdown

Behavior:

| System event | Service action | Pico behavior | GPU fan action |
|---|---|---|---|
| Sleep/hibernate entering | best-effort release GPU override; stop telemetry | USB timeout -> 80% if powered | release/default if possible |
| Shutdown | best-effort release GPU override; service stops | timeout fallback if USB power remains; otherwise off | release/default if possible |
| Resume | reopen sensors, reopen serial, resend config, resume telemetry | return to normal after telemetry | re-probe NVAPI before control |
| Pico unplug/replug | reconnect loop, resend config | boot 70%, then normal | unaffected |
| Service crash | SCM restarts service | USB timeout fallback during gap | next start re-probes/reconciles |

### 8.2 Re-handshake rule

On resume/reconnect, always perform full handshake:

```text
1. Detect Pico serial device
2. Open serial port
3. Request Pico status
4. Compare protocol version
5. Resend current config
6. Verify active configId
7. Resume telemetry
8. Resume GPU control after NVAPI re-probe
```

---

## 9. Firmware Config Persistence

### 9.1 Persistence model

Pico stores last valid CPU/case config using dual-slot flash storage.

Rules:

- Firmware contains compiled safe defaults.
- On boot, Pico loads last valid flash config if valid.
- If flash config invalid, use compiled defaults.
- Windows resends current config after service start/reconnect.
- Pico writes flash only on changed valid config.
- Pico never writes flash for telemetry or heartbeat.

### 9.2 Dual-slot structure

```text
Slot A
  magic
  version
  generation
  configId
  payloadLength
  payload
  crc32

Slot B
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
1. Validate config
2. Choose inactive slot
3. Erase target sector
4. Program candidate slot
5. Verify CRC
6. Mark generation as latest
7. Continue using active runtime config
```

---

## 10. Installation and Deployment

### 10.1 MVP deployment model

Use PowerShell scripts, not MSI/MSIX in MVP.

Repository scripts:

```text
tools/install-service.ps1
tools/uninstall-service.ps1
tools/collect-diagnostics.ps1
```

Install example:

```powershell
.\tools\install-service.ps1 `
  -ServiceExe ".\publish\PicoCooling.Service.exe" `
  -ConfigPath "C:\ProgramData\PicoCooling\config.toml" `
  -LogPath "C:\ProgramData\PicoCooling\logs"
```

Install script responsibilities:

- create `C:\ProgramData\PicoCooling\`;
- copy example config if no config exists;
- set ACLs for config and logs;
- install Windows Service;
- configure service recovery actions;
- optionally start service;
- print next commands.

Uninstall script responsibilities:

- attempt GPU fan release first;
- stop service;
- delete service registration;
- preserve config/logs by default;
- support `-PurgeData` to remove local data.

### 10.2 Firmware update

Manual UF2 update in MVP.

Flow:

```text
1. Build pico-cooling.uf2
2. Hold BOOTSEL and plug Pico into USB
3. Copy UF2 to Pico mass-storage drive
4. Pico reboots
5. Run: pico-coolctl pico status
6. Verify firmware version, protocol version, build date, and active configId
```

No automatic firmware flashing in MVP.

---

## 11. Repository Structure

```text
pico-cooling/
  docs/
    design.md
    wiring.md
    protocol.md
    validation.md
  firmware/
    pico/
      src/
      include/
      CMakeLists.txt
  windows/
    PicoCooling.Service/
    PicoCooling.Cli/
    PicoCooling.Core/
    PicoCooling.Nvapi/
    PicoCooling.Tests/
  shared/
    protocol/
      protocol-v1.md
      examples/
  config/
    config.example.toml
  tools/
    install-service.ps1
    uninstall-service.ps1
    collect-diagnostics.ps1
```

Responsibilities:

```text
PicoCooling.Service
  - Windows Service host
  - sensor polling loop
  - serial loop
  - GPU fan-control loop
  - logging
  - named-pipe server

PicoCooling.Cli
  - status/config/test interface
  - named-pipe client

PicoCooling.Core
  - config model
  - validation
  - protocol encoder/decoder
  - fan-curve evaluator
  - status DTOs

PicoCooling.Nvapi
  - NVAPI binding/wrapper
  - capability probe
  - GPU fan set/release

PicoCooling.Tests
  - config validation tests
  - protocol parser tests
  - fan-curve tests
  - failure-mode tests

firmware/pico
  - PWM control
  - USB CDC parser
  - config persistence
  - watchdog
  - LED status
```

---

## 12. Validation Plan

Do not use as a daily unattended cooling controller until all stages pass.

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

## 13. MVP Scope

### Included

- Windows Service.
- CLI.
- No tray app.
- Local named-pipe IPC.
- LocalSystem service privilege.
- LibreHardwareMonitor sensor polling.
- Required CPU/GPU temperature detection.
- Optional motherboard/RAM sensor binding.
- USB CDC ASCII key-value protocol.
- CRC32, sequence number, heartbeat, protocol version.
- Pico-side CPU/case fan control.
- 25 kHz PWM.
- Direct GPIO-to-fan PWM wiring with bench validation.
- Pico boot fallback.
- USB timeout fallback.
- Sensor-failure fallback.
- Over-temperature fallback.
- Hysteresis.
- Ramp-rate limiting.
- Pico watchdog.
- Pico dual-slot config persistence.
- Windows config with explicit CLI apply.
- Configurable log folder.
- Event Log + rotating JSONL logs.
- NVIDIA GPU fan control enabled by default, capability-gated, and releasable.
- Manual UF2 firmware update.
- Four-stage validation checklist.

### Excluded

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
- Open-drain transistor PWM interface, because MVP hardware constraint excludes extra components.
- Multi-machine support.

---

## 14. Implementation Order

Recommended development sequence:

```text
1. Create repository structure.
2. Implement shared config model and validation.
3. Implement fan-curve evaluator and source-expression parser.
4. Implement protocol-v1 encoder/decoder in C#.
5. Implement protocol-v1 parser in Pico C++.
6. Implement Pico PWM boot default and fallback logic.
7. Implement Pico USB CDC status/ACK loop.
8. Implement Windows Service serial loop with fake sensors.
9. Implement CLI status over named pipe.
10. Implement LibreHardwareMonitor sensor discovery/binding.
11. Implement config apply path: CLI -> service -> Pico.
12. Implement logging and Event Log.
13. Implement service recovery install script.
14. Implement NVAPI module behind capability gate.
15. Implement GPU test/release CLI commands.
16. Implement Pico flash dual-slot persistence.
17. Run Stage A validation.
18. Run Stage B validation.
19. Run Stage C validation.
20. Run Stage D validation.
21. Install inside PC case only after validation passes.
```

---

## 15. Primary Risks and Mitigations

| Risk | Cause | Mitigation |
|---|---|---|
| Direct Pico GPIO PWM incompatibility | Fan PWM input may expect open-collector behavior or 5 V pull-up behavior | Bench validation; do not connect 12 V; consider transistor stage in Phase 2 |
| Missing RPM data | Tach line disconnected or one header drives multiple fans | Treat RPM as optional/unknown; use temperature and telemetry freshness |
| Sensor misbinding | LibreHardwareMonitor exposes many sensors | CLI-assisted binding; CPU/GPU required; optional sensors can be disabled |
| Service crash | Software bug or OS event | SCM restart policy; Pico fallback during gap |
| USB disconnect/sleep/resume | Windows power event or cable issue | Reconnect loop; full handshake; config resend |
| Bad config | Manual edit error | Explicit config apply; multi-layer validation; reject and keep previous config |
| Pico config corruption | Power loss during flash write | Dual-slot config storage with CRC/generation |
| GPU fan override unsafe/unsupported | NVAPI support varies by GPU/driver/cooler | Capability probe; default-enabled but gated; release path; module-level failure only |
| Log folder unavailable | Custom path deleted or permission denied | Fall back to Event Log error; refuse startup only if no diagnostic path is possible |

---

## 16. Reference Sources

These sources informed implementation constraints and API choices:

1. Microsoft — Worker Services in .NET and Windows Service hosting.
2. Microsoft — .NET logging providers and EventLog provider.
3. Microsoft — Windows named pipes IPC.
4. LibreHardwareMonitor GitHub — sensor support and administrator privilege note.
5. NVIDIA — NVAPI GPU cooler documentation.
6. Raspberry Pi — Pico C/C++ SDK, USB CDC/TinyUSB, watchdog, and flash programming APIs.
7. Noctua — PWM specifications white paper for 4-pin PWM fan behavior, 25 kHz control, tach behavior, and PWM signal constraints.
