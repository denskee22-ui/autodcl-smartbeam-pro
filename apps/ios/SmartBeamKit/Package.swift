// swift-tools-version:5.9
// Platform-independent SmartBeam logic (protocol, crypto, framing, math).
// Testable on a Mac with `swift test`. No third-party dependencies.
import PackageDescription

let package = Package(
    name: "SmartBeamKit",
    platforms: [.iOS(.v17), .macOS(.v14)],
    products: [
        .library(name: "SmartBeamKit", targets: ["SmartBeamKit"]),
    ],
    targets: [
        .target(name: "SmartBeamKit"),
        .testTarget(name: "SmartBeamKitTests", dependencies: ["SmartBeamKit"]),
    ]
)
