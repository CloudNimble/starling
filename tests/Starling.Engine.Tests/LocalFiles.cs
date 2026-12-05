// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;

namespace Starling.Engine.Tests;

internal static class LocalFiles
{
    /// <summary>Makes a local entry of <paramref name="kind"/> named
    /// <paramref name="name"/> in <paramref name="directory"/> and returns its file URL.</summary>
    /// <param name="kind"><c>device</c> (<c>/dev/zero</c>), <c>directory</c>, <c>pipe</c>
    /// (a named pipe that no process writes to), <c>link-to-pipe</c>, <c>link-to-device</c>
    /// or <c>empty</c> (an empty regular file).</param>
    /// <param name="directory">The directory that holds the entry.</param>
    /// <param name="name">The entry's name. A link's pipe gets the name plus <c>.pipe</c>.</param>
    public static string Make(string kind, string directory, string name)
    {
        var path = Path.Combine(directory, name);
        switch (kind)
        {
            case "device":
                return "file:///dev/zero";
            case "directory":
                Directory.CreateDirectory(path);
                return new Uri(path + "/").AbsoluteUri;
            case "pipe":
                MakePipe(path);
                break;
            case "link-to-pipe":
                MakePipe(path + ".pipe");
                File.CreateSymbolicLink(path, path + ".pipe");
                break;
            case "link-to-device":
                File.CreateSymbolicLink(path, "/dev/zero");
                break;
            case "empty":
                File.WriteAllBytes(path, []);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }

        return new Uri(path).AbsoluteUri;
    }

    private static void MakePipe(string path)
    {
        using var mkfifo = Process.Start("mkfifo", path);
        mkfifo.WaitForExit();
    }
}
