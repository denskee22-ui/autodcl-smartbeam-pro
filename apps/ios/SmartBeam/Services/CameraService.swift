import Foundation
import AVFoundation
import CoreImage
import ImageIO
import SmartBeamKit

/// A frame ready to be sent; `body.payloadSha256` is filled in by `BinaryFrame.makeSigned`.
struct CapturedFrame {
    var body: FrameBody
    var payload: Data
}

struct CameraCapabilities: Equatable {
    var minIso: Double = 0, maxIso: Double = 0
    var minExposureS: Double = 0, maxExposureS: Double = 0
    var supportsRaw = false
    var maxBracketCount = 0
    var maxWidth = 0, maxHeight = 0
    var lensPositionLockSupported = false
}

enum CameraError: LocalizedError {
    case noCamera, notConfigured, notRunning, rawUnsupported, timeout, captureFailed(String)
    var errorDescription: String? {
        switch self {
        case .noCamera: return "Back wide-angle camera not available"
        case .notConfigured: return "Camera not configured"
        case .notRunning: return "Measurement camera is not running"
        case .rawUnsupported: return "Bayer RAW capture is not supported in the active format"
        case .timeout: return "Timed out waiting for a camera frame"
        case .captureFailed(let s): return "Capture failed: \(s)"
        }
    }
}

/// AVFoundation measurement mode (ADR-0003 mode 2): back wide camera, custom exposure, locked focus/WB,
/// video HDR off, stabilisation off. Never runs while the ARSession runs (CaptureCoordinator).
///
/// Outputs:
/// - preview: downscaled JPEG (≤ 960 px, ~10 fps) — operator framing only, never measurement;
/// - measurement (default): luma plane of 420f video → `gray8_srgb`, flagged `linear = false`
///   (video Y' is gamma-encoded and tone-mapped; Apple does not claim linear video);
/// - measurement (EXPERIMENTAL): Bayer RAW still → CIRAWFilter → `gray16le_linear`. Linearity is NOT validated
///   (VALIDATION.md T-LIN); see `renderLinearGray16`.
final class CameraService: NSObject, @unchecked Sendable {
    let session = AVCaptureSession()
    private let sessionQueue = DispatchQueue(label: "smartbeam.camera.session")
    private let videoQueue = DispatchQueue(label: "smartbeam.camera.video", qos: .userInitiated)
    private let rawQueue = DispatchQueue(label: "smartbeam.camera.raw", qos: .userInitiated)
    private let videoOutput = AVCaptureVideoDataOutput()
    private let photoOutput = AVCapturePhotoOutput()
    private let ciContext = CIContext(options: [.cacheIntermediates: false])
    private let snapshot: SensorSnapshot

    private var device: AVCaptureDevice?
    private(set) var isConfigured = false
    private(set) var capabilities = CameraCapabilities()

    // videoQueue state
    private var lumaWaiters: [UUID: CheckedContinuation<CapturedFrame, Error>] = [:]
    private var lastPreviewT: Double = 0
    private var lastStateT: Double = 0
    typealias VideoIntrinsics = (k: [Double], width: Int, height: Int)
    private var videoIntrinsics: VideoIntrinsics?

    // lock-protected flags
    private let flagLock = NSLock()
    private var _previewStreaming = false
    var previewStreaming: Bool {
        get { flagLock.withLock { _previewStreaming } }
        set { flagLock.withLock { _previewStreaming = newValue } }
    }

    // sessionQueue state
    private var rawDelegates: [Int64: RawCaptureDelegate] = [:]

    /// Called on the video queue with a preview JPEG (≈10 Hz while `previewStreaming`).
    var onPreviewFrame: ((CapturedFrame) -> Void)?

    init(snapshot: SensorSnapshot) { self.snapshot = snapshot }

    // MARK: Configuration

    func configure() async throws {
        try await onSessionQueue { try self.configureLocked() }
    }

