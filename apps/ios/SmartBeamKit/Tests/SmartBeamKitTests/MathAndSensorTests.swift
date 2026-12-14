import XCTest
@testable import SmartBeamKit

final class MathAndSensorTests: XCTestCase {
    func testInclinationSignAndScale() {
        // 100 mm below the lamp centre at D = 10 m → −1.0 % (UN R48: − = down).
        XCTAssertEqual(AimMath.inclinationPercent(deltaYmm: -100, distanceMm: 10_000)!, -1.0, accuracy: 1e-12)
        XCTAssertNil(AimMath.inclinationPercent(deltaYmm: 1, distanceMm: 0))
        XCTAssertEqual(AimMath.percentToDegrees(1), 0.5729, accuracy: 1e-3)
        XCTAssertEqual(AimMath.degreesToPercent(AimMath.percentToDegrees(-1.3)), -1.3, accuracy: 1e-12)
        XCTAssertEqual(AimMath.verticalAngleDeg(deltaYmm: -100, distanceMm: 10_000)!, -0.5729, accuracy: 1e-3)
        XCTAssertEqual(AimMath.horizontalDeviationDeg(deltaXmm: 100, distanceMm: 10_000)!, 0.5729, accuracy: 1e-3)
    }

    func testPitchRollFromGravity() {
        let upright = AimMath.pitchRoll(gravityX: 0, gravityY: -1, gravityZ: 0)
        XCTAssertEqual(upright.pitchDeg, 0, accuracy: 1e-9); XCTAssertEqual(upright.rollDeg, 0, accuracy: 1e-9)
        let up = AimMath.pitchRoll(gravityX: 0, gravityY: 0, gravityZ: 1) // camera pointing at the sky
        XCTAssertEqual(up.pitchDeg, 90, accuracy: 1e-9)
        let landscape = AimMath.pitchRoll(gravityX: 1, gravityY: 0, gravityZ: 0)
        XCTAssertEqual(landscape.rollDeg, 90, accuracy: 1e-9)
        XCTAssertEqual(AimMath.levelDeviationDeg(rollDeg: 91.5), 1.5, accuracy: 1e-9)
        XCTAssertEqual(AimMath.levelDeviationDeg(rollDeg: -88), 2, accuracy: 1e-9)
        XCTAssertEqual(AimMath.levelDeviationDeg(rollDeg: 0.3), 0.3, accuracy: 1e-9)
    }

    func testStabilityDetector() {
        var s = StabilityDetector(window: 1.0)
        for i in 0..<100 { s.add(time: Double(i) * 0.01, rotationDegPerS: 0.1, userAccelG: 0.005) }
        XCTAssertTrue(s.isStable)
        s.add(time: 1.0, rotationDegPerS: 2.0, userAccelG: 0.0)
        XCTAssertFalse(s.isStable)
        for i in 101..<260 { s.add(time: Double(i) * 0.01, rotationDegPerS: 0.1, userAccelG: 0.005) }
        XCTAssertTrue(s.isStable)
    }

    func testDepthCentralMedian() {
        let w = 10, h = 10
        var depth = [Float](repeating: 2.0, count: w * h)
        var conf = [UInt8](repeating: 2, count: w * h)
        depth[5 * w + 5] = 9 // outlier inside the central region does not move the median
        switch DepthStatistics.centralMedian(depth: depth, confidence: conf, width: w, height: h, regionFraction: 0.4) {
        case .success(let r): XCTAssertEqual(r.medianMeters, 2.0, accuracy: 1e-6); XCTAssertEqual(r.highConfidenceFraction, 1)
        case .failure(let e): XCTFail("\(e)")
        }
        conf = [UInt8](repeating: 1, count: w * h)
        XCTAssertEqual(DepthStatistics.centralMedian(depth: depth, confidence: conf, width: w, height: h), .failure(.noSamples))
        depth = [Float](repeating: 4.5, count: w * h); conf = [UInt8](repeating: 2, count: w * h)
        XCTAssertEqual(DepthStatistics.centralMedian(depth: depth, confidence: conf, width: w, height: h), .failure(.beyondRange(4.5)))
    }

    func testBackoffGrowsAndCaps() {
        var b = ReconnectBackoff()
        XCTAssertEqual(b.baseDelay(attempt: 0), 0.5)
        XCTAssertEqual(b.baseDelay(attempt: 4), 8)
        XCTAssertEqual(b.baseDelay(attempt: 10), 8)
        for _ in 0..<20 { let d = b.nextDelay(); XCTAssertLessThanOrEqual(d, 8 * 1.2 + 1e-9); XCTAssertGreaterThanOrEqual(d, 0.1) }
        b.reset(); XCTAssertEqual(b.attempt, 0)
    }
}
