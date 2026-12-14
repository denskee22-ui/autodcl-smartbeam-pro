import SwiftUI
import SmartBeamKit

/// Pair with the workstation: scan its QR code (AVCaptureMetadataOutput) or enter the values manually.
struct PairingView: View {
    @EnvironmentObject private var model: AppModel
    @EnvironmentObject private var coordinator: CaptureCoordinator

    @State private var host = ""
    @State private var port = String(ProtocolInfo.defaultPort)
    @State private var token = ""
    @State private var fingerprint = ""

    private var scanning: Bool { coordinator.mode == .qrScan }

    var body: some View {
        NavigationStack {
            Form {
                if let d = model.pairedDesktop {
                    Section("Paired workstation") {
                        LabeledContent("Name", value: d.desktopName.isEmpty ? "—" : d.desktopName)
                        LabeledContent("Address", value: "\(d.host):\(d.port)")
                        LabeledContent("Certificate SHA-256") {
                            Text(String(d.certSha256Hex.prefix(16)) + "…").font(.caption.monospaced())
                        }
                        Button("Forget pairing", role: .destructive) { model.forgetPairing() }
                    }
                }

                Section {
                    if scanning {
                        CameraPreview(session: model.qr.session)
                            .frame(height: 320)
                            .listRowInsets(EdgeInsets())
                        Button("Stop scanning") { Task { await model.stopCamera() } }
                    } else {
                        Button {
                            Task { await model.startQRScan() }
                        } label: { Label("Scan pairing QR code", systemImage: "qrcode.viewfinder") }
                    }
                } header: { Text("Scan") } footer: {
                    Text("Generate a pairing QR code on the workstation. The code is single-use and valid for at most 5 minutes.")
                }

                Section("Manual entry") {
                    TextField("Host (e.g. 192.168.1.20)", text: $host)
                        .textInputAutocapitalization(.never).autocorrectionDisabled().keyboardType(.URL)
                    TextField("Port", text: $port).keyboardType(.numberPad)
                    TextField("Pairing token", text: $token)
                        .textInputAutocapitalization(.never).autocorrectionDisabled()
                    TextField("Certificate SHA-256 (64 hex)", text: $fingerprint, axis: .vertical)
                        .textInputAutocapitalization(.never).autocorrectionDisabled().font(.caption.monospaced())
                    Button("Pair") {
                        model.pairManually(host: host, port: Int(port) ?? 0, token: token, fingerprint: fingerprint)
                    }
                    .disabled(host.isEmpty || token.isEmpty || fingerprint.isEmpty)
                }

                if let e = model.pairingError {
                    Section { Text(e).foregroundStyle(.red) }
                }
            }
            .navigationTitle("Pair")
            .onDisappear { if scanning { Task { await model.stopCamera() } } }
        }
    }
}
