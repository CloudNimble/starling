using BenchmarkDotNet.Running;

namespace Starling.JsEngineBench;

internal static class Program
{
    // Run:   dotnet run -c Release --project bench/Starling.JsEngineBench
    // Smoke: dotnet run -c Release --project bench/Starling.JsEngineBench -- --job short
    // Bundle start-up in one process: ... -- startup [characters] [passes]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "startup")
        {
            return BundleStartupBench.RunOnce(args[1..]);
        }

        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(InProcess(args));
        return 0;
    }

    // BenchmarkDotNet 0.15 cannot build a separate benchmark process for .NET 11,
    // so every run uses the in-process toolchain.
    private static string[] InProcess(string[] args) => args.Any(static arg => arg is "--inProcess" or "-i") ? args : [.. args, "--inProcess"];
}
