# SmartBeam measuring phone — Android

Native Android app (Kotlin, Camera2, Android 8.0 / API 26 or newer) that turns an Android phone into the measuring camera for **AutoDCL SmartBeam Pro**. The phone sits on the stand facing the aiming screen. The Windows workstation drives every measurement, and the phone only captures and sends frames and sensor data.

> **Status:** builds, and its link code is tested against the real desktop server (see *What has been verified*). It has **not** yet been run on a physical phone. Camera behaviour, sensor conventions and image orientation must be checked on the target phone before use.

## What it does

| Function | How |
|---|---|
| Pairing | Scans the desktop's QR code (`smartbeam://pair?...`) with ZXing, or **Manual entry** of host, port, certificate SHA-256 and one-time code. |
| Secure link | `wss://<host>:47820/ws/v1` via OkHttp. Trusts only the certificate whose SHA-256 is in the QR code. Challenge-response, HKDF session key, every message HMAC-signed with increasing sequence numbers (`shared/protocol/PROTOCOL.md`). |
| Device secret | Encrypted with a non-exportable AES-GCM key in the **Android Keystore**; app backups are disabled. |
| Measurement frames | Camera2 single captures into a YUV `ImageReader`. The luma plane is sent as `gray8_srgb` (not linear; relative values, never lux or cd). Each frame is exposed **after** the command that asked for it, and answers carry the command's `commandId`. |
| Live aiming | `start_measurement_stream {fps}` while the desktop's *Live beam aiming* page is open. Frames are dropped, not queued, on a slow network. |
| Exposure | Locked automatically for the first measurement: manual time/ISO when the camera supports `MANUAL_SENSOR`, otherwise the AE/AWB lock flags. Focus is locked by manual focus distance when supported. OIS and video stabilisation are turned off. Desktop commands `lock` and `set_exposure` are supported. |
| Orientation | Frames are rotated to upright from the gravity sensor (0/90/180/270°). Device-reported intrinsics (`LENS_INTRINSIC_CALIBRATION`) are rotated with them and marked unverified. |
| Pose | Gravity sensor gives pitch (camera elevation, + up) and roll (about the camera axis). The gyroscope gives rotation rate. Without a gyroscope the phone reports 99 °/s, so it is never treated as stable. Yaw is not measured (0). |
| Not on Android | LiDAR, AR alignment, RAW / linear capture, JPEG preview stream. The capabilities message says so (`hasLidar: false`, `supportsRaw: false`). |

## Install on a phone (sideload)

1. Download `SmartBeam-Android-<version>.apk` from the GitHub release onto the phone.
2. Open it. Android asks to allow installs from that app (browser or Files); allow it once.
3. Open **SmartBeam** and allow camera access.
4. On the workstation, go to **Connect device → Phone (local Wi-Fi) → Generate pairing QR code**.
5. In the phone app, tap **Scan pairing code** and point it at the QR code. Alternatively, scan it with the phone's camera and choose **Open with SmartBeam**; the app asks you to confirm the workstation. Without the app installed, the camera only shows the code as text. A third way: scan with any QR app, copy the text, and tap **Paste pairing code** in SmartBeam.
6. Both devices must be on the same Wi-Fi/LAN. Windows may ask to allow the workstation through the firewall; allow it on private networks only.

The release APK is signed with the project key (certificate SHA-256 `1e7c8dd1…dab40903`). Updates must be signed with the same key, or Android refuses to install them over the existing app.

## Build (Windows)

Prerequisites (per-user, no admin rights):

- JDK 17 at `%USERPROFILE%\.jdk17`;
- Android SDK at `%USERPROFILE%\.android-sdk` with `platforms;android-35`, `build-tools;35.0.0` and `platform-tools`;
- `local.properties` with `sdk.dir=C:/Users/<you>/.android-sdk` (not committed).

```powershell
$env:JAVA_HOME = "$env:USERPROFILE\.jdk17"
cd apps\android
.\gradlew.bat :app:testDebugUnitTest :app:assembleRelease
```

The APK is written to `app/build/outputs/apk/release/app-release.apk`. If you hit Windows path-length errors, map the repository to a drive letter first (`subst W: <repo>`).

**Release signing.** `app/build.gradle.kts` reads `%USERPROFILE%\.smartbeam-android\keystore.properties`, which points to `release.jks` in the same folder. Neither file is in the repository. **Back up both.** If they are lost, future versions cannot be installed over the current one; users would have to uninstall first and pair again. Without the file, only debug builds are signed.

## Tests

| Test | What it checks |
|---|---|
| `ProtocolTest` | Golden vectors shared with C# and Swift (auth proof, HKDF session key, canonical string, MAC); RFC 5869 HKDF vector; envelope tamper detection and JSON round trip; desktop serialisation; sequence guard; binary frame layout; `commandId`; non-finite values never sent; QR parsing and the desktop's colon fingerprint format. |
| `FrameMathTest` | Image rotation, intrinsics rotation, upright-rotation rule, pitch/roll from gravity. |
| `LinkInteropTest` + `tools/interop-harness` | The Kotlin link client against the **real C# `DeviceLinkServer`**: pairing with a token, secret storage, capabilities, telemetry, capture with matching `commandId` and intact pixels, live stream without `commandId`, reconnect with the stored secret, no rejected messages. Run with `scripts/interop-test.ps1`. It is skipped in a plain `gradlew test`. |

## What has been verified, and what has not

- **Verified on this PC:**
  - the release build compiles, passes lint and is signed (v2);
  - 15 unit tests pass;
  - the interop test passes all 14 desktop-side checks against the real link server over TLS on localhost.
- **Not verified:**
  - the app has not been installed or run on any physical phone or emulator;
  - Camera2 behaviour (lock support, manual focus, exposure ranges, YUV strides) varies by manufacturer and is untested;
  - the pitch/roll sign convention and upright rotation follow Android's documented axes but are not checked on hardware;
  - Wi-Fi throughput for live frames (about 2 MB per frame at 1600×1200) is untested;
  - there is no measurement validation of any kind; see `VALIDATION.md`.

## Device checklist (first run on a phone)

- [ ] QR pairing succeeds and the workstation shows *Phone connected · <model>*.
- [ ] Relaunching the app reconnects without a QR code.
- [ ] Calibration step 1 lists the phone's capabilities, including manual exposure yes/no.
- [ ] Live beam aiming shows the camera image upright, with the phone mounted in landscape.
- [ ] Pitch and roll in the app change sign as expected: tilting the camera up gives positive pitch.
- [ ] Each capture during calibration produces exactly one frame; the desktop never times out.
- [ ] Exposure, focus and white balance show *locked* during measurement, and the image brightness does not drift.
- [ ] Disconnecting Wi-Fi briefly: the app reconnects, and the desktop restarts the live stream.
