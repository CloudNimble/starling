# Benchmarks

Run from the repo root with the SDK in [global.json](../global.json). Use
Release builds.

## Microbenchmarks

```bash
dotnet run -c Release --project bench/Starling.Bench -- --list flat
dotnet run -c Release --project bench/Starling.Bench -- --filter '*PaintBench*'
dotnet run -c Release --project bench/Starling.JsEngineBench -- --filter '*'
dotnet run -c Release --project bench/Starling.JsEngineBench -- --filter '*JsLoopBench*'
dotnet run -c Release --project bench/Starling.HtmlParserBench -- --filter '*'
```

`PaintBench` measures display-list build, not raster. `IncrementalFlexRootBench`
fails in setup when a deep text change makes half or more of the full build's
text measurements. The JS suite compares
cold runs with prepared scripts and with reloads, and times parse alone and
parse plus compile. A reload takes the syntax tree of a source that was loaded
before, then compiles and runs it.
Parse plus compile leaves out the function bodies that compile at their first
call. A cold run includes the bodies that the script calls. Its vendored workloads have
[source notes](Starling.JsEngineBench/Scripts/README.md). `ModuleCompileBench`
parses and compiles generated modules at two sizes. Linear front-end work takes
about four times as long at the larger size. `PrototypeChainReadBench` times
property reads that resolve four prototypes above the receiver.
`WindowGlobalReadBench` in `Starling.Bench` times reads on a Window global:
declared, inherited and named globals, `typeof` of a missing name, and the
unforgeable `window`, `document`, `location` and `top`. The HTML suite
compares Starling with AngleSharp on the same inputs.

BenchmarkDotNet writes reports to `BenchmarkDotNet.Artifacts/` in the working
directory. A new run overwrites reports with the same name. Copy the baseline
aside before measuring a change. Add `--job dry` for a one-shot smoke run,
not a timing result.

`RasterBench`, `animtrace`, and replay raster mode use the opt-in ImageSharp
WebGPU rasterizer, which is not a supported check for the CPU renderer. Select
a benchmark class rather than running every class in `Starling.Bench`.

## Frame replay

Measure layout without GPU raster:

```bash
dotnet run -c Release --project bench/Starling.Bench -- replay flex-status --no-raster
```

Pages: `flex-status`, `list`, `nginx`, `spinner-status`. Use `--frames N` and
`--warmup N` to set run length. Layout defaults to incremental. Use `--full`
for a full rebuild, or `--incremental` to select the default explicitly.

Results go to `bench/results/<date>/<page>-<scope>-noraster.json`. Runs with
the same page and scope on the same day overwrite that file.

Compare two replay files for the same page and scope:

```bash
dotnet run -c Release --project bench/Starling.Bench -- \
  compare <baseline.json> <candidate.json> --threshold 0.10
```

The default threshold is ten percent. A regression exits non-zero.

To combine saved replay data and BenchmarkDotNet reports into a local report:

```bash
dotnet run -c Release --project bench/Starling.Bench -- report --out /tmp/starling-benchmarks.md
```

Use fresh inputs and keep the run scope with any result you share.
