# SmartBeam Device Link Protocol — version 1

Transport between the phone (iPhone or Android) measuring device and the Windows workstation, on the local network only. Reference implementations:

- desktop: `apps/windows/src/SmartBeam.Protocol`, `SmartBeam.Link`;
- device: `apps/ios/SmartBeam/Link/LinkClient.swift` (iOS), `apps/android/app/src/main/java/com/autodcl/smartbeam/link/LinkClient.kt` (Android);
- conformance client: `apps/windows/tests/SmartBeam.Tests/LinkTests.cs` (`TestDeviceClient`).

## Transport

- WebSocket over TLS 1.2/1.3: `wss://<host>:<port>/ws/v1`. The default port is **47820**.
- The desktop presents a **self-signed ECDSA P-256 certificate**, stored in `CurrentUser\My` with friendly name "AutoDCL SmartBeam Pro device link".
- The device trusts **only** the SHA-256 fingerprint (of the DER certificate) received in the pairing QR code. It does **not** trust the CA chain.
- iOS uses Network.framework (`NWProtocolWebSocket` + `sec_protocol_options_set_verify_block`). ATS does not apply to it.
- Android uses OkHttp with a trust manager that accepts only the pinned fingerprint (host name checks are replaced by the pin).

## Pairing QR code

```
smartbeam://pair?v=1&h=<host>&p=<port>&fp=<sha256 hex lowercase>&t=<token base64url>&e=<unix expiry s>&n=<desktop name>
```

- The token is 128 random bits, **single use**, and valid for ≤ 5 minutes.
- Manual fallback: the user types host, port, token and fingerprint.

## Envelope (all text messages; header of all binary messages)

```json
{ "v": 1, "type": "telemetry", "seq": 42, "ts": 1765760000123, "dev": "<deviceId>", "body": "<JSON text>", "mac": "<base64>" }
```

- `body` is a **JSON string**, not an object. The MAC covers the exact bytes, so the two platforms' serializers cannot disagree.
- `ts` is the sender's UTC clock in ms. `seq` strictly increases per direction and per connection; the receiver rejects non-increasing values.
- `mac` = Base64(HMAC-SHA256(sessionKey, `"{v}|{type}|{seq}|{ts}|{dev}|{body}"`)).
- It is absent only for `hello`, `pair_ok`, `challenge`, `auth` and handshake `error`.

## Handshake

```
device → hello      {protocol:1, deviceId, deviceModel, appVersion, pairingToken?, clientNonce, deviceName?}
desktop → pair_ok   {deviceSecret: base64(32 bytes)}         (only if pairingToken was valid; device stores in Keychain)
desktop → challenge {serverNonce}
device → auth       {proof = base64 HMAC-SHA256(deviceSecret, "auth|v1|{serverNonce}|{clientNonce}|{deviceId}")}
desktop → auth_ok   {sessionId, serverTime}                   (signed with the session key)
sessionKey = HKDF-SHA256(ikm = deviceSecret, salt = "{serverNonce}|{clientNonce}", info = "smartbeam session v1", L = 32)
```

Error codes: `PROTOCOL`, `VERSION`, `PAIRING_TOKEN`, `NOT_PAIRED`, `AUTH`. Secrets are DPAPI-encrypted at rest on Windows (CurrentUser) and stored in the Keychain on iOS (`kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly`). The desktop can revoke a device.

## Messages after authentication

| type | dir | body |
|---|---|---|
| `capabilities` | D→W | `CapabilitiesBody`: model, system version, hasLidar, supportsSceneDepth, supportsRaw, maxBracketCount, ISO/exposure ranges, lenses, max resolution |
| `telemetry` | D→W | `TelemetryBody`: pose {pitch, roll, yaw, rotationRate, userAccel, gravity xyz}, trackingState, LiDAR screen distance and confidence, battery, thermal state, exposure/ISO/lens position, lock flags. 5–10 Hz. |
| `frame` (binary) | D→W | `[uint32 BE header length][envelope JSON][payload]`. Header body = `FrameBody`. |
| `command` | W→D | `{name, args, commandId}`. Names: `start_preview`, `stop_preview`, `capture_measurement {purpose: reference/ambient/beam, count}`, `start_measurement_stream {fps}`, `stop_measurement_stream`, `set_exposure {durationS, iso}`, `lock {exposure, focus, whiteBalance}`, `start_ar_alignment`, `stop_ar_alignment` |
| `ack` | D→W | `{commandId, ok, message}` |
| `ping`/`pong` | both | `{echoTs}`. RTT is shown as connection quality. |

