// SPDX-License-Identifier: Apache-2.0

using BenchmarkDotNet.Running;

namespace Starling.RegExp.Benchmarks;

public class Program
{
    public static void Main(string[] args)
    {
        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(InProcess(args));
    }

    // BenchmarkDotNet 0.15 cannot build a separate benchmark process for .NET 11,
    // so every run uses the in-process toolchain.
    private static string[] InProcess(string[] args) => args.Any(static arg => arg is "--inProcess" or "-i") ? args : [.. args, "--inProcess"];
}
