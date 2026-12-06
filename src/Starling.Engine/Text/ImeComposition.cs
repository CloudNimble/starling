// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Engine;

/// <summary>An input-method composition in progress in a <see cref="PageSession"/>.</summary>
internal abstract record ImeComposition
{
    private ImeComposition()
    {
    }

    /// <summary>The element that receives the composition events.</summary>
    public abstract Element Target { get; }

    /// <summary>A composition in a text control. It covers <paramref name="Length"/> UTF-16
    /// units of the value from <paramref name="Start"/>.</summary>
    public sealed record InTextControl(Element Control, int Start, int Length) : ImeComposition
    {
        public override Element Target => Control;
    }

    /// <summary>A composition in an editing host. The document's editor tracks the composed
    /// range, so that DOM changes made by listeners move it.</summary>
    public sealed record InEditingHost(Element Host) : ImeComposition
    {
        public override Element Target => Host;
    }
}
