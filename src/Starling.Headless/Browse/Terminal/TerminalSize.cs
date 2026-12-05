// SPDX-License-Identifier: Apache-2.0
using System.Runtime.InteropServices;

namespace Starling.Headless.Browse.Terminal;

/// <summary>The terminal's text area in cells, and the size of one cell on screen.</summary>
internal readonly record struct TerminalSize(int Columns, int Rows, CellSize Cell);

/// <summary>The size of one terminal cell in device pixels, when the terminal reports it.</summary>
internal abstract record CellSize
{
    private CellSize()
    {
    }

    /// <summary>
    /// Divides the window's pixel size by its cells, rounding down. Unknown when
    /// any value is zero or less, which is how terminals without pixel sizes answer.
    /// </summary>
    public static CellSize FromWindow(int columns, int rows, int widthPx, int heightPx) =>
        columns < 1 || rows < 1 || widthPx < columns || heightPx < rows
            ? new Unknown()
            : new Pixels(widthPx / columns, heightPx / rows);

    internal sealed record Unknown : CellSize;

    internal sealed record Pixels : CellSize
    {
        public Pixels(int width, int height)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
            Width = width;
            Height = height;
        }

        public int Width { get; }

        public int Height { get; }
    }
}

/// <summary>Reads the size of the terminal on standard output.</summary>
internal static class TerminalWindow
{
    private const int StandardOutput = 1;
    private const nuint MacGetWindowSize = 0x40087468;
    private const nuint LinuxGetWindowSize = 0x5413;

    /// <summary>
    /// Columns and rows, with the cell size from <c>ioctl(TIOCGWINSZ)</c> on
    /// macOS and Linux. Elsewhere, or when the terminal reports no pixel size,
    /// the cell size is <see cref="CellSize.Unknown"/>.
    /// </summary>
    public static TerminalSize Current()
    {
        if (TryReadWindowSize(out var window) && window.Columns > 0 && window.Rows > 0)
        {
            return new TerminalSize(
                window.Columns,
                window.Rows,
                CellSize.FromWindow(window.Columns, window.Rows, window.XPixel, window.YPixel));
        }

        return new TerminalSize(Math.Max(1, Console.WindowWidth), Math.Max(1, Console.WindowHeight), new CellSize.Unknown());
    }

    private static bool TryReadWindowSize(out WindowSize window)
    {
        window = default;
        if (OperatingSystem.IsMacOS())
        {
            return RuntimeInformation.ProcessArchitecture == Architecture.Arm64
                ? IoctlAppleArm64(StandardOutput, MacGetWindowSize, 0, 0, 0, 0, 0, 0, ref window) == 0
                : Ioctl(StandardOutput, MacGetWindowSize, ref window) == 0;
        }

        return OperatingSystem.IsLinux() && Ioctl(StandardOutput, LinuxGetWindowSize, ref window) == 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowSize
    {
        public ushort Rows;
        public ushort Columns;
        public ushort XPixel;
        public ushort YPixel;
    }

    [DllImport("libc", EntryPoint = "ioctl")]
    private static extern int Ioctl(int fd, nuint request, ref WindowSize window);

    // ioctl is variadic. Apple arm64 passes variadic arguments on the stack, not
    // in registers, so six unused fixed arguments fill x2 to x7 and push the
    // pointer to the first stack slot, where ioctl reads it. With the plain
    // declaration the call returns 0 and leaves the struct untouched.
    [DllImport("libc", EntryPoint = "ioctl")]
    private static extern int IoctlAppleArm64(int fd, nuint request, nint x2, nint x3, nint x4, nint x5, nint x6, nint x7,
        ref WindowSize window);
}
