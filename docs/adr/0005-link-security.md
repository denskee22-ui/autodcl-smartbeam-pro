# ADR-0005 Device link security model

**Status:** accepted · 2026-12-15

**Threats considered:**

- rogue device on the workshop Wi-Fi injecting frames or telemetry;
- rogue workstation impersonating the desktop;
- passive sniffing;
- replay of captured messages;
- theft of the pairing QR code after use.

**Decision.**

- TLS with a self-signed ECDSA P-256 workstation certificate. The client pins its SHA-256 fingerprint, delivered out-of-band by the QR code (physical proximity).
- A one-time 128-bit pairing token (≤ 5 min) authorises issuing a per-device 256-bit secret over the pinned channel.
- Every connection: challenge–response proof of the secret (HMAC). The per-connection session key comes from HKDF(secret, nonces).
- Every message: HMAC-SHA256 over the exact body text, plus a strictly increasing sequence number and the device ID check.
- Secrets at rest: DPAPI (CurrentUser) on Windows; Keychain (this device only) on iOS. Revocation in Device management.

**Not addressed / accepted risks:**

- A compromised workstation account can read DPAPI secrets.
- There is no forward secrecy beyond TLS's own.
- Timestamps are informational, not authenticated against a clock.
- Denial of service on the LAN.

See [SECURITY.md](../../SECURITY.md).
