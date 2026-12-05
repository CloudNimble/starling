// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Events;

/// <summary>PopStateEvent — [HTML §7.4.6.1](https://html.spec.whatwg.org/multipage/nav-history-apis.html#popstateevent).
/// <see cref="State"/> holds a script value of the realm that created the event.</summary>
public class PopStateEvent : Event
{
    public PopStateEvent(string type, EventInit init = default) : base(type, init) { }
    public object? State { get; init; }
    public bool HasUAVisualTransition { get; init; }
}

/// <summary>HashChangeEvent — [HTML §7.4.6.2](https://html.spec.whatwg.org/multipage/nav-history-apis.html#hashchangeevent).</summary>
public class HashChangeEvent : Event
{
    public HashChangeEvent(string type, EventInit init = default) : base(type, init) { }
    public string OldURL { get; init; } = string.Empty;
    public string NewURL { get; init; } = string.Empty;
}

/// <summary>PageTransitionEvent — <c>pageshow</c> and <c>pagehide</c>
/// ([HTML §7.4.6.4](https://html.spec.whatwg.org/multipage/nav-history-apis.html#pagetransitionevent)).</summary>
public class PageTransitionEvent : Event
{
    public PageTransitionEvent(string type, EventInit init = default) : base(type, init) { }
    public bool Persisted { get; init; }
}

/// <summary>PageRevealEvent — [HTML §7.4.6.3](https://html.spec.whatwg.org/multipage/nav-history-apis.html#pagerevealevent).
/// Starling has no view transitions, so <c>viewTransition</c> is always null.</summary>
public class PageRevealEvent : Event
{
    public PageRevealEvent(string type, EventInit init = default) : base(type, init) { }
}

/// <summary>PageSwapEvent — [HTML §7.4.6.3](https://html.spec.whatwg.org/multipage/nav-history-apis.html#pageswapevent).
/// Starling has neither navigation activations nor view transitions, so both
/// attributes are always null.</summary>
public class PageSwapEvent : Event
{
    public PageSwapEvent(string type, EventInit init = default) : base(type, init) { }
}

/// <summary>BeforeUnloadEvent — [HTML §7.4.6.5](https://html.spec.whatwg.org/multipage/nav-history-apis.html#beforeunloadevent).</summary>
public class BeforeUnloadEvent : Event
{
    public BeforeUnloadEvent(string type, EventInit init = default) : base(type, init) { }

    /// <summary>A non-empty value asks the user agent to confirm leaving the page.</summary>
    public string ReturnValue { get; set; } = string.Empty;
}

/// <summary>ToggleEvent — [HTML §6.12.1](https://html.spec.whatwg.org/multipage/interaction.html#toggleevent).</summary>
public class ToggleEvent : Event
{
    public ToggleEvent(string type, EventInit init = default) : base(type, init) { }
    public string OldState { get; init; } = string.Empty;
    public string NewState { get; init; } = string.Empty;
    public Element? Source { get; init; }
}

/// <summary>CommandEvent — [HTML §6.12.2](https://html.spec.whatwg.org/multipage/interaction.html#commandevent).</summary>
public class CommandEvent : Event
{
    public CommandEvent(string type, EventInit init = default) : base(type, init) { }
    public Element? Source { get; init; }
    public string Command { get; init; } = string.Empty;
}

/// <summary>ProgressEvent — [XHR §6](https://xhr.spec.whatwg.org/#interface-progressevent).</summary>
public class ProgressEvent : Event
{
    public ProgressEvent(string type, EventInit init = default) : base(type, init) { }
    public bool LengthComputable { get; init; }
    public double Loaded { get; init; }
    public double Total { get; init; }
}

/// <summary>AnimationPlaybackEvent — [Web Animations §6.4.2](https://drafts.csswg.org/web-animations-1/#the-animationplaybackevent-interface).
/// Times are in milliseconds; null means unresolved.</summary>
public class AnimationPlaybackEvent : Event
{
    public AnimationPlaybackEvent(string type, EventInit init = default) : base(type, init) { }
    public double? CurrentTime { get; init; }
    public double? TimelineTime { get; init; }
}

/// <summary>ContentVisibilityAutoStateChangeEvent — [CSS Containment 2 §4.1](https://drafts.csswg.org/css-contain-2/#content-visibility-auto-state-change).</summary>
public class ContentVisibilityAutoStateChangeEvent : Event
{
    public ContentVisibilityAutoStateChangeEvent(string type, EventInit init = default) : base(type, init) { }
    public bool Skipped { get; init; }
}
