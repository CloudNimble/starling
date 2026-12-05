// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.WebAnimations;

/// <summary>An animation timeline (Web Animations 1 §4.3). Times are milliseconds.</summary>
public abstract class WebTimeline
{
    private protected WebTimeline()
    {
    }

    /// <summary>The current time, or null while the timeline is inactive.</summary>
    public abstract double? CurrentTime { get; }

    public bool IsActive => CurrentTime is not null;

    /// <summary>The document state whose frames update this timeline (its
    /// document for timing), or null.</summary>
    public abstract DocumentAnimations? Document { get; }

    /// <summary>Converts a time on this timeline to a time relative to the
    /// document's time origin.</summary>
    internal abstract double ToOriginRelative(double timelineTime);
}

/// <summary>A document timeline (Web Animations 1 §4.3.1): the document's
/// frame clock offset by <see cref="OriginTime"/>.</summary>
public sealed class DocumentTimeline : WebTimeline
{
    private readonly DocumentAnimations _document;

    public DocumentTimeline(DocumentAnimations document, double originTime)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        OriginTime = originTime;
    }

    /// <summary>Milliseconds after the document's time origin at which this
    /// timeline's time is zero.</summary>
    public double OriginTime { get; }

    public override double? CurrentTime => _document.Now - OriginTime;

    public override DocumentAnimations Document => _document;

    internal override double ToOriginRelative(double timelineTime) => timelineTime + OriginTime;
}
