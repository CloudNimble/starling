// SPDX-License-Identifier: Apache-2.0
using Starling.Dom.Events;

namespace Starling.Js.Hosting;

/// <summary>HTML §12.2.4 <c>StorageEvent</c>: a change to a storage area.</summary>
public sealed class StorageEvent : Event
{
    public StorageEvent(string type, EventInit init = default) : base(type, init) { }

    /// <summary>The changed key, or null when the area was cleared.</summary>
    public string? Key { get; private set; }

    /// <summary>The old value, or null for a new key or a clear.</summary>
    public string? OldValue { get; private set; }

    /// <summary>The new value, or null for a removal or a clear.</summary>
    public string? NewValue { get; private set; }

    /// <summary>The URL of the document whose storage changed.</summary>
    public string Url { get; private set; } = string.Empty;

    /// <summary>The receiving window's storage object, or null.</summary>
    public WindowStorage? StorageArea { get; private set; }

    /// <summary>Builds an event from its init dictionary members.</summary>
    public static StorageEvent Create(string type, EventInit init, string? key, string? oldValue, string? newValue, string url, WindowStorage? storageArea) =>
        new(type, init) { Key = key, OldValue = oldValue, NewValue = newValue, Url = url, StorageArea = storageArea };

    /// <summary>HTML <c>initStorageEvent()</c>. Does nothing while the event is dispatched.</summary>
    public void InitStorageEvent(string type, bool bubbles, bool cancelable, string? key, string? oldValue, string? newValue, string url, WindowStorage? storageArea)
    {
        if (IsBeingDispatched)
        {
            return;
        }

        InitEvent(type, bubbles, cancelable);
        Key = key;
        OldValue = oldValue;
        NewValue = newValue;
        Url = url;
        StorageArea = storageArea;
    }
}
