// SPDX-License-Identifier: Apache-2.0
using System.Runtime.InteropServices;

namespace Starling.Native;

public static unsafe partial class NativeExports
{
    [UnmanagedCallersOnly(EntryPoint = "starling_session_error_code")]
    public static int SessionErrorCode(IntPtr session)
    {
        if (!s_sessions.TryGetValue(session, out var native))
        {
            return Fail("The session is NULL or was destroyed.");
        }

        return (int)(native.LastFailure?.Code ?? NativeErrorCode.None);
    }

    // Reading the session's error must not replace it, so failures here set only this thread's error.
    [UnmanagedCallersOnly(EntryPoint = "starling_session_error")]
    public static int SessionError(IntPtr session, byte* buffer, nuint capacity, nuint* length)
    {
        if (!s_sessions.TryGetValue(session, out var native))
        {
            return Fail("The session is NULL or was destroyed.");
        }

        try
        {
            return WriteText(native.LastFailure?.Message ?? "", buffer, capacity, length);
        }
        catch (BufferTooSmallException ex)
        {
            return Fail(ex.Message);
        }
    }
}