    private func configureLocked() throws {
        if isConfigured { return }
        guard let dev = AVCaptureDevice.default(.builtInWideAngleCamera, for: .video, position: .back) else { throw CameraError.noCamera }
        session.beginConfiguration()
        defer { session.commitConfiguration() }
        session.sessionPreset = .inputPriority
        let input = try AVCaptureDeviceInput(device: dev)
        guard session.canAddInput(input) else { throw CameraError.captureFailed("cannot add camera input") }
        session.addInput(input)

        videoOutput.videoSettings = [kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_420YpCbCr8BiPlanarFullRange]
        videoOutput.alwaysDiscardsLateVideoFrames = true
        videoOutput.setSampleBufferDelegate(self, queue: videoQueue)
        guard session.canAddOutput(videoOutput), session.canAddOutput(photoOutput) else { throw CameraError.captureFailed("cannot add outputs") }
        session.addOutput(videoOutput)
        session.addOutput(photoOutput)

        try dev.lockForConfiguration()
        if let f = Self.measurementFormat(dev) { dev.activeFormat = f }
        if dev.activeFormat.isVideoHDRSupported {
            dev.automaticallyAdjustsVideoHDREnabled = false
            dev.isVideoHDREnabled = false
        }
        dev.isSubjectAreaChangeMonitoringEnabled = false
        if dev.isLowLightBoostSupported { dev.automaticallyEnablesLowLightBoostWhenAvailable = false }
        dev.unlockForConfiguration()

        // Largest photo size not exceeding the 12 MP class: 48 MP Bayer RAW is not offered (only ProRAW).
        // VERIFY ON DEVICE: which supportedMaxPhotoDimensions accept Bayer RAW on iPhone 15 Pro.
        let dims = dev.activeFormat.supportedMaxPhotoDimensions.filter { $0.width <= 4032 }
        if let best = dims.max(by: { Int($0.width) * Int($0.height) < Int($1.width) * Int($1.height) }) {
            photoOutput.maxPhotoDimensions = best
        }

        if let c = videoOutput.connection(with: .video) {
            if c.isVideoStabilizationSupported { c.preferredVideoStabilizationMode = .off }
            if c.isCameraIntrinsicMatrixDeliverySupported { c.isCameraIntrinsicMatrixDeliveryEnabled = true }
        }

        device = dev
        let fmt = dev.activeFormat
        let vd = CMVideoFormatDescriptionGetDimensions(fmt.formatDescription)
        let pd = photoOutput.maxPhotoDimensions
        capabilities = CameraCapabilities(
            minIso: Double(fmt.minISO), maxIso: Double(fmt.maxISO),
            minExposureS: fmt.minExposureDuration.seconds, maxExposureS: fmt.maxExposureDuration.seconds,
            supportsRaw: bayerRawFormat != nil,
            maxBracketCount: photoOutput.maxBracketedCapturePhotoCount,
            maxWidth: Int(max(vd.width, pd.width)), maxHeight: Int(max(vd.height, pd.height)),
            lensPositionLockSupported: dev.isLockingFocusWithCustomLensPositionSupported)
        isConfigured = true
    }

    /// 420f, 4:3, ≤ 4032 px wide, ≥ 30 fps capable, largest area.
    private static func measurementFormat(_ dev: AVCaptureDevice) -> AVCaptureDevice.Format? {
        dev.formats.filter { f in
            let d = CMVideoFormatDescriptionGetDimensions(f.formatDescription)
            return CMFormatDescriptionGetMediaSubType(f.formatDescription) == kCVPixelFormatType_420YpCbCr8BiPlanarFullRange
                && Int(d.width) * 3 == Int(d.height) * 4 && d.width <= 4032
                && f.videoSupportedFrameRateRanges.contains { $0.maxFrameRate >= 30 }
        }.max { a, b in
            let da = CMVideoFormatDescriptionGetDimensions(a.formatDescription), db = CMVideoFormatDescriptionGetDimensions(b.formatDescription)
            return Int(da.width) * Int(da.height) < Int(db.width) * Int(db.height)
        }
    }

