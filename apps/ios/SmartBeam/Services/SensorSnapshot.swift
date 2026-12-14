import Foundation
import SmartBeamKit

/// Latest values from all sensors, written by service queues and read by the link (telemetry, frames)
/// and the UI. Lock-protected so it can be read from any thread without hopping to the main actor.
final class SensorSnapshot: @unchecked Sendable {
    struct Camera: Equatable {
        var exposureDurationS: Double?
        var iso: Double?
        var lensPosition: Double?
        var exposureLocked = false
        var focusLocked = false
        var whiteBalanceLocked = false
    }

    struct Depth: Equatable {
        var screenDistanceMm: Double?
        var highConfidenceFraction: Double?
    }

    private let lock = NSLock()
    private var _pose = PoseBody.zero
    private var _stable = false
    private var _tracking = "off"
    private var _depth = Depth()
    private var _camera = Camera()

    var pose: PoseBody { lock.withLock { _pose } }
    var isStable: Bool { lock.withLock { _stable } }
    var trackingState: String { lock.withLock { _tracking } }
    var depth: Depth { lock.withLock { _depth } }
    var camera: Camera { lock.withLock { _camera } }

    func update(pose: PoseBody, stable: Bool) { lock.withLock { _pose = pose; _stable = stable } }
    func update(trackingState: String) { lock.withLock { _tracking = trackingState } }
    func update(depth: Depth) {
        lock.withLock {
            _depth = depth
            if let d = depth.screenDistanceMm { _alignment = (d, _pose.pitchDeg, _pose.rollDeg) }
        }
    }

    /// Last valid LiDAR camera-to-screen distance recorded in alignment mode, with the pose at that moment.
    private var _alignment: (distanceMm: Double, pitchDeg: Double, rollDeg: Double)?

    /// The alignment-mode LiDAR distance, carried into measurement frames only while the IMU pose stays within
    /// `toleranceDeg` of the pose at which it was measured (MOUNT_MOVED threshold 0.15°). Otherwise nil.
    func alignmentDistanceIfMountUnmoved(toleranceDeg: Double = 0.15) -> Double? {
        lock.withLock {
            guard let a = _alignment,
                  abs(_pose.pitchDeg - a.pitchDeg) <= toleranceDeg,
                  abs(_pose.rollDeg - a.rollDeg) <= toleranceDeg else { return nil }
            return a.distanceMm
        }
    }
    func update(camera: Camera) { lock.withLock { _camera = camera } }

    private var _battery: Double?
    /// UIDevice is main-actor isolated, so AppModel pushes the battery level here periodically.
    func update(batteryLevel: Double?) { lock.withLock { _battery = batteryLevel } }

    func telemetry() -> TelemetryBody {
        let thermal = ProcessInfo.processInfo.thermalState.wireName
        return lock.withLock {
            TelemetryBody(pose: _pose, trackingState: _tracking,
                          lidarScreenDistanceMm: _depth.screenDistanceMm, lidarConfidence: _depth.highConfidenceFraction,
                          batteryLevel: _battery, thermalState: thermal,
                          exposureDurationS: _camera.exposureDurationS, iso: _camera.iso, lensPosition: _camera.lensPosition,
                          exposureLocked: _camera.exposureLocked, focusLocked: _camera.focusLocked,
                          whiteBalanceLocked: _camera.whiteBalanceLocked)
        }
    }
}

extension ProcessInfo.ThermalState {
    var wireName: String {
        switch self {
        case .nominal: return "nominal"
        case .fair: return "fair"
        case .serious: return "serious"
        case .critical: return "critical"
        @unknown default: return "unknown"
        }
    }
}
