// SPDX-License-Identifier: Apache-2.0
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace Starling.Headless.Browse.Terminal;

/// <summary>
/// Puts picture bytes in a POSIX shared memory object for the Kitty graphics
/// protocol's shared memory medium. The terminal removes the object's name
/// after it reads it.
/// </summary>
[SupportedOSPlatform("macos")]
internal static class SharedMemoryFrame
{
    private const int CreateAttempts = 8;
    private const int ExclusiveCreateReadWrite = 0x2 | 0x200 | 0x800;
    private const nint OwnerReadWrite = 0x180;
    private const int ProtectionReadWrite = 0x1 | 0x2;
    private const int MapShared = 0x1;
    private const int FileExists = 17;

    private static int s_sequence;

    /// <summary>
    /// Copies <paramref name="bytes"/> into a new object of the same length and
    /// returns its name, which starts with a slash. The caller removes the name
    /// with <see cref="Unlink"/> if the terminal never reads the object.
    /// </summary>
    /// <exception cref="IOException">The object could not be created, sized or mapped. No name is left behind.</exception>
    public static string Write(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(bytes.Length, 1, nameof(bytes));

        for (var attempt = 1; ; attempt++)
        {
            var name = NewName();
            var path = Encoding.ASCII.GetBytes(name + '\0');
            var descriptor = Open(path);
            if (descriptor < 0)
            {
                var error = Marshal.GetLastPInvokeError();
                if (error == FileExists && attempt < CreateAttempts)
                {
                    continue;
                }

                throw Failure("shm_open", error);
            }

            try
            {
                Fill(descriptor, bytes);
                return name;
            }
            catch
            {
                _ = shm_unlink(path);
                throw;
            }
            finally
            {
                _ = close(descriptor);
            }
        }
    }

    /// <summary>Removes <paramref name="name"/>. Returns false when no object has it.</summary>
    public static bool Unlink(string name) => shm_unlink(Encoding.ASCII.GetBytes(name + '\0')) == 0;

    private static int Open(byte[] path) =>
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? ShmOpenAppleArm64(path, ExclusiveCreateReadWrite, 0, 0, 0, 0, 0, 0, OwnerReadWrite)
            : shm_open(path, ExclusiveCreateReadWrite, OwnerReadWrite);

    private static void Fill(int descriptor, byte[] bytes)
    {
        if (ftruncate(descriptor, bytes.Length) != 0)
        {
            throw Failure("ftruncate", Marshal.GetLastPInvokeError());
        }

        var map = mmap(0, (nuint)bytes.Length, ProtectionReadWrite, MapShared, descriptor, 0);
        if (map == -1)
        {
            throw Failure("mmap", Marshal.GetLastPInvokeError());
        }

        try
        {
            Marshal.Copy(bytes, 0, map, bytes.Length);
        }
        finally
        {
            _ = munmap(map, (nuint)bytes.Length);
        }
    }

    // macOS allows 31 bytes with the slash. This is at most 28.
    private static string NewName()
    {
        var sequence = (uint)Interlocked.Increment(ref s_sequence);
        var random = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(3));
        return $"/stf{Environment.ProcessId:x}.{sequence:x}.{random}";
    }

    private static IOException Failure(string call, int error) =>
        new($"{call} failed: {Marshal.GetPInvokeErrorMessage(error)} (errno {error}).");

    [DllImport("libc", SetLastError = true)]
    private static extern int shm_open(byte[] name, int flags, nint mode);

    // shm_open is variadic. Apple arm64 passes variadic arguments on the stack,
    // not in registers, so six unused fixed arguments fill x2 to x7 and push
    // the mode to the first stack slot, where shm_open reads it.
    [DllImport("libc", EntryPoint = "shm_open", SetLastError = true)]
    private static extern int ShmOpenAppleArm64(byte[] name, int flags, nint x2, nint x3, nint x4, nint x5, nint x6, nint x7,
        nint mode);

    [DllImport("libc", SetLastError = true)]
    private static extern int shm_unlink(byte[] name);

    [DllImport("libc", SetLastError = true)]
    private static extern int ftruncate(int descriptor, long length);

    [DllImport("libc", SetLastError = true)]
    private static extern nint mmap(nint address, nuint length, int protection, int flags, int descriptor, long offset);

    [DllImport("libc", SetLastError = true)]
    private static extern int munmap(nint address, nuint length);

    [DllImport("libc", SetLastError = true)]
    private static extern int close(int descriptor);
}