    private var bayerRawFormat: OSType? {
        photoOutput.availableRawPhotoPixelFormatTypes.first { AVCapturePhotoOutput.isBayerRAWPixelFormat($0) }
    }

    // MARK: Run state

    func start() async throws {
        try await configure()
        await runOnSessionQueue { if !self.session.isRunning { self.session.startRunning() } }
    }

    func stop() async {
        previewStreaming = false
        await runOnSessionQueue { if self.session.isRunning { self.session.stopRunning() } }
        snapshot.update(camera: .init())
        videoQueue.async {
            let waiters = self.lumaWaiters; self.lumaWaiters = [:]
            waiters.values.forEach { $0.resume(throwing: CameraError.notRunning) }
        }
    }

    var isRunning: Bool { session.isRunning }

    // MARK: Exposure / focus / white balance

    /// Custom exposure, clamped to the active format's limits. Returns the applied (duration s, ISO).
    @discardableResult
    func setExposure(durationS: Double, iso: Double) async throws -> (Double, Double) {
        guard let dev = device else { throw CameraError.notConfigured }
        let f = dev.activeFormat
        let d = min(max(durationS, f.minExposureDuration.seconds), f.maxExposureDuration.seconds)
        let i = Float(min(max(iso, Double(f.minISO)), Double(f.maxISO)))
        try dev.lockForConfiguration()
        defer { dev.unlockForConfiguration() }
        // VERIFY ON DEVICE: durations longer than activeVideoMaxFrameDuration may be limited by the frame rate.
        await withCheckedContinuation { (c: CheckedContinuation<Void, Never>) in
            dev.setExposureModeCustom(duration: CMTime(seconds: d, preferredTimescale: 1_000_000_000), iso: i) { _ in c.resume() }
        }
        return (d, Double(i))
    }

    /// Locks focus at a calibration lens position (0…1; not a physical distance, not consistent between devices).
    func lockFocus(lensPosition: Float) async throws {
        guard let dev = device else { throw CameraError.notConfigured }
        guard dev.isLockingFocusWithCustomLensPositionSupported else { throw CameraError.captureFailed("custom lens position not supported") }
        try dev.lockForConfiguration()
        defer { dev.unlockForConfiguration() }
        await withCheckedContinuation { (c: CheckedContinuation<Void, Never>) in
            dev.setFocusModeLocked(lensPosition: min(max(lensPosition, 0), 1)) { _ in c.resume() }
        }
    }

    /// `true` locks at the current value, `false` returns to continuous auto, `nil` leaves unchanged.
    func setLocks(exposure: Bool?, focus: Bool?, whiteBalance: Bool?) throws {
        guard let dev = device else { throw CameraError.notConfigured }
        try dev.lockForConfiguration()
        defer { dev.unlockForConfiguration() }
        if let e = exposure {
            if e { if dev.exposureMode != .custom, dev.isExposureModeSupported(.locked) { dev.exposureMode = .locked } }
            else if dev.isExposureModeSupported(.continuousAutoExposure) { dev.exposureMode = .continuousAutoExposure }
        }
        if let f = focus {
            if f { if dev.isFocusModeSupported(.locked) { dev.focusMode = .locked } }
            else if dev.isFocusModeSupported(.continuousAutoFocus) { dev.focusMode = .continuousAutoFocus }
        }
        if let w = whiteBalance {
            if w { if dev.isWhiteBalanceModeSupported(.locked) { dev.whiteBalanceMode = .locked } }
            else if dev.isWhiteBalanceModeSupported(.continuousAutoWhiteBalance) { dev.whiteBalanceMode = .continuousAutoWhiteBalance }
        }
    }

    // MARK: Measurement capture

