// swift-tools-version: 6.0
// SPDX-License-Identifier: Apache-2.0
import PackageDescription

// The engine loads libwasmtime.dylib from the folder that holds libStarling.Native.dylib,
// so the app links and runs against the publish folder instead of a copy.
let libraryFolder = Context.environment["STARLING_LIB_DIR"] ?? "\(Context.packageDirectory)/bin"

let package = Package(
    name: "SwiftHost",
    platforms: [.macOS(.v14)],
    targets: [
        .systemLibrary(name: "CStarling"),
        .executableTarget(
            name: "SwiftHost",
            dependencies: ["CStarling"],
            linkerSettings: [
                .unsafeFlags(["-L\(libraryFolder)", "-Xlinker", "-rpath", "-Xlinker", libraryFolder]),
            ]
        ),
    ]
)
