import SwiftUI
import SmartBeamKit

/// Measurement mode (AVFoundation only): camera preview, lock status, manual exposure, focus lock.
/// Captures are normally triggered by the workstation (`capture_measurement`); a local test button sends the
/// same frame type for bench checks.
struct MeasurementView: View {
    @EnvironmentObject private var model: AppModel
    @EnvironmentObject private var coordinator: CaptureCoordinator

    /// log10 of exposure duration in seconds.
    @State private var logDuration = log10(1.0 / 250)
    @State private var iso = 100.0
    @State private var lensPosition = 0.8
    @State private var busy = false
    @State private var message: String?

    private var active: Bool { coordinator.mode == .measurement }
    private var caps: CapabilitiesBody? { model.capabilities }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    if active {
                        CameraPreview(session: model.camera.session).frame(height: 300).listRowInsets(EdgeInsets())
                        Button("Stop camera") { Task { await model.stopCamera() } }
                    } else {
                        Button("Start measurement camera") { Task { await model.startMeasurementMode() } }
                    }
                } footer: {
                    Text("Preview JPEG is for framing only and never enters the measurement pipeline.")
                }

                Section("Lock status") {
                    LockRow(name: "Exposure", locked: model.cameraState.exposureLocked)
                    LockRow(name: "Focus", locked: model.cameraState.focusLocked)
                    LockRow(name: "White balance", locked: model.cameraState.whiteBalanceLocked)
                    LabeledContent("Current", value: currentExposureText)
                    LabeledContent("Mount", value: model.isStable ? "stable" : "moving")
                }

                Section("Exposure (custom)") {
                    let minD = log10(max(caps?.minExposureS ?? 1e-5, 1e-6)), maxD = log10(max(caps?.maxExposureS ?? 0.5, 1e-5))
                    LabeledContent("Duration", value: String(format: "1/%.0f s", 1 / pow(10, logDuration)))
                    Slider(value: $logDuration, in: minD...max(maxD, minD + 0.1))
                    LabeledContent("ISO", value: String(format: "%.0f", iso))
                    Slider(value: $iso, in: (caps?.minIso ?? 25)...max(caps?.maxIso ?? 3200, (caps?.minIso ?? 25) + 1))
                    Button("Apply exposure") { run { _ = try await model.camera.setExposure(durationS: pow(10, logDuration), iso: iso) } }
                        .disabled(!active || busy)
                }

                Section("Focus and white balance") {
                    LabeledContent("Lens position", value: String(format: "%.3f", lensPosition))
                    Slider(value: $lensPosition, in: 0...1)
                    Button("Lock focus at lens position") { run { try await model.camera.lockFocus(lensPosition: Float(lensPosition)) } }
                        .disabled(!active || busy)
                    Button("Lock white balance") { run { try model.camera.setLocks(exposure: nil, focus: nil, whiteBalance: true) } }
                        .disabled(!active || busy)
                    Button("Unlock all (auto)") { run { try model.camera.setLocks(exposure: false, focus: false, whiteBalance: false) } }
                        .disabled(!active || busy)
                }

                Section {
                    Toggle("Stream preview to workstation", isOn: Binding(get: { model.previewStreaming }, set: { model.setPreviewStreaming($0) }))
                        .disabled(!active)
                    Toggle("Bayer RAW → linear gray16 (experimental)", isOn: $model.preferRaw)
                        .disabled(!(caps?.supportsRaw ?? false))
                    Button("Capture test frame and send") {
                        run {
                            let (ok, msg) = await model.execute(CommandBody(name: "capture_measurement", args: ["purpose": .string("test"), "count": .number(1)]))
                            if !ok { throw CameraError.captureFailed(msg ?? "unknown") }
                        }
                    }
                    .disabled(!model.linkState.isConnected || busy)
                } header: { Text("Capture") } footer: {
                    Text("Default measurement frames are the video luma plane (gray8, non-linear). The RAW path linearity is NOT validated.")
                }

                if let m = message ?? model.lastCapture {
                    Section { Text(m).font(.footnote) }
                }
            }
            .navigationTitle("Measure")
        }
    }

    private var currentExposureText: String {
        guard let d = model.cameraState.exposureDurationS, let i = model.cameraState.iso, d > 0 else { return "—" }
        let lens = model.cameraState.lensPosition.map { String(format: ", lens %.3f", $0) } ?? ""
        return String(format: "1/%.0f s, ISO %.0f", 1 / d, i) + lens
    }

    @MainActor
    private func run(_ work: @escaping @MainActor () async throws -> Void) {
        busy = true
        Task {
            do { try await work(); message = "OK" } catch { message = error.localizedDescription }
            busy = false
        }
    }
}

private struct LockRow: View {
    let name: String
    let locked: Bool
    var body: some View {
        LabeledContent(name) {
            Label(locked ? "locked" : "auto", systemImage: locked ? "lock.fill" : "lock.open")
                .foregroundStyle(locked ? Color.green : Color.orange)
        }
    }
}