    /// Next video frame's luma plane as gray8 (non-linear).
    func captureLumaFrame(timeout: TimeInterval = 3) async throws -> CapturedFrame {
        guard session.isRunning else { throw CameraError.notRunning }
        let id = UUID()
        return try await withCheckedThrowingContinuation { cont in
            videoQueue.async { self.lumaWaiters[id] = cont }
            videoQueue.asyncAfter(deadline: .now() + timeout) {
                if let c = self.lumaWaiters.removeValue(forKey: id) { c.resume(throwing: CameraError.timeout) }
            }
        }
    }

    /// EXPERIMENTAL: Bayer RAW still → linear gray16. See `renderLinearGray16` for caveats.
    func captureRawFrame() async throws -> CapturedFrame {
        guard session.isRunning else { throw CameraError.notRunning }
        guard let rawType = bayerRawFormat else { throw CameraError.rawUnsupported }
        let settings = AVCapturePhotoSettings(rawPixelFormatType: rawType)
        settings.maxPhotoDimensions = photoOutput.maxPhotoDimensions
        let pose = snapshot.pose
        let cam = snapshot.camera
        let videoK: VideoIntrinsics? = await withCheckedContinuation { c in videoQueue.async { c.resume(returning: self.videoIntrinsics) } }
        let lidar = snapshot.alignmentDistanceIfMountUnmoved()

        let dng: (Data, Int64) = try await withCheckedThrowingContinuation { cont in
            sessionQueue.async {
                let d = RawCaptureDelegate { [weak self] result in
                    self?.sessionQueue.async { self?.rawDelegates[settings.uniqueID] = nil }
                    cont.resume(with: result)
                }
                self.rawDelegates[settings.uniqueID] = d
                self.photoOutput.capturePhoto(with: settings, delegate: d)
            }
        }

        return try await withCheckedThrowingContinuation { cont in
            rawQueue.async {
                do {
                    let (pixels, w, h) = try self.renderLinearGray16(dng: dng.0)
                    var k: [Double]?
                    if let v = videoK, v.width * h == v.height * w {   // same aspect: scale video intrinsics (UNVERIFIED)
                        let s = Double(w) / Double(v.width)
                        k = v.k.map { $0 * s }
                    }
                    let body = FrameBody(stream: .measurement, format: .gray16leLinear, width: w, height: h,
                                         exposureDurationS: cam.exposureDurationS ?? 0, iso: cam.iso ?? 0,
                                         linear: true, clipLevel: 1.0,   // VERIFY: true RAW clip level after CIRAWFilter is unvalidated
                                         exposureLocked: cam.exposureLocked, focusLocked: cam.focusLocked,
                                         whiteBalanceLocked: cam.whiteBalanceLocked, pose: pose,
                                         intrinsics: k, distortion: nil, lidarScreenDistanceMm: lidar,
                                         captureTimestampNs: dng.1, payloadSha256: "")
                    cont.resume(returning: CapturedFrame(body: body, payload: pixels))
                } catch { cont.resume(throwing: error) }
            }
        }
    }

