# gpui host

A Rust [gpui](https://crates.io/crates/gpui) 0.2.2 window that shows one page through the Starling C interface in [starling.h](../../src/Starling.Native/starling.h).

## Build on macOS arm64

Run these from the repository root. You need the .NET SDK, Rust and Xcode.

```bash
dotnet publish src/Starling.Native -c Release -r osx-arm64 -p:TreatWarningsAsErrors=false -o samples/GpuiHost/lib
```

```bash
cargo build --release --manifest-path samples/GpuiHost/Cargo.toml
```

The build links `samples/GpuiHost/lib/libStarling.Native.dylib`. Set `STARLING_LIB_DIR` to link a library in another folder. `libwasmtime.dylib` must sit in the same folder.

## Run

```bash
samples/GpuiHost/target/release/gpui-host https://example.com/
```

The URL is optional and defaults to `https://example.com/`. It accepts `http`, `https` and `file` URLs.
