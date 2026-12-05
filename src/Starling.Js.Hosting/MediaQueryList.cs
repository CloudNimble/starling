// SPDX-License-Identifier: Apache-2.0
using Starling.Dom.Events;

namespace Starling.Js.Hosting;

/// <summary>CSSOM View MediaQueryList. The evaluate delegate evaluates the
/// query against the document's current media context.</summary>
public sealed class MediaQueryList : EventTarget
{
    private readonly Func<bool> _evaluate;
    private readonly Action<MediaQueryList> _listenersChanged;
    private bool _reportedMatches;

    // listenersChanged runs when a change listener is added or removed.
    public MediaQueryList(string media, Func<bool> evaluate, Action<MediaQueryList> listenersChanged)
    {
        Media = media;
        _evaluate = evaluate;
        _listenersChanged = listenersChanged;
        _reportedMatches = evaluate();
    }

    /// <summary>The query as given to <c>matchMedia</c>.</summary>
    public string Media { get; }

    /// <summary>Whether the query matches the document's current state.</summary>
    public bool Matches => _evaluate();

    /// <summary>CSSOM View "evaluate media queries and report changes" for this list.
    /// Returns the change event to fire when the result flipped, otherwise null.</summary>
    public MediaQueryListEvent? Reevaluate()
    {
        bool matches = _evaluate();
        if (matches == _reportedMatches)
        {
            return null;
        }

        _reportedMatches = matches;
        return new MediaQueryListEvent("change", default) { Media = Media, Matches = matches };
    }

    protected override void ListenersChanged(string type)
    {
        if (type == "change")
        {
            _listenersChanged(this);
        }
    }
}

/// <summary>CSSOM View MediaQueryListEvent.</summary>
public sealed class MediaQueryListEvent(string type, EventInit init) : Event(type, init)
{
    public string Media { get; init; } = "";
    public bool Matches { get; init; }
}
