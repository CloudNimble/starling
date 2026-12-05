// SPDX-License-Identifier: Apache-2.0
namespace Starling.Net;

/// <summary>
/// What a script-facing network object needs from the page that owns it.
/// </summary>
/// <param name="Client">The page's HTTP client.</param>
/// <param name="PostTask">Queues a task on the page's event loop. Safe to call
/// from any thread. Tasks run in the order they were posted.</param>
/// <param name="TrackPending">Marks host work that will post a task soon. The
/// page does not report itself idle until the returned scope is disposed.</param>
/// <param name="Lifetime">Cancelled when the page is torn down. Work stops and posts nothing more.</param>
public sealed record ScriptTaskHost(
    StarlingHttpClient Client,
    Action<Action> PostTask,
    Func<IDisposable> TrackPending,
    CancellationToken Lifetime);
