For reliable unattended use, treat the current project as a validated
MVP, then harden the weak links that validation alone does not eliminate.

Highest Priority

1. Add a real PWM interface stage.
Direct Pico GPIO-to-fan PWM is the biggest unattended-use risk. Move to an open-drain/open-collector transistor or MOSFET interface so an unpowered/disconnected Pico leaves the fan PWM line fail-open, which most 4-pin PC fans interpret as full speed.
2. Verify fail-safe electrical behavior with Pico fully unpowered.
Test: fan powered, Pico disconnected/unpowered, PWM wire in final circuit state. Desired result: fan goes full speed or at least a known safe speed.
3. Keep fake sensors out of production.
The service now uses LibreHardwareMonitor in production and marks required CPU/GPU readings unavailable if LHM fails. Keep fake providers limited to tests or deliberate development harnesses.
4. Add a hardware-independent cooling fallback.
Keep motherboard BIOS fan control available if possible, or configure another fan/header to run independently at a safe fixed speed. The Pico system should not be the only thing standing between the machine and overheating.

Software Hardening
5. Run a long soak test: at least 72 hours.
Include idle, gaming/render load, sleep/resume, service restart, Pico unplug/replug, Windows lock/unlock, and log rotation.
6. Make service failure obvious.
The tray monitor now alerts if PicoFanService is unavailable/restarting, or Pico reports timeout/sensor-failure/overtemp. For unattended systems, also consider an external monitor, Event Log alert, or Task Scheduler action so failures are visible even if no user is logged in.
7. Tighten production config policy.
Use conservative curves, high minimum duty, and keep fallback values high. Avoid tuning for silence until you have many hours of logged thermal stability.
8. Keep expanding integration tests around serial/config apply.
Current tests cover reconnect, config resend, Pico reject, duplicate sequence, bad CRC, timeout recovery, and service restart-style config resend. Add hardware-in-the-loop serial tests once the physical Pico/fan bench is stable.
9. Persist and review diagnostics.
Keep JSONL logs on a reliable disk path and periodically inspect: max temps, fan duty, serial disconnect count, sensor missing events, config ID changes, and GPU module failures.

Operational Discipline
10. Pin known-good versions.
Run `tools\record-known-good-versions.ps1` after validation and keep the generated report with the matching config, firmware, and logs.
11. Revalidate after changes.
Repeat safety tests after changing fans, fan headers, BIOS settings, GPU driver, Windows version, Pico firmware, wiring, or config.
12. Keep rollback paths ready.
Have a known-good UF2, known-good config, uninstall command, and a wiring plan to return fans to motherboard control.
13. Do not rely on GPU fan control until your driver/GPU proves support.
The NVML backend now performs a guarded real fan override through `C:\Windows\System32\nvml.dll` only when the driver exposes controllable fans and the probe succeeds. Treat GPU cooling as driver/default controlled until `tools\verify-nvml.ps1 -RunDutyTest` is manually validated from an elevated shell.

My practical minimum before unattended use would be: open-drain PWM hardware, fake-sensor removal, 72-hour soak, verified Pico-unpowered fan behavior, and confirmed recovery after service crash plus USB reconnect.
