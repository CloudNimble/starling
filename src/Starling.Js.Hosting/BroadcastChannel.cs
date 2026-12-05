// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Js.Hosting;

/// <summary>The open <see cref="BroadcastChannel"/> objects of the documents
/// one host shows (HTML §9.5). It may be used from several threads.</summary>
public sealed class BroadcastChannelHub
{
    private readonly Lock _lock = new();
    private readonly List<BroadcastChannel> _channels = [];

    /// <summary>Opens a channel.</summary>
    /// <param name="originKey">Channels match when these are equal. An opaque
    /// origin passes an object of its own.</param>
    /// <param name="origin">The serialized origin that messages report.</param>
    /// <param name="name">The channel name.</param>
    /// <param name="deliver">Queues the delivery of a message on the channel's
    /// own event loop. It may be called from another thread.</param>
    public BroadcastChannel Open(object originKey, string origin, string name, Action<SerializedValue, string> deliver)
    {
        ArgumentNullException.ThrowIfNull(originKey);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(deliver);
        var channel = new BroadcastChannel(this, originKey, origin, name, deliver);
        lock (_lock)
        {
            _channels.Add(channel);
        }

        return channel;
    }

    /// <summary>The number of open channels.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _channels.Count;
            }
        }
    }

    internal void Remove(BroadcastChannel channel)
    {
        lock (_lock)
        {
            _channels.Remove(channel);
        }
    }

    // HTML §9.5 postMessage steps 4–6: every other open channel with the same
    // origin and name, in creation order.
    internal void Broadcast(BroadcastChannel source, SerializedValue message)
    {
        BroadcastChannel[] destinations;
        lock (_lock)
        {
            destinations = _channels.Where(c => !ReferenceEquals(c, source) && c.Name == source.Name && c.OriginKey.Equals(source.OriginKey)).ToArray();
        }

        foreach (var destination in destinations)
        {
            destination.Deliver(message, source.Origin);
        }
    }
}

/// <summary>HTML §9.5: one <c>BroadcastChannel</c> object.</summary>
public sealed class BroadcastChannel
{
    private readonly BroadcastChannelHub _hub;
    private readonly Action<SerializedValue, string> _deliver;

    internal BroadcastChannel(BroadcastChannelHub hub, object originKey, string origin, string name, Action<SerializedValue, string> deliver)
    {
        _hub = hub;
        OriginKey = originKey;
        Origin = origin;
        Name = name;
        _deliver = deliver;
    }

    public string Name { get; }

    internal object OriginKey { get; }

    internal string Origin { get; }

    /// <summary>True after <see cref="Close"/>. A closed channel neither sends
    /// nor receives.</summary>
    public bool Closed { get; private set; }

    /// <summary>Sends <paramref name="message"/> to the other open channels of
    /// the same origin and name.</summary>
    /// <exception cref="DomException">InvalidStateError: the channel is closed.</exception>
    public void PostMessage(SerializedValue message)
    {
        if (Closed)
        {
            throw DomException.Create("InvalidStateError", "BroadcastChannel.postMessage: the channel is closed.");
        }

        _hub.Broadcast(this, message);
    }

    public void Close()
    {
        Closed = true;
        _hub.Remove(this);
    }

    internal void Deliver(SerializedValue message, string origin) => _deliver(message, origin);
}
