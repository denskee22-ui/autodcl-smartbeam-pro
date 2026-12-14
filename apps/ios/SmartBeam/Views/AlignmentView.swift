import SwiftUI
import SmartBeamKit

/// Alignment mode (ARKit + LiDAR): camera-to-screen distance, screen squareness, spirit level, tracking state.
/// This is a setup assistant only — measurements never rely on AR tracking (ADR-0003).
struct AlignmentView: View {
    @EnvironmentObject private var model: AppModel
    @EnvironmentObject private var coordinator: CaptureCoordinator

    private var active: Bool { coordinator.mode == .arAlignment }

    var body: some View {
        NavigationStack {
            VStack(spacing: 12) {
                ZStack {
                    if active {
                        ARPreview(session: model.ar.session)
                        Crosshair()
                    } else {
                        Color.black.overlay(Text("AR alignment stopped").foregroundStyle(Color.white.opacity(0.7)))
                    }
                }
                .frame(maxHeight: 360)
                .clipShape(RoundedRectangle(cornerRadius: 12))

                HStack(alignment: .top, spacing: 16) {
                    SpiritLevel(pitchDeg: model.pose.pitchDeg, rollDeviationDeg: AimMath.levelDeviationDeg(rollDeg: model.pose.rollDeg))
                        .frame(width: 120, height: 120)
                    VStack(alignment: .leading, spacing: 6) {
                        Reading(label: "Camera pitch", value: String(format: "%+.2f°", model.pose.pitchDeg))
                        Reading(label: "Roll (from nearest 90°)", value: String(format: "%+.2f°", AimMath.levelDeviationDeg(rollDeg: model.pose.rollDeg)))
                        Reading(label: "Mount", value: model.isStable ? "stable" : "moving", warn: !model.isStable)
                        Reading(label: "Tracking", value: model.arReading.trackingState, warn: model.arReading.trackingState != "normal")
                    }
                }

                GroupBox("Camera → screen (LiDAR, ≤ 4 m)") {
                    VStack(alignment: .leading, spacing: 4) {
                        if let d = model.arReading.depthDistanceM {
                            Text(String(format: "%.3f m", d)).font(.title2.monospacedDigit())
                            if let f = model.arReading.depthHighFraction {
                                Text(String(format: "%.0f %% high-confidence samples (central region)", f * 100)).font(.caption)
                            }
                        } else {
                            Text(model.arReading.depthRejection ?? "—").foregroundStyle(.orange)
                        }
                        if let p = model.arReading.planeDistanceM, let a = model.arReading.planeSquarenessDeg {
                            Text(String(format: "Vertical plane: %.3f m, optical axis %.1f° from normal", p, a)).font(.caption)
                        }
                        Text("This is the camera-to-screen distance, NOT the headlamp distance D.")
                            .font(.caption2).foregroundStyle(.secondary)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                }

                HStack {
                    if active {
                        Button("Stop AR") { Task { await model.stopCamera() } }.buttonStyle(.bordered)
                    } else {
                        Button("Start AR alignment") { Task { await model.startAlignment() } }
                            .buttonStyle(.borderedProminent)
                            .disabled(!ARAlignmentService.isSupported)
                    }
                }
                Spacer(minLength: 0)
            }
            .padding()
            .navigationTitle("Align")
        }
    }
}

private struct Reading: View {
    let label: String
    let value: String
    var warn = false
    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Text(label).font(.caption).foregroundStyle(.secondary)
            Text(value).font(.body.monospacedDigit()).foregroundStyle(warn ? Color.orange : Color.primary)
        }
    }
}

/// Bubble level: x = roll deviation, y = pitch. Full scale ±5°.
struct SpiritLevel: View {
    let pitchDeg: Double
    let rollDeviationDeg: Double
    private let fullScale = 5.0

    var body: some View {
        GeometryReader { g in
            let r = min(g.size.width, g.size.height) / 2
            let x = CGFloat(max(-1, min(1, rollDeviationDeg / fullScale))) * (r - 12)
            let y = CGFloat(max(-1, min(1, -pitchDeg / fullScale))) * (r - 12)
            let level = abs(pitchDeg) < 0.2 && abs(rollDeviationDeg) < 0.2
            ZStack {
                Circle().stroke(Color.secondary, lineWidth: 2)
                Circle().stroke(Color.secondary.opacity(0.5), lineWidth: 1).frame(width: r * 0.4, height: r * 0.4)
                Path { p in
                    p.move(to: CGPoint(x: r, y: 0)); p.addLine(to: CGPoint(x: r, y: 2 * r))
                    p.move(to: CGPoint(x: 0, y: r)); p.addLine(to: CGPoint(x: 2 * r, y: r))
                }.stroke(Color.secondary.opacity(0.3), lineWidth: 1)
                Circle().fill(level ? Color.green : Color.orange).frame(width: 22, height: 22).offset(x: x, y: y)
            }
            .frame(width: 2 * r, height: 2 * r)
        }
    }
}

private struct Crosshair: View {
    var body: some View {
        ZStack {
            Rectangle().stroke(Color.yellow, lineWidth: 1).frame(width: 60, height: 60)   // ≈ central LiDAR sampling region
            Rectangle().fill(Color.yellow).frame(width: 1, height: 24)
            Rectangle().fill(Color.yellow).frame(width: 24, height: 1)
        }
        .allowsHitTesting(false)
    }
}
