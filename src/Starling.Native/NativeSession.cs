// SPDX-License-Identifier: Apache-2.0
using Starling.Common;
using Starling.Engine;

namespace Starling.Native;

/// <summary>A page session plus the cancellation source of the load in flight, so another thread can stop it.</summary>
internal sealed class NativeSession(PageSession page)
{
    private CancellationTokenSource? _load;

    public PageSession Page { get; } = page;

    public Result<PageState, RenderError> Load(
        Func<PageSession, CancellationToken, Task<Result<PageState, RenderError>>> load)
    {
        using var source = new CancellationTokenSource();
        Volatile.Write(ref _load, source);
        try
        {
            return load(Page, source.Token).GetAwaiter().GetResult();
        }
        finally
        {
            Interlocked.CompareExchange(ref _load, null, source);
        }
    }

    public void Stop()
    {
        try
        {
            Volatile.Read(ref _load)?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The load finished between the read and the cancel; there is nothing left to stop.
        }
    }
}
