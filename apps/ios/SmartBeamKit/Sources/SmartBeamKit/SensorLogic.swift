import Foundation

/// Mount stability from Core Motion samples. Thresholds default to the desktop blocking code
/// `MOUNT_UNSTABLE` (> 0.5 °/s or > 0.02 g). Stable = every sample in the trailing window is below both.
public struct StabilityDetector: Sendable {
    public var maxRotationDegPerS: Double
    public var maxUserAccelG: Double
    public var window: TimeInterval
    private var samples: [(t: TimeInterval, rot: Double, acc: Double)] = []

    public init(maxRotationDegPerS: Double = 0.5, maxUserAccelG: Double = 0.02, window: TimeInterval = 1.0) {
        self.maxRotationDegPerS = maxRotationDegPerS; self.maxUserAccelG = maxUserAccelG; self.window = window
    }

    public mutating func add(time: TimeInterval, rotationDegPerS: Double, userAccelG: Double) {
        samples.append((time, rotationDegPerS, userAccelG))
        let cutoff = time - window
        if let firstKeep = samples.firstIndex(where: { $0.t >= cutoff }), firstKeep > 0 {
            samples.removeFirst(firstKeep)
        }
    }

    /// Requires the window to be (nearly) filled before reporting stable.
    public var isStable: Bool {
        guard let first = samples.first, let last = samples.last, last.t - first.t >= window * 0.8 else { return false }
        return samples.allSatisfy { $0.rot <= maxRotationDegPerS && $0.acc <= maxUserAccelG }
    }

    public mutating func reset() { samples.removeAll() }
}

/// Camera-to-screen distance from an ARKit sceneDepth map (Float32 metres) and confidence map
/// (ARConfidenceLevel raw values 0 = low, 1 = medium, 2 = high).
public enum DepthStatistics {
    public struct Result: Equatable, Sendable {
        public var medianMeters: Double
        /// Fraction of samples in the region with high confidence.
        public var highConfidenceFraction: Double
        public var sampleCount: Int
    }

    public enum Rejection: Error, Equatable { case insufficientConfidence(Double), beyondRange(Double), noSamples }

    /// - regionFraction: side length of the centred square region relative to each dimension (0.2 = central 20 % × 20 %).
    /// - maxRangeMeters: LiDAR is used only up to ~4 m (feasibility study §3).
    public static func centralMedian(depth: [Float], confidence: [UInt8], width: Int, height: Int,
                                     regionFraction: Double = 0.2, highConfidence: UInt8 = 2,
                                     minHighFraction: Double = 0.5, maxRangeMeters: Double = 4.0) -> Swift.Result<Result, Rejection> {
        guard width > 0, height > 0, depth.count >= width * height, confidence.count >= width * height else { return .failure(.noSamples) }
        let rw = max(1, Int(Double(width) * regionFraction)), rh = max(1, Int(Double(height) * regionFraction))
        let x0 = (width - rw) / 2, y0 = (height - rh) / 2
        var good: [Float] = []
        good.reserveCapacity(rw * rh)
        for y in y0..<(y0 + rh) {
            for x in x0..<(x0 + rw) {
                let i = y * width + x
                let d = depth[i]
                if confidence[i] >= highConfidence, d.isFinite, d > 0 { good.append(d) }
            }
        }
        let total = rw * rh
        let frac = Double(good.count) / Double(total)
        guard !good.isEmpty else { return .failure(.noSamples) }
        guard frac >= minHighFraction else { return .failure(.insufficientConfidence(frac)) }
        good.sort()
        let mid = good.count / 2
        let median = good.count % 2 == 1 ? Double(good[mid]) : (Double(good[mid - 1]) + Double(good[mid])) / 2
        guard median <= maxRangeMeters else { return .failure(.beyondRange(median)) }
        return .success(Result(medianMeters: median, highConfidenceFraction: frac, sampleCount: good.count))
    }
}

/// Exponential reconnect backoff 0.5 s → 8 s with ±20 % jitter (PROTOCOL.md §Reconnection).
public struct ReconnectBackoff: Sendable {
    public var initial: TimeInterval = 0.5
    public var maximum: TimeInterval = 8
    public var jitter: Double = 0.2
    public private(set) var attempt = 0

    public init() {}

    /// Base delay (no jitter) for the given attempt index.
    public func baseDelay(attempt n: Int) -> TimeInterval { min(maximum, initial * pow(2, Double(min(n, 16)))) }

    public mutating func nextDelay<G: RandomNumberGenerator>(using rng: inout G) -> TimeInterval {
        let base = baseDelay(attempt: attempt)
        attempt += 1
        let j = Double.random(in: -jitter...jitter, using: &rng)
        return max(0.1, base * (1 + j))
    }

    public mutating func nextDelay() -> TimeInterval { var g = SystemRandomNumberGenerator(); return nextDelay(using: &g) }

    public mutating func reset() { attempt = 0 }
}
