import Foundation
import AVFoundation
import ARKit
import UIKit
import SmartBeamKit

/// Runtime capability probing. Never infers capabilities from model names — every flag comes from an API query.
@MainActor
enum CapabilityService {
    struct Report {
        var body: CapabilitiesBody
        var lines: [(String, String)]
    }

    /// Must be called while no capture session is running (it configures — but does not start — the
    /// measurement AVCaptureSession so that photo-output RAW/bracket properties are populated).
    static func probe(camera: CameraService) async -> Report {
        let discovery = AVCaptureDevice.DiscoverySession(
            deviceTypes: [.builtInWideAngleCamera, .builtInUltraWideCamera, .builtInTelephotoCamera, .builtInLiDARDepthCamera],
            mediaType: .video, position: .back)
        let types = Set(discovery.devices.map(\.deviceType))
        var lenses: [String] = []
        if types.contains(.builtInWideAngleCamera) { lenses.append("wide") }
        if types.contains(.builtInUltraWideCamera) { lenses.append("ultraWide") }
        if types.contains(.builtInTelephotoCamera) { lenses.append("telephoto") }
        let hasLidar = types.contains(.builtInLiDARDepthCamera)
        let sceneDepth = ARWorldTrackingConfiguration.supportsFrameSemantics(.sceneDepth)

        var cam = CameraCapabilities()
        var cameraError: String?
        do { try await camera.configure(); cam = camera.capabilities }
        catch { cameraError = error.localizedDescription }

        let body = CapabilitiesBody(
            model: DeviceIdentity.modelIdentifier, systemVersion: UIDevice.current.systemVersion,
            hasLidar: hasLidar, supportsSceneDepth: sceneDepth, supportsRaw: cam.supportsRaw,
            maxBracketCount: cam.maxBracketCount, minIso: cam.minIso, maxIso: cam.maxIso,
            minExposureS: cam.minExposureS, maxExposureS: cam.maxExposureS, lenses: lenses,
            maxWidth: cam.maxWidth, maxHeight: cam.maxHeight)

        var lines: [(String, String)] = [
            ("Model", body.model),
            ("iOS", body.systemVersion),
            ("Back cameras", lenses.joined(separator: ", ")),
            ("LiDAR depth camera", hasLidar ? "yes" : "no"),
            ("ARKit sceneDepth", sceneDepth ? "yes" : "no"),
            ("ARKit world tracking", ARWorldTrackingConfiguration.isSupported ? "yes" : "no"),
            ("Bayer RAW", cam.supportsRaw ? "yes (experimental linear path)" : "no"),
            ("Max bracket count", "\(cam.maxBracketCount)"),
            ("ISO range", String(format: "%.0f – %.0f", cam.minIso, cam.maxIso)),
            ("Exposure range", String(format: "%.6f – %.3f s", cam.minExposureS, cam.maxExposureS)),
            ("Max resolution", "\(cam.maxWidth) × \(cam.maxHeight)"),
            ("Custom lens position lock", cam.lensPositionLockSupported ? "yes" : "no"),
        ]
        if let e = cameraError { lines.append(("Camera error", e)) }
        return Report(body: body, lines: lines)
    }
}
