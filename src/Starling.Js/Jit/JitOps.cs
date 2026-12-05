// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Starling.Js.Runtime;

namespace Starling.Js.Jit;

/// <summary>Number fast paths that compiled loop code inlines. Each returns
/// exactly what the interpreter's operator returns for Number operands.</summary>
internal static class JitOps
{
    /// <summary>Truncates toward zero. Returns <see cref="int.MinValue"/> for
    /// NaN and for values outside the int32 range, so a caller that sees
    /// <see cref="int.MinValue"/> must check the double itself.</summary>
    /// <remarks>A plain conversion saturates, which costs a compare and a
    /// select on the dependency chain of every integer fast path.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Truncate(double d)
    {
        if (Sse2.IsSupported)
        {
            return Sse2.ConvertToInt32WithTruncation(Vector128.CreateScalarUnsafe(d));
        }

        return d > -2147483649.0 && d < 2147483648.0 ? (int)d : int.MinValue;
    }

    /// <summary>Whether <paramref name="d"/> is an int32 other than -0, which
    /// an int local holds without loss.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsInt32(double d, out int value)
    {
        value = Truncate(d);
        return value == d && (value != 0 || !double.IsNegative(d));
    }

    /// <summary>§7.1.6 ToInt32. A double in the int32 range truncates
    /// directly; NaN, infinities and the rest take the full modulo path.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ToInt32(double d)
    {
        var truncated = Truncate(d);
        return truncated != int.MinValue ? truncated : JsVm.JitToInt32(d);
    }

    /// <summary>§6.1.6.1.6 Number::remainder. Positive integral operands in
    /// int32 range use an integer remainder, which equals fmod for them; zero,
    /// -0, NaN, infinities, negatives and fractions use the double remainder.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Mod(double a, double b)
    {
        var ia = Truncate(a);
        var ib = Truncate(b);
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
        var ia = Truncate(a);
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
