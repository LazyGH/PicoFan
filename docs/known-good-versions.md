# Known-Good Version Pinning

Run this after the full validation checklist passes:

```powershell
.\tools\record-known-good-versions.ps1
```

Default output:

```text
diagnostics\known-good-versions.md
```

The report records:

- Windows product/version/build
- GPU driver name/version/date
- selected .NET SDK and installed runtimes
- LibreHardwareMonitor bundle file versions and SHA256 hashes
- Pico firmware UF2 SHA256
- repo git revision when available
- config file SHA256 and computed config content ID
- NVML DLL path, version, and SHA256 hash

Re-run and archive a new report after every Windows update, NVIDIA driver update, LHM bundle replacement, firmware rebuild/flash, config change, or hardware change.
