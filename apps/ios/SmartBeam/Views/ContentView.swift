import SwiftUI

/// Four steps: pair with the workstation → align the phone with the screen (AR) → measure → status.
struct ContentView: View {
    @EnvironmentObject private var model: AppModel
    @EnvironmentObject private var coordinator: CaptureCoordinator

    var body: some View {
        TabView(selection: $model.tab) {
            PairingView()
                .tabItem { Label("Pair", systemImage: "qrcode.viewfinder") }
                .tag(AppModel.Tab.pair)
            AlignmentView()
                .tabItem { Label("Align", systemImage: "level") }
                .tag(AppModel.Tab.align)
            MeasurementView()
                .tabItem { Label("Measure", systemImage: "camera.aperture") }
                .tag(AppModel.Tab.measure)
            StatusView()
                .tabItem { Label("Status", systemImage: "antenna.radiowaves.left.and.right") }
                .tag(AppModel.Tab.status)
        }
        .safeAreaInset(edge: .top) { LinkBanner() }
    }
}

/// Compact connection state shown above every tab.
struct LinkBanner: View {
    @EnvironmentObject private var model: AppModel
    @EnvironmentObject private var coordinator: CaptureCoordinator

    var body: some View {
        HStack(spacing: 8) {
            Circle().fill(color).frame(width: 10, height: 10)
            Text(text).font(.footnote).lineLimit(2)
            Spacer()
            Text(coordinator.isSwitching ? "switching…" : coordinator.mode.rawValue)
                .font(.caption.monospaced()).foregroundStyle(.secondary)
        }
        .padding(.horizontal).padding(.vertical, 6)
        .background(.bar)
    }

    private var color: Color {
        switch model.linkState {
        case .connected: return .green
        case .connecting, .handshaking, .reconnecting: return .yellow
        case .waiting, .failed: return .red
        case .idle, .unpaired: return .gray
        }
    }

    private var text: String {
        switch model.linkState {
        case .connected:
            let rtt = model.rttMs.map { String(format: " · RTT %.0f ms", $0) } ?? ""
            return "Connected to \(model.pairedDesktop?.desktopName ?? "workstation")\(rtt)"
        case .connecting: return "Connecting…"
        case .handshaking: return "Authenticating…"
        case .waiting(let s): return s
        case .reconnecting(let d, let reason): return String(format: "Reconnecting in %.1f s", d) + (reason.map { " (\($0))" } ?? "")
        case .failed(let s): return s
        case .unpaired(let s): return s ?? "Not paired"
        case .idle: return "Disconnected"
        }
    }
}
