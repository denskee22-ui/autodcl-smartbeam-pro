# Security

## Scope

The local device link (phone ↔ workstation), the local database, and generated reports. No cloud services are used by the measurement workflow.

## Device link

Design and rationale: [docs/adr/0005-link-security.md](docs/adr/0005-link-security.md). Specification: [shared/protocol/PROTOCOL.md](shared/protocol/PROTOCOL.md).

- TLS 1.2/1.3 with a self-signed ECDSA P-256 certificate, pinned by SHA-256 fingerprint delivered in the QR code.
- One-time 128-bit pairing token, valid ≤ 5 min. Per-device 256-bit secret. Challenge–response authentication. HKDF session key.
- Every message: HMAC-SHA256 over the exact body text, strictly increasing sequence numbers, device-ID binding, payload SHA-256 for frames.
- Verified by automated tests:
  - tamper detection;
  - replay rejection;
  - single-use token;
  - unpaired device refused;
  - wrong secret refused;
  - wrong certificate pin refused.
- The Windows firewall prompt should be answered **Private networks only**. The installer does not add firewall rules automatically.

## Data at rest

- Device secrets: DPAPI (CurrentUser) in SQLite. Verified by test: no plaintext secret in the database or WAL files.
- On the phone: Android encrypts the secret with a non-exportable AES-GCM key in the Android Keystore, with app backup disabled. iOS uses the Keychain (`ThisDeviceOnly`).
- The Android app trusts only the pinned certificate fingerprint and accepts any host name (the desktop certificate is self-signed for an IP address).
- The database contains customer names, VINs and contact details. Protect the Windows account, use BitLocker, and back up the data folder `%LOCALAPPDATA%\AutoDCL\SmartBeamPro`.
- Audit log: pairing, revocation, calibration, inspections, measurements, reports.

## Reporting vulnerabilities

Send reports to the AutoDCL product security contact (to be defined before release). Do not open public issues for vulnerabilities.

## Known limitations

- No code signing yet. The executable and installer are unsigned, so SmartScreen will warn.
- No role-based access control in the desktop app.
- A malicious process running as the same Windows user can read DPAPI-protected secrets.
- The PDF library is pinned to an older MIT release (6.2.4). Review CVEs before release ([ADR-0004](docs/adr/0004-pdf-library.md)).
