# Validation Checklist

Do not use this as an unattended cooling controller until these pass.

## Stage A - Firmware Bench Test

- [ ] Pico boots and immediately sets 70% duty.
- [ ] PWM frequency is 25 kHz.
- [ ] 25% duty visibly changes fan behavior.
- [ ] 50% duty visibly changes fan behavior.
- [ ] 75% duty visibly changes fan behavior.
- [ ] 100% duty visibly changes fan behavior.
- [ ] USB timeout after 5 s moves fans to 80%.
- [ ] Bad CRC packet is rejected.
- [ ] Malformed line is rejected.
- [ ] Duplicate seq is ignored.
- [ ] LED states match firmware state.

## Stage B - Windows Service Dry Run

- [ ] Service installs successfully.
- [ ] Service runs as LocalSystem.
- [ ] Service starts after boot.
- [ ] LibreHardwareMonitor sensors are visible.
- [ ] CPU sensor binding works.
- [ ] GPU sensor binding works.
- [ ] Optional motherboard/RAM sensors can be disabled or bound.
- [ ] CLI status works through named pipe.
- [ ] Config validate works.
- [ ] Config apply works.
- [ ] Event Log receives service events.
- [ ] JSONL logs are written to configured log folder.

## Stage C - Integrated Safety Test

- [ ] Stop service -> Pico falls back to 80%.
- [ ] Kill service process -> Windows restarts service.
- [ ] Unplug/replug Pico -> service reconnects and resends config.
- [ ] Sleep/resume -> service performs full re-handshake.
- [ ] Invalid config -> previous valid config remains active.
- [ ] Simulated sensor failure -> 85% fallback.
- [ ] Simulated over-temperature -> 100% duty.
- [ ] Missing RPM -> status unknown, not error.

## Stage D - GPU Module Test

- [ ] NVAPI probe reports Available/Unsupported/Failed clearly.
- [ ] If supported, `gpu test --duty 40 --seconds 10` works.
- [ ] `gpu release` restores/defaults driver fan behavior.
- [ ] GPU fan-control failure does not stop CPU/case Pico control.
- [ ] GPU module logs capability and errors.
- [ ] Service stop attempts GPU fan release.
