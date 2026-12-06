// SPDX-License-Identifier: Apache-2.0
using Starling.Common;

namespace Starling.Net.Fetch;

/// <summary>
/// The keepalive requests of a browsing session. They run on the session's client, so they
/// finish after the document that made them unloads, as Fetch §2.2.5 "keepalive" requires.
/// </summary>
public sealed class KeepaliveFetches
{
    /// <summary>Fetch §4.5 HTTP-network-or-cache fetch step 8.10.5: the most body bytes a fetch
    /// group's keepalive requests may have in flight at once.</summary>
    public const int QuotaBytes = 64 * 1024;

    private readonly Lock _lock = new();
    private readonly HashSet<Task> _inFlight = [];

    public KeepaliveFetches(StarlingHttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        Client = client;
    }

    /// <summary>The client that carries every keepalive request.</summary>
    public StarlingHttpClient Client { get; }

    /// <summary>A new fetch group, for one document. Its keepalive requests share one quota.</summary>
    public KeepaliveGroup NewGroup() => new(this);

    /// <summary>Completes when the keepalive requests in flight now have finished.</summary>
    public Task WhenIdle()
    {
        lock (_lock)
        {
            return _inFlight.Count == 0 ? Task.CompletedTask : Task.WhenAll(_inFlight);
        }
    }

    internal void Track(Task task)
    {
        lock (_lock)
        {
            _inFlight.Add(task);
        }

        _ = task.ContinueWith(done =>
        {
            lock (_lock)
            {
                _inFlight.Remove(done);
            }
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}

/// <summary>A document's fetch group: the keepalive requests it has in flight, which share
/// <see cref="KeepaliveFetches.QuotaBytes"/>.</summary>
public sealed class KeepaliveGroup
{
    private readonly KeepaliveFetches _session;
    private long _inFlightBytes;

    internal KeepaliveGroup(KeepaliveFetches session) => _session = session;

    /// <summary>The session whose client carries the group's requests.</summary>
    public KeepaliveFetches Session => _session;

    /// <summary>The client that carries the group's keepalive requests.</summary>
    public StarlingHttpClient Client => _session.Client;

    /// <summary>Starts <paramref name="work"/>, a keepalive request with a body of <paramref name="bodyBytes"/>
    /// bytes, unless the body would take the group over its quota. The request counts against the quota until
    /// <paramref name="work"/> completes. Returns false, without starting it, when it does not fit.</summary>
    public bool TryStart(long bodyBytes, Func<Task> work)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bodyBytes);
        ArgumentNullException.ThrowIfNull(work);
        if (Interlocked.Add(ref _inFlightBytes, bodyBytes) > KeepaliveFetches.QuotaBytes)
        {
            Interlocked.Add(ref _inFlightBytes, -bodyBytes);
            return false;
        }

        var task = Task.Run(async () =>
        {
            try
            {
                await work().ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Add(ref _inFlightBytes, -bodyBytes);
            }
        });
        _session.Track(task);
        return true;
    }

    /// <summary>Starts a keepalive request whose response nobody reads, as <c>navigator.sendBeacon</c> does.
    /// Returns false, without starting it, when its body does not fit the quota.</summary>
    public bool TrySend(NetworkRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return TryStart(request.Body?.Length ?? 0, async () =>
        {
            Result<NetworkResponse, FetchFailure> result;
            try
            {
                result = await Client.FetchAsync(request, CancellationToken.None).ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (result.IsOk)
            {
                await result.Value.DisposeAsync().ConfigureAwait(false);
            }
        });
    }
}
