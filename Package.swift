// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "Booth",
    platforms: [.macOS(.v14)],
    targets: [
        .executableTarget(
            name: "Booth",
            path: "Sources/Booth",
            resources: [.copy("Resources/booth_drums.lua")]
        ),
        .testTarget(
            name: "BoothTests",
            dependencies: ["Booth"],
            path: "Tests/BoothTests"
        ),
    ]
)
