# SmartBeam — iOS companion app

Native iOS app (Swift 5.9+, SwiftUI, iOS 17+) for **AutoDCL SmartBeam Pro**. The iPhone is the measuring
device; the Windows workstation does all measurement processing. Wire protocol: `shared/protocol/PROTOCOL.md`.

> **Status: this code has NOT been compiled, run or tested.** It was written on a Windows machine without
> Xcode or a Swift compiler. Expect some compile fixes on first build. Every API the author was unsure of is marked
> `// VERIFY ON DEVICE:` in the source. Nothing here has been validated on hardware.

## Layout

| Path | Contents |
|---|---|
| `project.yml` | XcodeGen spec: app target `SmartBeam` (`com.autodcl.smartbeam`, iOS 17.0) and hosted unit-test target `SmartBeamTests` |
| `SmartBeamKit/` | Local Swift package with platform-independent logic: envelope/codec, `LinkCrypto` (CryptoKit HMAC + HKDF), `SequenceGuard`, `BinaryFrame`, `PairingInvite`, body models, `AimMath`, stability detector, LiDAR depth statistics, reconnect backoff. Tested with `swift test`. |
| `SmartBeam/App` | `SmartBeamApp`, `AppModel` (state + workstation command execution) |
| `SmartBeam/Link` | `LinkClient` (handshake, signing, sequencing, telemetry, commands, reconnection), `WebSocketTransport` (Network.framework WSS + certificate pinning) |
| `SmartBeam/Services` | `CaptureCoordinator` (+ `QRScanner`), `CameraService`, `ARAlignmentService`, `MotionService`, `CapabilityService`, `SensorSnapshot`, `KeychainStore` (+ `DeviceIdentity`) |
| `SmartBeam/Views` | `ContentView` (tabs), `PairingView`, `AlignmentView`, `MeasurementView`, `StatusView`, preview containers |
| `SmartBeamTests` | Keychain, device identity, credential store, tracking-state names |

No third-party dependencies, no remote Swift packages.

## Build on a Mac

1. Install **Xcode 15.4 or newer** (Xcode 16 recommended) and open it once to install components.
2. Install XcodeGen: `brew install xcodegen`
3. Generate the project:
   ```sh
   cd apps/ios && xcodegen generate
   ```
4. Open `SmartBeam.xcodeproj`.
5. Select the `SmartBeam` target › *Signing & Capabilities* › choose your **Team** (or set `DEVELOPMENT_TEAM` in `project.yml` and regenerate).
6. Connect an **iPhone 15 Pro** (or another LiDAR iPhone on iOS 17+) by cable, trust the Mac.
7. On the iPhone enable **Settings › Privacy & Security › Developer Mode** (the phone restarts).
8. Select the iPhone as run destination and press **Run** (⌘R). On first launch trust the developer certificate under *Settings › General › VPN & Device Management* if asked.
9. Platform-independent tests (no device needed):
   ```sh
   cd apps/ios/SmartBeamKit && swift test
   ```
10. App tests: in Xcode, *Product › Test* (⌘U) with the iPhone or a simulator as destination. Camera, ARKit and LiDAR do not work in the simulator.

## Pairing with the desktop

1. Start the SmartBeam Pro workstation app; its device link listens on `wss://<pc>:47820/ws/v1`
   (allow it through the Windows firewall for private networks).
2. Generate a pairing QR code on the workstation (single use, ≤ 5 minutes).
3. On the iPhone: **Pair › Scan pairing QR code**. The app stores the host, port and certificate SHA-256 fingerprint in the
   Keychain, connects, sends the pairing token, receives the 256-bit device secret (`pair_ok`) and stores it in the
   Keychain (`kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly`).
4. Manual fallback: type host, port, token and the 64-hex-character certificate fingerprint.
5. Later connections use the stored secret (challenge–response + HKDF session key). The app reconnects automatically
   with exponential backoff 0.5 → 8 s with jitter.

Trust comes **only** from the pinned fingerprint of the desktop's self-signed certificate; the CA chain and host name
are not evaluated. If the workstation's certificate is regenerated, pair again.

## Permissions

| Permission | Why | Info.plist key |
|---|---|---|
| Camera | QR scanning, AR alignment, measurement frames | `NSCameraUsageDescription` |
| Local network | Connection to the workstation (TN3179) | `NSLocalNetworkUsageDescription`, `NSBonjourServices = [_smartbeam._tcp]` |
| Motion | Not required: Core Motion device motion needs no usage string (`NSMotionUsageDescription` is only for activity/pedometer) | — |

If local-network access is denied, the connection waits and the banner explains how to enable it in
*Settings › Privacy & Security › Local Network*. ATS does not apply to Network.framework connections.

## How the app uses the hardware (ADR-0003)