### FrameBody

| field | meaning |
|---|---|
| `stream` | `preview` (JPEG, never used for measurement) or `measurement` |
| `format` | `jpeg`, `gray8_srgb`, `gray16le_linear` (normalised 0–65535 = 0–1 linear; produced from Bayer RAW where available) |
| `width`, `height` | pixels |
| `exposureDurationS`, `iso`, `linear`, `clipLevel` | exposure metadata; `clipLevel` is the normalised saturation value |
| `exposureLocked`, `focusLocked`, `whiteBalanceLocked` | lock states at capture time |
| `pose` | Core Motion pose at the capture timestamp |
| `intrinsics` | [fx, fy, cx, cy] in pixels of this frame (device-reported: **unverified**) |
| `distortion` | [k1, k2, p1, p2, k3], when known |
| `lidarScreenDistanceMm` | median of high-confidence LiDAR samples in the central region, when within reliable range |
| `captureTimestampNs` | device monotonic clock |
| `payloadSha256` | hex SHA-256 of the payload; the desktop rejects a mismatch |
| `commandId` | the `commandId` of the `capture_measurement` this frame answers; absent for streamed frames |

## Clarifications (normative)

- **Field names** are the camelCase serialisation of the C# records. Pose: `pitchDeg`, `rollDeg`, `yawDeg`, `rotationRateDegPerS`, `userAccelG`, `gravityX/Y/Z`.
- **Sequence numbers.** Handshake messages consume sequence numbers on both sides:
  - device: hello = 1, auth = 2;
  - desktop: pair_ok, challenge and auth_ok in order.

  Sequence and MAC checks apply only after `auth_ok`.
- The desktop's `dev` is `"desktop"`.
- **RTT** is computed by the sender of `ping` from the `echoTs` returned in `pong`, never from the peer's clock. The desktop pings every 2 s; the device pings independently.
- **`capture_measurement`.** The desktop sends `count = 1` and accepts **only** a measurement frame whose `commandId` equals the command's. Streamed frames, or frames taken before the technician changed the lighting, never satisfy a capture. Multi-frame captures are issued as repeated commands.
- **`start_measurement_stream {fps}` / `stop_measurement_stream`.** Live beam aiming: the device sends measurement frames (no `commandId`) at up to `fps` (desktop sends 2) until stopped or disconnected. The desktop re-sends the start after a reconnect.
- **`set_exposure`** args: `durationS` (s), `iso`. **`lock`** args: optional booleans `exposure`, `focus`, `whiteBalance`.
- **`ack`** is logged by the desktop (informational).
- **Limits.** The desktop rejects messages > 64 MiB and frames > 8192 px per side. The device bins full-resolution stills to ≤ 4032 px wide.
- **`ts`** is the sender's clock (informational). Measurement ordering uses `seq` and `captureTimestampNs`.
- **Golden vectors.** `LinkTests.GoldenVectors_MatchSwiftKitTests` (C#) and `ProtocolTests` (Swift) assert identical literals.

## Separation of streams

- **Preview:** JPEG, ≤ 960 px, ~10 fps, for operator framing only.
- **Measurement:** full or binned resolution, linear when possible, sent only on `capture_measurement` or in explicitly started measurement streaming. Only `measurement` frames enter the measurement pipeline.

## Reconnection

The device retries with exponential backoff (0.5 s → 8 s, with jitter) using its stored secret. The desktop replaces any older session for the same device. Measurements made across a reconnect remain valid only if the IMU pose stays within calibration tolerance; the pipeline enforces this.

## Discovery (optional)

Bonjour `_smartbeam._tcp` may be advertised for host discovery. Trust still comes only from the paired certificate fingerprint. Bluetooth LE may be evaluated for discovery but is **not** used for image transport.

## Versioning

- `v` in every envelope; `protocol` in `hello`.
- Major changes increment the version and the WebSocket path (`/ws/v2`).
- The desktop rejects unknown major versions with `VERSION`. Unknown message types are ignored.
