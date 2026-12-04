# Swift host

A macOS AppKit app that shows one page drawn by the Starling engine. It calls the engine through the C interface in [starling.h](../../src/Starling.Native/starling.h).

## Build on macOS arm64

Run these from the repository root.

```bash
dotnet publish src/Starling.Native -c Release -r osx-arm64 -p:TreatWarningsAsErrors=false -o samples/SwiftHost/bin
```

```bash
swift build --package-path samples/SwiftHost
```

To link a library published to another folder, set `STARLING_LIB_DIR` to that folder's absolute path for the `swift build` step.

## Run

```bash
samples/SwiftHost/.build/debug/SwiftHost https://example.com/
```

The URL is optional. Engine errors go to standard error.
