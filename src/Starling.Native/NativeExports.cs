// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Starling.Engine;

namespace Starling.Native;

/// <summary>C entry points over <see cref="PageSession"/>. See starling.h for the contract.</summary>
public static unsafe class NativeExports
{
    private const int Ok = 0;
    private const int Failed = -1;

    // Each thread owns its last error so a caller can read it without racing other threads.
    [ThreadStatic]
    private static IntPtr t_lastError;

    [UnmanagedCallersOnly(EntryPoint = "starling_session_create")]
    public static IntPtr SessionCreate(int width, int height)
    {
        try
        {
            WasmtimeResolver.Register();
            var session = new PageSession(new RenderOptions(new ViewportSize(width, height), 16));
            return GCHandle.ToIntPtr(GCHandle.Alloc(session));
        }
        catch (Exception ex)
        {
            SetError(ex.GetBaseException().Message);
            return IntPtr.Zero;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "starling_session_destroy")]
    public static void SessionDestroy(IntPtr session)
    {
        if (session == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var handle = GCHandle.FromIntPtr(session);
            var page = (PageSession)handle.Target!;
            handle.Free();
            page.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            SetError(ex.GetBaseException().Message);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "starling_navigate")]
    public static int Navigate(IntPtr session, byte* url)
    {
        try
        {
            var text = Marshal.PtrToStringUTF8((IntPtr)url)
                ?? throw new ArgumentNullException(nameof(url));
            var result = Get(session).NavigateAsync(text).GetAwaiter().GetResult();
            return result.IsErr ? Fail(result.Error.Message) : Ok;
        }
        catch (Exception ex)
        {
            return Fail(ex.GetBaseException().Message);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "starling_click")]
    public static int Click(IntPtr session, double x, double y)
    {
        try
        {
            var result = Get(session).ClickAsync(x, y).GetAwaiter().GetResult();
            return result.IsErr ? Fail(result.Error.Message) : Ok;
        }
        catch (Exception ex)
        {
            return Fail(ex.GetBaseException().Message);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "starling_advance")]
    public static int Advance(IntPtr session)
        => Run(session, static page => page.AdvanceAsync());

    [UnmanagedCallersOnly(EntryPoint = "starling_resize")]
    public static int Resize(IntPtr session, int width, int height)
        => Run(session, page => page.ResizeAsync(new ViewportSize(width, height)));

    [UnmanagedCallersOnly(EntryPoint = "starling_scroll")]
    public static int Scroll(IntPtr session, double x, double y, double deltaX, double deltaY)
        => Run(session, page => page.ScrollAsync(x, y, deltaX, deltaY));

    [UnmanagedCallersOnly(EntryPoint = "starling_pointer_move")]
    public static int PointerMove(IntPtr session, double x, double y)
        => Run(session, page => page.MoveAsync(x, y));

    [UnmanagedCallersOnly(EntryPoint = "starling_type_text")]
    public static int TypeText(IntPtr session, byte* text)
    {
        var value = Marshal.PtrToStringUTF8((IntPtr)text);
        return value is null ? Fail("text is NULL.") : Run(session, page => page.TypeTextAsync(value));
    }

    [UnmanagedCallersOnly(EntryPoint = "starling_press_key")]
    public static int PressKey(IntPtr session, byte* key)
    {
        var value = Marshal.PtrToStringUTF8((IntPtr)key);
        return value is null ? Fail("key is NULL.") : Run(session, page => page.PressKeyAsync(value));
    }

    [UnmanagedCallersOnly(EntryPoint = "starling_render")]
    public static int Render(IntPtr session, byte* buffer, nuint capacity, int* width, int* height)
    {
        try
        {
            using var frame = Get(session).RenderAsync().GetAwaiter().GetResult();
            *width = frame.Width;
            *height = frame.Height;
            if ((nuint)frame.Rgba.Length > capacity)
            {
                return Fail($"Buffer holds {capacity} bytes; the frame needs {frame.Rgba.Length}.");
            }

            frame.Rgba.CopyTo(new Span<byte>(buffer, frame.Rgba.Length));
            return Ok;
        }
        catch (Exception ex)
        {
            return Fail(ex.GetBaseException().Message);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "starling_last_error")]
    public static byte* LastError() => (byte*)t_lastError;

    private static int Run(IntPtr session, Func<PageSession, Task<PageState>> call)
    {
        try
        {
            call(Get(session)).GetAwaiter().GetResult();
            return Ok;
        }
        catch (Exception ex)
        {
            return Fail(ex.GetBaseException().Message);
        }
    }

    private static PageSession Get(IntPtr session)
    {
        if (session == IntPtr.Zero)
        {
            throw new ArgumentNullException(nameof(session));
        }

        return (PageSession)GCHandle.FromIntPtr(session).Target!;
    }

    private static int Fail(string message)
    {
        SetError(message);
        return Failed;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SetError(string message)
    {
        if (t_lastError != IntPtr.Zero)
        {
            Marshal.FreeCoTaskMem(t_lastError);
        }

        t_lastError = Marshal.StringToCoTaskMemUTF8(message);
    }
}
