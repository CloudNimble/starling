// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Css.TypedOm;

/// <summary>A Typed OM algorithm step that throws a JavaScript <c>TypeError</c>.</summary>
public sealed class CssTypeError : Exception
{
    public CssTypeError()
    {
    }

    public CssTypeError(string message) : base(message)
    {
    }

    public CssTypeError(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>A Typed OM algorithm step that throws a JavaScript <c>RangeError</c>.</summary>
public sealed class CssRangeError : Exception
{
    public CssRangeError()
    {
    }

    public CssRangeError(string message) : base(message)
    {
    }

    public CssRangeError(string message, Exception innerException) : base(message, innerException)
    {
    }
}

internal static class TypedOmErrors
{
    // Web IDL has no SyntaxError simple exception; the spec means the DOMException.
    public static DomException Syntax(string message) => DomException.Create("SyntaxError", message);
}
