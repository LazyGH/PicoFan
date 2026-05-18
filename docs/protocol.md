# Protocol v1

Protocol v1 is ASCII, line-delimited, key-value text. Each packet has a direction, version, kind, sequence number, and CRC32.

Format:

```text
<DIR> v=1 kind=<kind> seq=<uint32> ... crc=<8 uppercase hex>
```

`crc` is IEEE CRC32 over the ASCII bytes before the ` crc=` field. Generated packets use stable key order.

Directions:

- `PC2PICO`
- `PICO2PC`

PC to Pico kinds:

- `telemetry`
- `heartbeat`
- `status_request`
- `config`

Pico to PC kinds:

- `status`
- `ack`
- `error`

Examples:

```text
PC2PICO v=1 kind=telemetry seq=1042 ms=123456 cpu=58.2 gpu=63.5 motherboard=41.0 ram=45.0 crc=<CRC32>
PICO2PC v=1 kind=status seq=1 state=normal cpuDuty=42 caseDuty=47 lastRxMs=123456 configId=20260516-001 err=0 crc=<CRC32>
PC2PICO v=1 kind=config seq=200 configId=abc chunk=1/1 payload=<base64url> crc=<CRC32>
```

Config payloads may be split across `chunk=i/n` packets. Pico firmware assembles chunks in order by `configId`, validates the decoded full payload only after the final chunk arrives, then stores the new config only if validation and flash verification succeed. Out-of-order chunks, config ID changes mid-transfer, oversized payloads, bad CRC, and malformed config are rejected without changing the active config.

Parser limits:

- ASCII only
- maximum line length 512 for firmware input
- supported version is `v=1`
- duplicate recent sequence numbers are rejected
- malformed packets never change active duty or active config

Common error codes:

- `1`: bad length
- `2`: non-ASCII
- `3`: invalid direction
- `4`: missing CRC
- `6`: CRC mismatch
- `8`: unknown kind
- `9`: missing/invalid sequence
- `20`: duplicate sequence
- `30..34`: config validation/rejection
- `35`: config chunk sequence/order mismatch
- `36`: config payload too large
