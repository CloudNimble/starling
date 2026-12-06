using System.Runtime.CompilerServices;
using Starling.Css.WebAnimations;
using Starling.Dom;

namespace Starling.Css.Animations;

/// <summary>
/// A document's long-lived animation state: the <see cref="DocumentAnimations"/>
/// that holds every Web Animations object and the frame clock, the
/// <see cref="AnimationEngine"/> (declarative <c>@keyframes</c>), the
/// <see cref="TransitionEngine"/>, and the <see cref="AnimationCompositor"/>
/// that overlays their samples on the static cascade.
/// <para>
/// The <see cref="Cascade.StyleEngine"/> is rebuilt on every layout pass, so a
/// caller keeps one timeline per document (see <see cref="For"/>) and hands the
/// same instance to every <see cref="Cascade.StyleEngine"/> it builds for that
/// document. Animation playback then survives relayouts.
/// </para>
/// <para>
/// The keyframe registry inside <see cref="Animations"/> is the one piece that
/// is rebuilt each layout (it tracks the current stylesheet set). The
/// <see cref="Cascade.StyleEngine"/> constructor clears it before re-registering
/// from the attached sheets, which leaves the playback state untouched.
/// </para>
/// </summary>
public sealed class AnimationTimeline
{
    private static readonly ConditionalWeakTable<Document, AnimationTimeline> s_documents = new();

    public DocumentAnimations Document { get; } = new();

    public AnimationEngine Animations { get; }

    public TransitionEngine Transitions { get; }

    public AnimationCompositor Compositor { get; }

    public AnimationTimeline()
    {
        Animations = new AnimationEngine(Document);
        Transitions = new TransitionEngine(Document);
        Compositor = new AnimationCompositor(Animations, Transitions);
    }

    /// <summary>The timeline of <paramref name="document"/>, shared by its
    /// painter and its script realm.</summary>
    public static AnimationTimeline For(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return s_documents.GetValue(document, static _ => new AnimationTimeline());
    }

    /// <summary>
    /// The frame step of Web Animations 1 "update animations and send events"
    /// up to the microtask checkpoint, at the document clock's current time:
    /// updates every animation and transition and queues their DOM event facts.
    /// Advance the clock first with <see cref="DocumentAnimations.AdvanceClock"/>.
    /// </summary>
    public void UpdateAnimations()
    {
        Compositor.ForgetDisconnected();
        Animations.Update();
        Transitions.Update();
    }

    /// <summary>The frame step after the microtask checkpoint: dispatches the
    /// pending animation playback events, then the CSS animation and
    /// transition events.</summary>
    public void SendEvents()
    {
        Document.RunMicrotasks();
        Document.DispatchPendingEvents();
        AnimationEventDispatcher.DispatchPending(Animations, Transitions);
    }

    /// <summary>HTML "update animations and send events" at the current clock
    /// time. Each half runs in the document's script scope, so promise
    /// reactions from the update run before the events dispatch.</summary>
    public void UpdateAnimationsAndSendEvents()
    {
        Document.RunInScriptScope(UpdateAnimations);
        Document.RunInScriptScope(SendEvents);
    }
}
