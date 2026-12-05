// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Js.Runtime;

namespace Starling.Js.Jit;

/// <summary>Number fast paths that compiled loop code inlines. Each returns
/// exactly what the interpreter's operator returns for Number operands.</summary>
internal static class JitOps
{
    /// <summary>§7.1.6 ToInt32. A double strictly between -2^31-1 and 2^31
    /// truncates directly; NaN, infinities and the rest take the full modulo path.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ToInt32(double d)
        => d > -2147483649.0 && d < 2147483648.0 ? (int)d : JsVm.JitToInt32(d);

    /// <summary>§6.1.6.1.6 Number::remainder. Positive integral operands in
    /// int32 range use an integer remainder, which equals fmod for them; zero,
    /// -0, NaN, infinities, negatives and fractions use the double remainder.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Mod(double a, double b)
    {
        var ia = (int)a;
        var ib = (int)b;
        if (ia > 0 && ib > 0 && ia == a && ib == b)
        {
            return ia % ib;
        }

        return a % b;
    }

    /// <summary><see cref="Mod"/> by a constant positive int32 divisor, which
    /// the JIT turns into a multiply.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double ModByPositiveInt(double a, int divisor)
    {
        var ia = (int)a;
        if (ia > 0 && ia == a)
        {
            return (int)((uint)ia % (uint)divisor);
        }

        return a % divisor;
    }

    /// <summary>§7.1.2 ToBoolean of a Number.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Truthy(double d) => d != 0 && !double.IsNaN(d);
}