    /// EXPERIMENTAL — demosaic + linearisation through CIRAWFilter, then conversion to a single linear gray channel.
    /// Settings aim to disable tone boost, local tone mapping, gamut mapping and lens correction so the output is
    /// as close to scene-linear as Core Image allows. This MUST be validated empirically (exposure sweep, T-LIN)
    /// before `linear = true` frames are trusted. A more direct alternative (TODO): 2×2-bin the Bayer CVPixelBuffer
    /// (`AVCapturePhoto.pixelBuffer`) after black-level subtraction, avoiding demosaic altogether.
    private func renderLinearGray16(dng: Data) throws -> (Data, Int, Int) {
        guard let raw = CIRAWFilter(imageData: dng, identifierHint: "com.adobe.raw-image") else {
            throw CameraError.captureFailed("CIRAWFilter could not decode RAW data")
        }
        // VERIFY ON DEVICE: property availability/effect of each CIRAWFilter knob on iOS 17.
        raw.boostAmount = 0
        raw.exposure = 0
        raw.baselineExposure = 0
        raw.shadowBias = 0
        raw.isGamutMappingEnabled = false
        raw.isLensCorrectionEnabled = false
        if raw.isLocalToneMapSupported { raw.localToneMapAmount = 0 }
        guard let img = raw.outputImage,
              let linear = CGColorSpace(name: CGColorSpace.linearSRGB),
              let gray = CGColorSpace(name: CGColorSpace.linearGray) else {
            throw CameraError.captureFailed("RAW render failed")
        }
        let ctx = CIContext(options: [.workingColorSpace: linear, .workingFormat: CIFormat.RGBAf, .cacheIntermediates: false])
        let extent = img.extent.integral
        let w = Int(extent.width), h = Int(extent.height)
        var data = Data(count: w * h * 2)
        data.withUnsafeMutableBytes { buf in
            // L16 is native-endian (little-endian on Apple silicon) → matches gray16le.
            ctx.render(img, toBitmap: buf.baseAddress!, rowBytes: w * 2, bounds: extent, format: .L16, colorSpace: gray)
        }
        return (data, w, h)
    }

    // MARK: Helpers

    private func onSessionQueue<T>(_ work: @escaping () throws -> T) async throws -> T {
        try await withCheckedThrowingContinuation { c in sessionQueue.async { c.resume(with: Result { try work() }) } }
    }

    private func runOnSessionQueue(_ work: @escaping () -> Void) async {
        await withCheckedContinuation { c in sessionQueue.async { work(); c.resume() } }
    }
}

// MARK: - Video frames

extension CameraService: AVCaptureVideoDataOutputSampleBufferDelegate {
    func captureOutput(_ output: AVCaptureOutput, didOutput sampleBuffer: CMSampleBuffer, from connection: AVCaptureConnection) {
        guard let pb = CMSampleBufferGetImageBuffer(sampleBuffer) else { return }
        let t = CMSampleBufferGetPresentationTimeStamp(sampleBuffer).seconds
        let w = CVPixelBufferGetWidth(pb), h = CVPixelBufferGetHeight(pb)

        if let att = CMGetAttachment(sampleBuffer, key: kCMSampleBufferAttachmentKey_CameraIntrinsicMatrix, attachmentModeOut: nil) as? Data,
           att.count >= MemoryLayout<matrix_float3x3>.size {
            let m = att.withUnsafeBytes { $0.loadUnaligned(as: matrix_float3x3.self) }
            // Column-major; reference dimensions are those of this buffer.
            videoIntrinsics = ([Double(m.columns.0.x), Double(m.columns.1.y), Double(m.columns.2.x), Double(m.columns.2.y)], w, h)
        }

        if t - lastStateT >= 0.1, let dev = device {
            lastStateT = t
            snapshot.update(camera: .init(exposureDurationS: dev.exposureDuration.seconds, iso: Double(dev.iso),
                                          lensPosition: Double(dev.lensPosition),
                                          exposureLocked: dev.exposureMode == .custom || dev.exposureMode == .locked,
                                          focusLocked: dev.focusMode == .locked,
                                          whiteBalanceLocked: dev.whiteBalanceMode == .locked))
        }

        if let next = lumaWaiters.first {
            lumaWaiters[next.key] = nil
            next.value.resume(returning: makeLumaFrame(pb, timestamp: t))
        }

        if previewStreaming, t - lastPreviewT >= 0.1, let cb = onPreviewFrame, let frame = makePreviewFrame(pb, timestamp: t) {
            lastPreviewT = t
            cb(frame)
        }
    }

