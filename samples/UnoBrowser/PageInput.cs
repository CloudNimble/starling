// SPDX-License-Identifier: Apache-2.0
namespace Starling.Samples.UnoBrowser;

/// <summary>One user input on the page surface. Coordinates are in CSS pixels from the viewport origin.</summary>
internal abstract record PageInput
{
    public sealed record Click(double X, double Y) : PageInput;

    public sealed record Move(double X, double Y) : PageInput;

    public sealed record Scroll(double X, double Y, double DeltaX, double DeltaY) : PageInput;

    /// <summary>A key press. <see cref="Value"/> is a DOM key value, such as "a", "Enter" or "ArrowLeft".</summary>
    public sealed record Key(string Value, bool Shift, bool Ctrl, bool Alt) : PageInput;
}
