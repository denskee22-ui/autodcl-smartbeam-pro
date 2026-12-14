import Foundation
import ARKit
import simd
import SmartBeamKit

/// Values derived from one processed ARFrame (alignment assistant only — never part of the measurement chain).
struct ARAlignmentReading: Equatable {
    var trackingState = "off"
    /// Median of HIGH-confidence LiDAR samples in the central region (metres), nil when rejected.
    var depthDistanceM: Double?
    var depthHighFraction: Double?
    var depthRejection: String?
    /// Perpendicular camera → detected vertical plane distance (metres).
    var planeDistanceM: Double?
    /// Angle between the camera optical axis and the plane normal (0 = camera square to the screen).
    var planeSquarenessDeg: Double?
    /// ARCamera intrinsics [fx, fy, cx, cy] at `imageSize` (device-reported, unverified).
    var intrinsics: [Double]?
    var imageSize: CGSize = .zero
}

/// ARKit alignment mode (ADR-0003 mode 1): world tracking, vertical plane detection, sceneDepth when supported.
/// Must never run at the same time as the AVCaptureSession — CaptureCoordinator enforces this.
final class ARAlignmentService: NSObject, ARSessionDelegate {
    let session = ARSession()
    private let delegateQueue = DispatchQueue(label: "smartbeam.ar", qos: .userInitiated)
    private let snapshot: SensorSnapshot
    private var lastProcessed: TimeInterval = 0
    private(set) var isRunning = false

    /// Called on the main queue, ~10 Hz.
    var onReading: ((ARAlignmentReading) -> Void)?

    static var isSupported: Bool { ARWorldTrackingConfiguration.isSupported }
    static var supportsSceneDepth: Bool { ARWorldTrackingConfiguration.supportsFrameSemantics(.sceneDepth) }

    init(snapshot: SensorSnapshot) {
        self.snapshot = snapshot
        super.init()
        session.delegate = self
        session.delegateQueue = delegateQueue
    }

    func run() {
        guard Self.isSupported else { return }
        let config = ARWorldTrackingConfiguration()
        config.planeDetection = [.vertical]
        if Self.supportsSceneDepth { config.frameSemantics.insert(.sceneDepth) }
        session.run(config, options: [.resetTracking, .removeExistingAnchors])
        isRunning = true
    }

    func pause() {
        session.pause()
        isRunning = false
        snapshot.update(trackingState: "off")
        snapshot.update(depth: .init())
    }

    // MARK: ARSessionDelegate (on delegateQueue)

    func session(_ session: ARSession, didUpdate frame: ARFrame) {
        guard frame.timestamp - lastProcessed >= 0.1 else { return }
        lastProcessed = frame.timestamp

        var r = ARAlignmentReading()
        r.trackingState = Self.wireName(frame.camera.trackingState)
        let k = frame.camera.intrinsics   // column-major: fx = [0][0], fy = [1][1], cx = [2][0], cy = [2][1]
        r.intrinsics = [Double(k.columns.0.x), Double(k.columns.1.y), Double(k.columns.2.x), Double(k.columns.2.y)]
        r.imageSize = frame.camera.imageResolution

        if let sd = frame.sceneDepth, let conf = sd.confidenceMap {
            switch Self.centralDepth(depthMap: sd.depthMap, confidenceMap: conf) {
            case .success(let d):
                r.depthDistanceM = d.medianMeters
                r.depthHighFraction = d.highConfidenceFraction
            case .failure(let e):
                switch e {
                case .beyondRange(let m): r.depthRejection = String(format: "Beyond reliable LiDAR range (%.1f m > 4 m)", m)
                case .insufficientConfidence(let f): r.depthRejection = String(format: "Low LiDAR confidence (%.0f %% high)", f * 100)
                case .noSamples: r.depthRejection = "No high-confidence LiDAR samples"
                }
            }
        } else {
            r.depthRejection = Self.supportsSceneDepth ? "Waiting for depth" : "LiDAR depth not supported on this device"
        }

        (r.planeDistanceM, r.planeSquarenessDeg) = Self.nearestVerticalPlane(frame: frame)

        snapshot.update(trackingState: r.trackingState)
        snapshot.update(depth: .init(screenDistanceMm: r.depthDistanceM.map { $0 * 1000 }, highConfidenceFraction: r.depthHighFraction))
        DispatchQueue.main.async { [weak self] in self?.onReading?(r) }
    }