    private func makeLumaFrame(_ pb: CVPixelBuffer, timestamp t: Double) -> CapturedFrame {
        CVPixelBufferLockBaseAddress(pb, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(pb, .readOnly) }
        let w = CVPixelBufferGetWidthOfPlane(pb, 0), h = CVPixelBufferGetHeightOfPlane(pb, 0)
        let bpr = CVPixelBufferGetBytesPerRowOfPlane(pb, 0)
        let payload: Data
        if let base = CVPixelBufferGetBaseAddressOfPlane(pb, 0) {
            payload = PixelPacking.packPlane(base: UnsafeRawPointer(base), width: w, height: h, bytesPerRow: bpr)
        } else {
            payload = Data(count: w * h)
        }
        let cam = snapshot.camera
        let k = videoIntrinsics.flatMap { $0.width == w && $0.height == h ? $0.k : nil }
        let body = FrameBody(stream: .measurement, format: .gray8Srgb, width: w, height: h,
                             exposureDurationS: cam.exposureDurationS ?? 0, iso: cam.iso ?? 0,
                             linear: false, clipLevel: 1.0,
                             exposureLocked: cam.exposureLocked, focusLocked: cam.focusLocked, whiteBalanceLocked: cam.whiteBalanceLocked,
                             pose: snapshot.pose, intrinsics: k, distortion: nil,
                             lidarScreenDistanceMm: snapshot.alignmentDistanceIfMountUnmoved(),
                             captureTimestampNs: Int64(t * 1e9), payloadSha256: "")
        return CapturedFrame(body: body, payload: payload)
    }

    private func makePreviewFrame(_ pb: CVPixelBuffer, timestamp t: Double) -> CapturedFrame? {
        let src = CIImage(cvPixelBuffer: pb)
        let longSide = max(src.extent.width, src.extent.height)
        let s = min(1, 960 / longSide)
        let ow = floor(src.extent.width * s), oh = floor(src.extent.height * s)
        let img = src.transformed(by: CGAffineTransform(scaleX: s, y: s)).cropped(to: CGRect(x: 0, y: 0, width: ow, height: oh))
        guard let srgb = CGColorSpace(name: CGColorSpace.sRGB) else { return nil }
        let q = CIImageRepresentationOption(rawValue: kCGImageDestinationLossyCompressionQuality as String)
        guard let jpeg = ciContext.jpegRepresentation(of: img, colorSpace: srgb, options: [q: 0.6]) else { return nil }
        let cam = snapshot.camera
        let body = FrameBody(stream: .preview, format: .jpeg, width: Int(ow), height: Int(oh),
                             exposureDurationS: cam.exposureDurationS ?? 0, iso: cam.iso ?? 0, linear: false, clipLevel: 1.0,
                             exposureLocked: cam.exposureLocked, focusLocked: cam.focusLocked, whiteBalanceLocked: cam.whiteBalanceLocked,
                             pose: snapshot.pose, intrinsics: nil, distortion: nil, lidarScreenDistanceMm: nil,
                             captureTimestampNs: Int64(t * 1e9), payloadSha256: "")
        return CapturedFrame(body: body, payload: jpeg)
    }
}

// MARK: - RAW photo delegate

private final class RawCaptureDelegate: NSObject, AVCapturePhotoCaptureDelegate {
    private var completion: ((Result<(Data, Int64), Error>) -> Void)?
    init(completion: @escaping (Result<(Data, Int64), Error>) -> Void) { self.completion = completion }

    func photoOutput(_ output: AVCapturePhotoOutput, didFinishProcessingPhoto photo: AVCapturePhoto, error: Error?) {
        if let error { finish(.failure(error)); return }
        guard photo.isRawPhoto, let dng = photo.fileDataRepresentation() else {
            finish(.failure(CameraError.captureFailed("no RAW data"))); return
        }
        finish(.success((dng, Int64(photo.timestamp.seconds * 1e9))))
    }

    func photoOutput(_ output: AVCapturePhotoOutput, didFinishCaptureFor resolvedSettings: AVCaptureResolvedPhotoSettings, error: Error?) {
        finish(.failure(error ?? CameraError.captureFailed("capture finished without a RAW photo")))
    }

    private func finish(_ r: Result<(Data, Int64), Error>) {
        guard let c = completion else { return }   // first result wins
        completion = nil
        c(r)
    }
}
