# Integration Test and Verification Guide

This guide covers the service/serial/config integration checks that go beyond pure unit tests.

## Automated Serial Integration Tests

Run:

```powershell
.\tools\test-serial-integration.ps1
```

The tests use a fake serial port factory but exercise the real `SerialConnectionManager`, `PicoProtocolClient`, protocol encoder/decoder, and status store. Covered cases:

- reconnect after open failure
- config resend after reconnect/service restart-style startup
- Pico reject ACK updates service status as `config_rejected`
- duplicate sequence is reported without disconnecting
- bad CRC is reported without disconnecting
- read timeout recovery continues telemetry

These tests do not require a physical Pico and should run on every code change.

## Hardware-in-the-Loop Checks

After the Pico firmware is flashed and the service is installed:

```powershell
.\windows\publish\cli\PicoFan.Cli.exe config apply C:\ProgramData\PicoFan\config.toml
Restart-Service PicoFanService
.\windows\publish\cli\PicoFan.Cli.exe pico status
```

Verify:

- Pico connection becomes `Connected`.
- Pico status eventually reports `state=normal`.
- Service status shows the expected `ActiveConfigId`.
- Pico `configId` matches or updates after config resend.
- JSONL logs contain reconnect and config activity.

## Failure Checks

Stop service:

```powershell
Stop-Service PicoFanService
```

Expected: Pico enters `timeout` after `pico_timing.usb_timeout_ms` and fans move to timeout duty.

Restart service:

```powershell
Start-Service PicoFanService
```

Expected: service reconnects, resends config, resumes telemetry, and Pico returns to `normal`.

Run service recovery verification from elevated PowerShell:

```powershell
.\tools\verify-service-recovery.ps1
```

Unplug/replug Pico USB:

- service reports serial fault/disconnect while COM port is gone
- Pico reboots to boot fallback
- service reconnects when COM port returns
- config and telemetry resume

Bad config:

- edit a temporary config with an invalid fan curve
- `config validate` must fail
- `config apply` must not update active config
- Pico should keep its previous valid config

## Evidence to Keep

For unattended-use qualification, keep these files together:

- `diagnostics\known-good-versions.md`
- latest JSONL logs
- `PicoFan.Cli.exe status` output
- firmware UF2 hash
- exact `config.toml`
