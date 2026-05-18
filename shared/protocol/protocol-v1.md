# Pico Fan Protocol v1

This document mirrors `docs/protocol.md` for tools that only need the wire format.

All packets are one ASCII line:

```text
<DIR> v=1 kind=<kind> seq=<uint32> ... crc=<8 uppercase hex>
```

CRC32 is computed over the packet text before ` crc=`.

PC to Pico:

- telemetry: `PC2PICO v=1 kind=telemetry seq=1 ms=123 cpu=55.0 gpu=60.0 motherboard=40.0 ram=nan crc=...`
- heartbeat: `PC2PICO v=1 kind=heartbeat seq=2 ms=456 crc=...`
- status request: `PC2PICO v=1 kind=status_request seq=3 crc=...`
- config chunk: `PC2PICO v=1 kind=config seq=4 configId=abc chunk=1/1 payload=<base64url> crc=...`

Pico to PC:

- status: `PICO2PC v=1 kind=status seq=1 state=normal cpuDuty=42 caseDuty=47 lastRxMs=123 configId=abc err=0 crc=...`
- ack: `PICO2PC v=1 kind=ack seq=1 ok=1 err=0 crc=...`
- error: `PICO2PC v=1 kind=error seq=1 err=6 msg=crc_mismatch crc=...`
