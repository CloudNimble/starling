using System.Collections.Concurrent;

namespace CircuitPrototype;

/// <summary>
/// Process-wide counters written by <see cref="TrackingCircuitHandler"/>.
/// </summary>
public sealed class CircuitProbe
{

    public ConcurrentBag<string> ClosedIds { get; } = [];

    public int InboundActivities;

    public ConcurrentBag<string> OpenedIds { get; } = [];

    public CircuitSnapshot Snapshot() =>
        new(OpenedIds.ToArray(), ClosedIds.ToArray(), Volatile.Read(ref InboundActivities));

}

public sealed record CircuitSnapshot(string[] Opened, string[] Closed, int Inbound);
