import SwiftUI

/// Diagnostics: link state, device identity, runtime capabilities, live pose, event log.
struct StatusView: View {
    @EnvironmentObject private var model: AppModel
    @EnvironmentObject private var coordinator: CaptureCoordinator

    var body: some View {
        NavigationStack {
            List {
                Section("Link") {
                    LabeledContent("State", value: stateText)
                    LabeledContent("RTT", value: model.rttMs.map { String(format: "%.0f ms", $0) } ?? "—")
                    if let d = model.pairedDesktop {
                        LabeledContent("Workstation", value: "\(d.desktopName) (\(d.host):\(d.port))")
                    }
                    LabeledContent("Device ID") { Text(model.deviceId).font(.caption.monospaced()).textSelection(.enabled) }
                    HStack {
                        Button("Reconnect") { model.link.connect() }
                        Spacer()
                        Button("Disconnect", role: .destructive) { model.link.disconnect() }
                    }
                    .buttonStyle(.borderless)
                    .disabled(model.pairedDesktop == nil)
                }

                Section("Camera owner") {
                    LabeledContent("Mode", value: coordinator.mode.rawValue)
                    if let e = coordinator.lastError { Text(e).foregroundStyle(.red).font(.footnote) }
                }

                Section("Pose (Core Motion, relative use only)") {
                    LabeledContent("Pitch / roll", value: String(format: "%+.2f° / %+.2f°", model.pose.pitchDeg, model.pose.rollDeg))
                    LabeledContent("Rotation rate", value: String(format: "%.2f °/s", model.pose.rotationRateDegPerS))
                    LabeledContent("User acceleration", value: String(format: "%.4f g", model.pose.userAccelG))
                    LabeledContent("Stable", value: model.isStable ? "yes" : "no")
                }

                Section("Capabilities (probed at runtime)") {
                    if model.capabilityLines.isEmpty { Text("Probing…").foregroundStyle(.secondary) }
                    ForEach(Array(model.capabilityLines.enumerated()), id: \.offset) { _, line in
                        LabeledContent(line.0, value: line.1)
                    }
                }

                Section("Log") {
                    ForEach(Array(model.log.reversed().enumerated()), id: \.offset) { _, line in
                        Text(line).font(.caption.monospaced())
                    }
                }
            }
            .navigationTitle("Status")
        }
    }

    private var stateText: String {
        switch model.linkState {
        case .connected(let id): return "connected (\(id.prefix(8))…)"
        case .connecting: return "connecting"
        case .handshaking: return "authenticating"
        case .waiting(let s): return s
        case .reconnecting(let d, _): return String(format: "retry in %.1f s", d)
        case .failed(let s): return "failed: \(s)"
        case .unpaired(let s): return s ?? "not paired"
        case .idle: return "idle"
        }
    }
}