- **Alignment mode** (ARKit): world tracking, vertical plane detection, `sceneDepth` when supported. Camera-to-screen
  distance = median of **high-confidence** LiDAR samples in the central 20 % × 20 % region, rejected beyond 4 m or when
  fewer than 50 % of samples are high confidence. This is **not** the headlamp distance D.
- **Measurement mode** (AVFoundation only): back wide camera, 4:3 420f format, custom exposure within the active
  format limits, focus locked at a lens position, white balance locked, video HDR off, video stabilisation off,
  intrinsic matrix delivery on where supported.
  - Preview: JPEG ≤ 960 px, ~10 fps, `stream = "preview"` — never used for measurement.
  - Measurement default: luma plane → `gray8_srgb`, `linear = false`.
  - Measurement experimental: Bayer RAW → `CIRAWFilter` → `gray16le_linear`, `linear = true` (toggle in *Measure*).
- ARSession and AVCaptureSession never run together; `CaptureCoordinator` stops one before starting the other.
- Core Motion (100 Hz) runs throughout; pose is attached to telemetry (10 Hz) and every frame. The alignment LiDAR
  distance is carried into measurement frames only while pitch/roll stay within 0.15° of the pose at which it was measured.

## Known limitations / unverified areas

- **Not compiled, not run.** See the status note above.
- **OIS cannot be assumed disabled.** Sensor-shift optical stabilisation has no documented off switch; only electronic
  stabilisation is turned off. The desktop must re-check marker positions in every measurement frame.
- **RAW linearity is unvalidated.** The CIRAWFilter settings (boost 0, no local tone map, no gamut mapping, no lens
  correction) are a best effort; demosaic and the RGB→gray conversion may still be non-linear or clip below 1.0.
  `clipLevel` is reported as 1.0 without evidence. Validate with an exposure sweep (VALIDATION.md T-LIN) before trusting
  `gray16le_linear`. A more direct alternative (TODO) is 2×2 binning of the Bayer pixel buffer after black-level subtraction.
- **Luma frames are non-linear** (gamma-encoded, possibly tone-mapped Y′) and flagged `linear = false`.
- **Device intrinsics are unverified.** Video intrinsics come from `kCMSampleBufferAttachmentKey_CameraIntrinsicMatrix`;
  RAW intrinsics are those video intrinsics scaled by width (same aspect only). Whether frames are already rectified is
  undocumented. Use the checkerboard calibration for verified status. No distortion coefficients are sent.
- **LiDAR range**: Apple only states "up to 5 m" (2020 press release); the app rejects > 4 m and low-confidence samples.
  Depth is treated as distance along the optical axis.
- **Core Motion** has no accuracy specification; pose is for relative change detection only.
- 48 MP Bayer RAW is not used; photo size is limited to ≤ 4032 px wide.
- Link-local IPv6 addresses with a zone index (`fe80::…%en0`) are not supported in the pairing host.
- `UIDevice.name` returns a generic name on iOS 16+ without a special entitlement; the workstation may show "iPhone".
- Background operation is not supported; the camera stops when the app leaves the foreground.

## On-device verification checklist

- [ ] Project generates with XcodeGen and builds without errors on Xcode 15.4 and 16.
- [ ] `swift test` passes in `SmartBeamKit` (includes golden vectors for proof, session key and MAC).
- [ ] First launch shows camera and local-network prompts; denying local network shows the explanatory banner.
- [ ] QR pairing succeeds; desktop lists the device; Keychain holds secret + fingerprint (relaunch reconnects without QR).
- [ ] Pairing code reuse fails with "Pairing code invalid or expired".
- [ ] Wrong fingerprint (manual entry) is refused with the certificate-mismatch message.
- [ ] Revoking the device on the desktop → app returns to "not paired".
- [ ] Desktop log shows **no** rejected messages (MAC/sequence) during 10 minutes of telemetry + preview.
- [ ] Telemetry arrives at ~10 Hz; RTT is displayed; pulling Wi-Fi reconnects with growing backoff ≤ 8 s.
- [ ] `capture_measurement` from the desktop delivers one `gray8_srgb` frame; payload hash accepted by the desktop.
- [ ] RAW toggle: `gray16le_linear` frame accepted; run exposure-sweep linearity test before any use.
- [ ] `set_exposure` and `lock` change the device; lock flags in telemetry/frames match the UI.
- [ ] Switching Align ↔ Measure never shows both sessions running; no camera-in-use errors; switch time ≈ 1 s.
- [ ] LiDAR distance at 1, 2, 3 m vs. tape measure; > 4 m shows "beyond reliable range".
- [ ] Spirit level reads ≈ 0° on a reference surface; moving the mount clears "stable".
- [ ] Intrinsics in frames: compare with checkerboard calibration; check they refer to the delivered frame size.
- [ ] Check each `// VERIFY ON DEVICE:` comment in the source.
