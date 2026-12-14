import Foundation
import AVFoundation

/// The camera has exactly one owner at a time (ADR-0003; Apple DTS: only one capture session can run and
/// ARKit needs its own). Every mode change goes through `switchTo`, which fully stops the current owner
/// before starting the next. Core Motion is independent and keeps running.
enum CaptureMode: String {
    case idle, qrScan, arAlignment, measurement
}

@MainActor
final class CaptureCoordinator: ObservableObject {
    @Published private(set) var mode: CaptureMode = .idle
    @Published private(set) var isSwitching = false
    @Published private(set) var lastError: String?

    let qr: QRScanner
    let ar: ARAlignmentService
    let camera: CameraService
    private var chain: Task<Void, Never>?

    /// VERIFY ON DEVICE: time for the camera hardware to be released after ARSession.pause().
    private let arReleaseDelayNs: UInt64 = 300_000_000

    init(qr: QRScanner, ar: ARAlignmentService, camera: CameraService) {
        self.qr = qr; self.ar = ar; self.camera = camera
    }

    /// Serialised mode switch. Returns when the target mode is active (or throws).
    func switchTo(_ target: CaptureMode) async throws {
        let previous = chain
        let work = Task { () async throws -> Void in
            _ = await previous?.value
            try await self.perform(target)
        }
        chain = Task { _ = try? await work.value }
        do { try await work.value; lastError = nil }
        catch { lastError = error.localizedDescription; throw error }
    }

    private func perform(_ target: CaptureMode) async throws {
        guard target != mode else { return }
        isSwitching = true
        defer { isSwitching = false }

        switch mode {
        case .idle: break
        case .qrScan: await qr.stop()
        case .arAlignment:
            ar.pause()
            try? await Task.sleep(nanoseconds: arReleaseDelayNs)
        case .measurement: await camera.stop()
        }
        mode = .idle

        guard !ar.isRunning, !camera.isRunning, !qr.isRunning else {
            assertionFailure("camera owners overlap")
            throw CameraError.captureFailed("previous camera owner did not stop")
        }

        switch target {
        case .idle: break
        case .qrScan: try await qr.start()
        case .arAlignment: ar.run()
        case .measurement: try await camera.start()
        }
        mode = target
    }
}

/// QR pairing-code scanner with its own short-lived AVCaptureSession (also coordinated).
final class QRScanner: NSObject, AVCaptureMetadataOutputObjectsDelegate, @unchecked Sendable {
    let session = AVCaptureSession()
    private let queue = DispatchQueue(label: "smartbeam.qr")
    private var configured = false
    /// Called on the main queue with each decoded QR payload.
    var onCode: ((String) -> Void)?

    var isRunning: Bool { session.isRunning }

    func start() async throws {
        try await withCheckedThrowingContinuation { (c: CheckedContinuation<Void, Error>) in
            queue.async {
                do {
                    try self.configureIfNeeded()
                    if !self.session.isRunning { self.session.startRunning() }
                    c.resume()
                } catch { c.resume(throwing: error) }
            }
        }
    }

    func stop() async {
        await withCheckedContinuation { (c: CheckedContinuation<Void, Never>) in
            queue.async { if self.session.isRunning { self.session.stopRunning() }; c.resume() }
        }
    }

    private func configureIfNeeded() throws {
        guard !configured else { return }
        guard let dev = AVCaptureDevice.default(.builtInWideAngleCamera, for: .video, position: .back) else { throw CameraError.noCamera }
        session.beginConfiguration()
        defer { session.commitConfiguration() }
        let input = try AVCaptureDeviceInput(device: dev)
        let output = AVCaptureMetadataOutput()
        guard session.canAddInput(input), session.canAddOutput(output) else { throw CameraError.captureFailed("QR session setup") }
        session.addInput(input)
        session.addOutput(output)
        output.setMetadataObjectsDelegate(self, queue: .main)
        if output.availableMetadataObjectTypes.contains(.qr) { output.metadataObjectTypes = [.qr] }
        configured = true
    }

    func metadataOutput(_ output: AVCaptureMetadataOutput, didOutput metadataObjects: [AVMetadataObject], from connection: AVCaptureConnection) {
        for case let code as AVMetadataMachineReadableCodeObject in metadataObjects where code.type == .qr {
            if let s = code.stringValue { onCode?(s) }
        }
    }
}
