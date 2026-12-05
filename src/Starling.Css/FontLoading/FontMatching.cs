// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.FontLoading;

/// <summary>
/// CSS Fonts 4 §5.2 step 4: narrows the faces of one family by width, then
/// style, then weight. Faces that tie on all three form one composite face,
/// so every face that differs only in <c>unicode-range</c> stays selected.
/// </summary>
internal static class FontMatching
{
    public static IReadOnlyList<FontFace> Select(List<FontFace> faces, FontQuery query)
    {
        if (faces.Count == 0)
        {
            return faces;
        }

        var candidates = Narrow(faces, f => FontFaceDescriptorParser.WidthRange(f.Stretch), query.WidthPercent, WidthOrder);
        candidates = NarrowSlope(candidates, query.Slope);
        return Narrow(candidates, f => FontFaceDescriptorParser.WeightRange(f.Weight), query.Weight, WeightOrder);
    }

    // §5.2 4a: at or below 100% prefer narrower widths, descending, then wider;
    // above 100% the reverse.
    private static double WidthOrder(double desired, double candidate)
    {
        var narrowerFirst = desired <= 100;
        if (candidate == desired)
        {
            return 0;
        }

        var preferred = narrowerFirst ? candidate < desired : candidate > desired;
        var distance = Math.Abs(candidate - desired);
        return preferred ? distance : 10_000 + distance;
    }

    // §5.2 4c: from 400 to 500, weights up to 500 ascending, then lower
    // weights descending, then weights above 500. Below 400 lighter weights
    // come first; above 500 heavier ones do.
    private static double WeightOrder(double desired, double candidate)
    {
        if (candidate == desired)
        {
            return 0;
        }

        var distance = Math.Abs(candidate - desired);
        if (desired is >= 400 and <= 500)
        {
            if (candidate > desired && candidate <= 500)
            {
                return distance;
            }

            return candidate < desired ? 10_000 + distance : 20_000 + distance;
        }

        var preferred = desired < 400 ? candidate < desired : candidate > desired;
        return preferred ? distance : 10_000 + distance;
    }

    private static List<FontFace> Narrow(
        List<FontFace> faces,
        Func<FontFace, (double Min, double Max)> range,
        double desired,
        Func<double, double, double> order)
    {
        var best = double.MaxValue;
        var kept = new List<FontFace>();
        foreach (var face in faces)
        {
            var (min, max) = range(face);
            var closest = Math.Clamp(desired, min, max);
            var rank = order(desired, closest);
            if (rank < best)
            {
                best = rank;
                kept.Clear();
            }

            if (rank == best)
            {
                kept.Add(face);
            }
        }

        return kept;
    }

    // §5.2 4b: italic falls back to oblique then normal, oblique to italic
    // then normal, normal to oblique then italic.
    private static List<FontFace> NarrowSlope(List<FontFace> faces, FontSlopeRequest request)
    {
        foreach (var wanted in Preference(request))
        {
            var kept = faces.FindAll(f => SlopeKind(FontFaceDescriptorParser.SlopeOf(f.Style)) == wanted);
            if (kept.Count > 0)
            {
                return kept;
            }
        }

        return faces;
    }

    private static int[] Preference(FontSlopeRequest request) => request switch
    {
        FontSlopeRequest.Italic => [1, 2, 0],
        FontSlopeRequest.Oblique => [2, 1, 0],
        _ => [0, 2, 1],
    };

    private static int SlopeKind(FontSlope slope) => slope switch
    {
        FontSlope.Italic => 1,
        FontSlope.Oblique => 2,
        _ => 0,
    };
}
