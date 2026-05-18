# Design Summary

The accepted MVP is split into three parts:

- Windows Service: owns sensor polling, Pico serial, NVIDIA GPU module, logs, Event Log, and local named-pipe API.
- CLI: talks only to the service over the local named pipe.
- Tray monitor: runs in the logged-in user session, polls the service status pipe, shows a status icon, and raises notifications. It has no cooling authority and never opens the Pico serial port.
- Pico firmware: final authority for CPU/case fan PWM and local fallback behavior.

The Pico computes CPU/case fan duty from stored fan curves and latest telemetry. Windows sends temperatures, explicit config updates, heartbeat/status requests, and GPU fan commands through its own capability-gated module. CPU/case fans must keep spinning if the service, USB serial, sensors, or config path fails.

Included safety behavior:

- boot fallback: 70%
- USB timeout fallback: 80%
- sensor failure fallback: 85%
- over-temperature fallback: 100%
- hysteresis and ramp limiting
- watchdog reset recovery
- dual-slot flash config persistence
- user-session tray notifications for service, Pico, sensor, and GPU-module failures

Excluded in MVP: web UI, network API, automatic config reload, automatic firmware flashing, PID/adaptive control, and RPM-dependent safety logic.
