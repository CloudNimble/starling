// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;

namespace Starling.Engine.Tests;

internal static class LocalFiles
{
    /// <summary>Makes a named pipe at <paramref name="path"/> that no process
    /// writes to, and returns its file URL. Opening it to read waits for a writer.</summary>
    public static string Pipe(string path)
    {
        using var mkfifo = Process.Start("mkfifo", path);
        mkfifo.WaitForExit();
        return new Uri(path).AbsoluteUri;
    }
}
