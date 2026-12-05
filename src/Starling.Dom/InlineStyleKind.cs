// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

/// <summary>Which inline style a Content Security Policy check is for.</summary>
public enum InlineStyleKind
{
    Unknown = 0,

    /// <summary>The text of a <c>&lt;style&gt;</c> element.</summary>
    StyleElement,

    /// <summary>A <c>style</c> attribute that markup or <c>setAttribute</c> set.</summary>
    StyleAttribute,
}
