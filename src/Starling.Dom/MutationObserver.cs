// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;

namespace Starling.Dom;

public enum ObservedValue
{
    Ignore, Changes, ChangesWithOldValue
}

public sealed class MutationObserverInit
{
    public bool ChildList
    {
        get;
    }
    public ObservedValue Attributes
    {
        get;
    }
    public ObservedValue CharacterData
    {
        get;
    }
    public bool Subtree
    {
        get;
    }
    internal IReadOnlyList<string>? AttributeFilter
    {
        get;
    }

    private MutationObserverInit(bool childList, ObservedValue attributes, ObservedValue characterData, bool subtree, IReadOnlyList<string>? filter)
    {
        ChildList = childList;
        Attributes = attributes;
        CharacterData = characterData;
        Subtree = subtree;
        AttributeFilter = attributes == ObservedValue.Ignore ? null : filter?.ToArray();
    }

    public static MutationObserverInit? Create(bool childList, ObservedValue attributes, ObservedValue characterData, bool subtree, IReadOnlyList<string>? filter) =>
        !childList && attributes == ObservedValue.Ignore && characterData == ObservedValue.Ignore ? null : new(childList, attributes, characterData, subtree, filter);
}

public sealed class MutationObserver(Action<MutationObserver> notify)
{
    private readonly List<MutationRecord> _pending = [];
    // DOM §4.3: a node's registered observer list holds its observers strongly, so an observer that script
    // no longer references keeps observing until it disconnects. A document holds the observers of its nodes.
    private static readonly ConditionalWeakTable<Document, List<MutationObserver>> DocStates = new();

    // The documents whose observer lists hold this observer.
    private readonly List<Document> _documents = [];

    private static void RegisterState(Document doc, MutationObserver state)
    {
        var list = DocStates.GetValue(doc, static _ => []);
        lock (list)
        {
            if (list.Count == 0)
            {
                doc.AttributeMutated = (target, name, old) => OnAttributeChanged(doc, target, name, old);
                doc.ChildListMutated = (target, added, removed, prev, next) => OnChildListChanged(doc, target, added, removed, prev, next);
                doc.CharacterDataMutated = (target, old) => OnCharacterDataChanged(doc, target, old);
            }

            if (list.Contains(state))
            {
                return;
            }

            list.Add(state);
            state._documents.Add(doc);
        }
    }

    /// <summary>A snapshot of the observers registered for a document, or null when there are none.</summary>
    private static MutationObserver[]? LiveStates(Document doc)
    {
        if (!DocStates.TryGetValue(doc, out var list))
        {
            return null;
        }

        lock (list)
        {
            return list.Count == 0 ? null : [.. list];
        }
    }

    private static void OnAttributeChanged(Document doc, Element el, string attrName, string? oldValue)
    {
        if (LiveStates(doc) is { } states)
        {
            foreach (var s in states)
            {
                s.MaybeQueueAttribute(el, attrName, oldValue);
            }
        }
    }

    private static void OnChildListChanged(Document doc, Node target, IReadOnlyList<Node>? added, IReadOnlyList<Node>? removed, Node? prev, Node? next)
    {
        if (LiveStates(doc) is { } states)
        {
            foreach (var s in states)
            {
                s.MaybeQueueChildList(target, added, removed, prev, next);
            }
        }
    }

    private static void OnCharacterDataChanged(Document doc, Node target, Func<string> oldValue)
    {
        if (LiveStates(doc) is { } states)
        {
            foreach (var s in states)
            {
                s.MaybeQueueCharacterData(target, oldValue);
            }
        }
    }

    private readonly List<(Node Target, MutationObserverInit Options)> _observations = new();
    public void Observe(Node target, MutationObserverInit opts)
    {
        if ((target as Document ?? target.OwnerDocument) is { } doc)
        {
            RegisterState(doc, this);
        }
        for (var i = 0; i < _observations.Count; i++)
        {
            if (ReferenceEquals(_observations[i].Target, target))
            {
                _observations[i] = (target, opts);
                return;
            }
        }
        _observations.Add((target, opts));
    }

    public void Disconnect()
    {
        _observations.Clear();
        _pending.Clear();
        foreach (var doc in _documents)
        {
            if (DocStates.TryGetValue(doc, out var list))
            {
                lock (list)
                {
                    list.Remove(this);
                }
            }
        }

        _documents.Clear();
    }

    /// <summary>DOM §4.3.4 — queue an attribute MutationRecord on this observer
    /// when one of its observations matches the mutated element (target, or an
    /// ancestor with subtree) and its options select this attribute.</summary>
    private void MaybeQueueAttribute(Element el, string attrName, string? oldValue)
    {
        foreach (var (target, opts) in _observations)
        {
            if (opts.Attributes == ObservedValue.Ignore)
            {
                continue;
            }

            if (!Matches(target, el, opts.Subtree))
            {
                continue;
            }

            if (opts.AttributeFilter is { } f && !f.Contains(attrName))
            {
                continue;
            }

            Enqueue(new MutationRecord.Attribute(el, attrName, opts.Attributes == ObservedValue.ChangesWithOldValue ? oldValue : null));
            return;
        }
    }

    private void MaybeQueueChildList(Node target, IReadOnlyList<Node>? added, IReadOnlyList<Node>? removed, Node? prev, Node? next)
    {
        foreach (var observation in _observations)
        {
            if (observation.Options.ChildList && Matches(observation.Target, target, observation.Options.Subtree))
            {
                Enqueue(new MutationRecord.Children(target, added ?? [], removed ?? [], prev, next));
                return;
            }
        }
    }

    private void MaybeQueueCharacterData(Node target, Func<string> oldValue)
    {
        foreach (var observation in _observations)
        {
            if (observation.Options.CharacterData != ObservedValue.Ignore && Matches(observation.Target, target, observation.Options.Subtree))
            {
                Enqueue(new MutationRecord.Data(target, observation.Options.CharacterData == ObservedValue.ChangesWithOldValue ? oldValue() : null));
                return;
            }
        }
    }

    private static bool Matches(Node target, Node node, bool subtree) => ReferenceEquals(target, node) || (subtree && target.Contains(node));

    private void Enqueue(MutationRecord record)
    {
        _pending.Add(record);
        if (_pending.Count == 1)
        {
            notify(this);
        }
    }

    public IReadOnlyList<MutationRecord> TakeRecords()
    {
        var batch = _pending.ToArray();
        _pending.Clear();
        return batch;
    }
}

public abstract record MutationRecord
{
    private MutationRecord(Node target) => Target = target;
    public Node Target
    {
        get;
    }
    public sealed record Children(Node Parent, IReadOnlyList<Node> Added, IReadOnlyList<Node> Removed, Node? Previous, Node? Next) : MutationRecord(Parent);
    public sealed record Attribute(Element Element, string Name, string? OldValue) : MutationRecord(Element);
    public sealed record Data(Node Node, string? OldValue) : MutationRecord(Node);
}