    func session(_ session: ARSession, didFailWithError error: Error) {
        snapshot.update(trackingState: "notAvailable")
    }

    // MARK: Helpers

    static func wireName(_ s: ARCamera.TrackingState) -> String {
        switch s {
        case .normal: return "normal"
        case .notAvailable: return "notAvailable"
        case .limited(let reason):
            switch reason {
            case .initializing: return "limited:initializing"
            case .excessiveMotion: return "limited:excessiveMotion"
            case .insufficientFeatures: return "limited:insufficientFeatures"
            case .relocalizing: return "limited:relocalizing"
            @unknown default: return "limited:unknown"
            }
        }
    }

    /// Copies the Float32 depth map and UInt8 confidence map and runs the shared median logic.
    /// sceneDepth is 256×192 on current LiDAR devices; values are metres. VERIFY ON DEVICE: depth is treated as
    /// distance along the optical axis; at the image centre the difference to Euclidean range is negligible.
    static func centralDepth(depthMap: CVPixelBuffer, confidenceMap: CVPixelBuffer) -> Result<DepthStatistics.Result, DepthStatistics.Rejection> {
        CVPixelBufferLockBaseAddress(depthMap, .readOnly)
        CVPixelBufferLockBaseAddress(confidenceMap, .readOnly)
        defer {
            CVPixelBufferUnlockBaseAddress(depthMap, .readOnly)
            CVPixelBufferUnlockBaseAddress(confidenceMap, .readOnly)
        }
        let w = CVPixelBufferGetWidth(depthMap), h = CVPixelBufferGetHeight(depthMap)
        guard CVPixelBufferGetWidth(confidenceMap) == w, CVPixelBufferGetHeight(confidenceMap) == h,
              let dBase = CVPixelBufferGetBaseAddress(depthMap), let cBase = CVPixelBufferGetBaseAddress(confidenceMap)
        else { return .failure(.noSamples) }
        let dRow = CVPixelBufferGetBytesPerRow(depthMap), cRow = CVPixelBufferGetBytesPerRow(confidenceMap)
        var depth = [Float](repeating: 0, count: w * h)
        var conf = [UInt8](repeating: 0, count: w * h)
        for y in 0..<h {
            let dp = (dBase + y * dRow).assumingMemoryBound(to: Float32.self)
            let cp = (cBase + y * cRow).assumingMemoryBound(to: UInt8.self)
            for x in 0..<w {
                depth[y * w + x] = dp[x]
                conf[y * w + x] = cp[x]
            }
        }
        return DepthStatistics.centralMedian(depth: depth, confidence: conf, width: w, height: h,
                                             highConfidence: UInt8(ARConfidenceLevel.high.rawValue))
    }

    private static func nearestVerticalPlane(frame: ARFrame) -> (Double?, Double?) {
        let cam = frame.camera.transform
        let camPos = simd_make_float3(cam.columns.3)
        let forward = -simd_make_float3(cam.columns.2)
        var best: (dist: Float, angle: Float)?
        for case let plane as ARPlaneAnchor in frame.anchors where plane.alignment == .vertical {
            let normal = simd_normalize(simd_make_float3(plane.transform.columns.1))
            let origin = simd_make_float3(plane.transform.columns.3)
            let dist = abs(simd_dot(camPos - origin, normal))
            let angle = acos(min(1, abs(simd_dot(forward, normal)))) * 180 / .pi
            guard angle < 45 else { continue }   // plane must be roughly in front of the camera
            if best == nil || dist < best!.dist { best = (dist, angle) }
        }
        guard let b = best else { return (nil, nil) }
        return (Double(b.dist), Double(b.angle))
    }
}
