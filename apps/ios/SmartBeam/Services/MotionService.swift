import Foundation
import CoreMotion
import SmartBeamKit

/// Core Motion device-motion at 100 Hz. Runs throughout both camera modes (ADR-0003) so mount movement
/// across a mode switch is detected. Used for relative change detection only — Core Motion publishes
/// no accuracy specification, and magnetometer yaw is not used (arbitrary-X reference frames).
final class MotionService {
    private let manager = CMMotionManager()
    private let queue: OperationQueue = {
        let q = OperationQueue()
        q.name = "smartbeam.motion"
        q.maxConcurrentOperationCount = 1
        q.qualityOfService = .userInitiated
        return q
    }()
    private let snapshot: SensorSnapshot
    private var stability = StabilityDetector()   // accessed only on `queue`

    private(set) var referenceFrame: CMAttitudeReferenceFrame = .xArbitraryZVertical
    var isAvailable: Bool { manager.isDeviceMotionAvailable }

    init(snapshot: SensorSnapshot) { self.snapshot = snapshot }

    func start(rateHz: Double = 100) {
        guard manager.isDeviceMotionAvailable, !manager.isDeviceMotionActive else { return }
        manager.deviceMotionUpdateInterval = 1.0 / rateHz
        let frames = CMMotionManager.availableAttitudeReferenceFrames()
        referenceFrame = frames.contains(.xArbitraryCorrectedZVertical) ? .xArbitraryCorrectedZVertical : .xArbitraryZVertical
        manager.startDeviceMotionUpdates(using: referenceFrame, to: queue) { [weak self] motion, _ in
            guard let self, let m = motion else { return }
            self.handle(m)
        }
    }

    func stop() {
        manager.stopDeviceMotionUpdates()
        queue.addOperation { [weak self] in self?.stability.reset() }
    }

    private func handle(_ m: CMDeviceMotion) {
        let g = m.gravity
        let (pitch, roll) = AimMath.pitchRoll(gravityX: g.x, gravityY: g.y, gravityZ: g.z)
        let r = m.rotationRate
        let rotDeg = (r.x * r.x + r.y * r.y + r.z * r.z).squareRoot() * 180 / .pi
        let a = m.userAcceleration
        let accG = (a.x * a.x + a.y * a.y + a.z * a.z).squareRoot()
        stability.add(time: m.timestamp, rotationDegPerS: rotDeg, userAccelG: accG)
        let pose = PoseBody(pitchDeg: pitch, rollDeg: roll, yawDeg: m.attitude.yaw * 180 / .pi,
                            rotationRateDegPerS: rotDeg, userAccelG: accG,
                            gravityX: g.x, gravityY: g.y, gravityZ: g.z)
        snapshot.update(pose: pose, stable: stability.isStable)
    }
}
