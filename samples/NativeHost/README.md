# Native host

`main.c` calls the Starling engine through the NativeAOT shared library `libStarling.Native.dylib`. The C interface is in [starling.h](../../src/Starling.Native/starling.h).

The program loads `page.html` and writes the first frame. It then clicks the Toggle button and writes a second frame. Each frame is saved as `.rgba` (raw bytes) and `.ppm`.

## Build and run on macOS arm64

```bash
dotnet publish src/Starling.Native -c Release -r osx-arm64 -p:TreatWarningsAsErrors=false -o samples/NativeHost/bin
```

```bash
clang -O2 -o samples/NativeHost/bin/nativehost samples/NativeHost/main.c
```

```bash
mkdir -p samples/NativeHost/bin/frames && samples/NativeHost/bin/nativehost samples/NativeHost/bin/libStarling.Native.dylib "file://$PWD/samples/NativeHost/page.html" samples/NativeHost/bin/frames
```

`TreatWarningsAsErrors=false` lets the publish finish with the two IL3000 warnings from the frozen GPU loader in `Starling.Paint`.

## Deploy the library

Put `libwasmtime.dylib` in the host executable's folder. The engine loads it for every page that runs scripts. The runtime looks for it beside the executable, not beside `libStarling.Native.dylib`. The other `.dylib` files in the publish folder serve the frozen GPU path and are not needed.
