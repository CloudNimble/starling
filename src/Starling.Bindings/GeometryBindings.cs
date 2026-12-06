// SPDX-License-Identifier: Apache-2.0
using System.Runtime.InteropServices;
using Starling.Css.Geometry;
using Starling.Js.Hosting;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Bindings;

// The Geometry members that take an init dictionary, a union, a typed array or
// return a JSON object. The generator converts none of these.
internal static partial class GeometryBindings
{
    /// <summary>Installs the interfaces and the <c>[LegacyWindowAlias]</c> names
    /// that geometry.idl gives them.</summary>
    internal static void InstallWindow(JsRealm realm)
    {
        Install(realm);
        // Rect results install on demand; a page may since have replaced or deleted an alias.
        if (!IdlInterfaces.TryBeginGroup(realm, "GeometryLegacyWindowAliases"))
        {
            return;
        }

        Alias(realm, "DOMPoint", "SVGPoint");
        Alias(realm, "DOMRect", "SVGRect");
        Alias(realm, "DOMMatrix", "SVGMatrix");
        Alias(realm, "DOMMatrix", "WebKitCSSMatrix");
    }

    // Web IDL § 3.7.1: the alias is another global property for the same interface object.
    private static void Alias(JsRealm realm, string name, string alias) =>
        realm.GlobalObject.DefineOwnProperty(alias,
            PropertyDescriptor.Data(JsValue.Object(IdlInterfaces.InterfaceObject(realm, name)), writable: true, enumerable: false, configurable: true));

    /// <summary>A client rect as a new <c>DOMRect</c>.</summary>
    internal static JsValue WrapRect(JsRealm realm, ViewportRect rect)
    {
        InstallWindow(realm);
        return IdlInterfaces.Wrap(realm, ToDomRect(rect));
    }

    /// <summary>A content box as a new <c>DOMRectReadOnly</c>.</summary>
    internal static JsValue WrapReadOnlyRect(JsRealm realm, ContentBoxRect rect)
    {
        InstallWindow(realm);
        return IdlInterfaces.Wrap(realm, new DomRectReadOnly(rect.X, rect.Y, rect.Width, rect.Height));
    }

    /// <summary>Client rects as a new <c>DOMRectList</c>.</summary>
    internal static JsValue WrapRectList(JsRealm realm, IEnumerable<ViewportRect> rects)
    {
        InstallWindow(realm);
        return IdlInterfaces.Wrap(realm, new DomRectList(rects.Select(ToDomRect).ToArray()));
    }

    private static DomRect ToDomRect(ViewportRect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);

    private static partial JsValue DOMPointReadOnlyStaticFromPoint(JsRealm realm, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, DomPointReadOnly.FromPoint(ToPointInit(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue DOMPointStaticFromPoint(JsRealm realm, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, DomPoint.FromPoint(ToPointInit(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue DOMPointReadOnlyMatrixTransform(JsRealm realm, DomPointReadOnly self, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, self.MatrixTransform(ToMatrix(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue DOMPointReadOnlyToJSON(JsRealm realm, DomPointReadOnly self, JsObject wrapper) =>
        Json(realm, ("x", self.X), ("y", self.Y), ("z", self.Z), ("w", self.W));

    private static partial JsValue DOMRectReadOnlyStaticFromRect(JsRealm realm, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, DomRectReadOnly.FromRect(ToRectInit(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue DOMRectStaticFromRect(JsRealm realm, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, DomRect.FromRect(ToRectInit(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue DOMRectReadOnlyToJSON(JsRealm realm, DomRectReadOnly self, JsObject wrapper) =>
        Json(realm, ("x", self.X), ("y", self.Y), ("width", self.Width), ("height", self.Height),
            ("top", self.Top), ("right", self.Right), ("bottom", self.Bottom), ("left", self.Left));

    private static partial Func<DomQuad> ConstructDOMQuad(JsRealm realm, JsValue[] args)
    {
        var p1 = ToPointInit(realm, IdlMarshal.Argument(args, 0));
        var p2 = ToPointInit(realm, IdlMarshal.Argument(args, 1));
        var p3 = ToPointInit(realm, IdlMarshal.Argument(args, 2));
        var p4 = ToPointInit(realm, IdlMarshal.Argument(args, 3));
        return () => new DomQuad(p1, p2, p3, p4);
    }

    private static partial JsValue DOMQuadStaticFromRect(JsRealm realm, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, DomQuad.FromRect(ToRectInit(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue DOMQuadStaticFromQuad(JsRealm realm, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, DomQuad.FromQuad(ToQuadInit(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue DOMQuadToJSON(JsRealm realm, DomQuad self, JsObject wrapper)
    {
        var result = new JsObject(realm.ObjectPrototype);
        Data(result, "p1", IdlInterfaces.Wrap(realm, self.P1));
        Data(result, "p2", IdlInterfaces.Wrap(realm, self.P2));
        Data(result, "p3", IdlInterfaces.Wrap(realm, self.P3));
        Data(result, "p4", IdlInterfaces.Wrap(realm, self.P4));
        return JsValue.Object(result);
    }

    private static partial Func<DomMatrixReadOnly> ConstructDOMMatrixReadOnly(JsRealm realm, JsValue[] args)
    {
        var init = ToMatrixConstructorInit(realm, args);
        return () => new DomMatrixReadOnly(MatrixFromConstructorInit(realm, init));
    }

    private static partial Func<DomMatrix> ConstructDOMMatrix(JsRealm realm, JsValue[] args)
    {
        var init = ToMatrixConstructorInit(realm, args);
        return () => new DomMatrix(MatrixFromConstructorInit(realm, init));
    }

    private static partial JsValue DOMMatrixReadOnlyStaticFromMatrix(JsRealm realm, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, new DomMatrixReadOnly(ToMatrix(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue DOMMatrixStaticFromMatrix(JsRealm realm, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, new DomMatrix(ToMatrix(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue DOMMatrixReadOnlyStaticFromFloat32Array(JsRealm realm, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, new DomMatrixReadOnly(MatrixFromArray(realm, args, JsTypedArrayKind.Float32)));

    private static partial JsValue DOMMatrixStaticFromFloat32Array(JsRealm realm, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, new DomMatrix(MatrixFromArray(realm, args, JsTypedArrayKind.Float32)));

    private static partial JsValue DOMMatrixReadOnlyStaticFromFloat64Array(JsRealm realm, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, new DomMatrixReadOnly(MatrixFromArray(realm, args, JsTypedArrayKind.Float64)));

    private static partial JsValue DOMMatrixStaticFromFloat64Array(JsRealm realm, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, new DomMatrix(MatrixFromArray(realm, args, JsTypedArrayKind.Float64)));

    private static partial JsValue DOMMatrixReadOnlyMultiply(JsRealm realm, DomMatrixReadOnly self, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, self.Multiply(ToMatrix(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue DOMMatrixMultiplySelf(JsRealm realm, DomMatrix self, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, self.MultiplySelf(ToMatrix(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue DOMMatrixPreMultiplySelf(JsRealm realm, DomMatrix self, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, self.PreMultiplySelf(ToMatrix(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue DOMMatrixReadOnlyTransformPoint(JsRealm realm, DomMatrixReadOnly self, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, self.TransformPoint(ToPointInit(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue DOMMatrixReadOnlyToFloat32Array(JsRealm realm, DomMatrixReadOnly self, JsObject wrapper) =>
        TypedArray(realm, JsTypedArrayKind.Float32, MemoryMarshal.AsBytes<float>(self.ToFloat32Array()));

    private static partial JsValue DOMMatrixReadOnlyToFloat64Array(JsRealm realm, DomMatrixReadOnly self, JsObject wrapper) =>
        TypedArray(realm, JsTypedArrayKind.Float64, MemoryMarshal.AsBytes<double>(self.ToFloat64Array()));

    private static partial JsValue DOMMatrixReadOnlyToJSON(JsRealm realm, DomMatrixReadOnly self, JsObject wrapper)
    {
        var result = new JsObject(realm.ObjectPrototype);
        (string Name, double Value)[] members =
        [
            ("a", self.A), ("b", self.B), ("c", self.C), ("d", self.D), ("e", self.E), ("f", self.F),
            ("m11", self.M11), ("m12", self.M12), ("m13", self.M13), ("m14", self.M14),
            ("m21", self.M21), ("m22", self.M22), ("m23", self.M23), ("m24", self.M24),
            ("m31", self.M31), ("m32", self.M32), ("m33", self.M33), ("m34", self.M34),
            ("m41", self.M41), ("m42", self.M42), ("m43", self.M43), ("m44", self.M44),
        ];
        foreach (var (name, value) in members)
        {
            Data(result, name, JsValue.Number(value));
        }

        Data(result, "is2D", JsValue.Boolean(self.Is2D));
        Data(result, "isIdentity", JsValue.Boolean(self.IsIdentity));
        return JsValue.Object(result);
    }

    private static void Data(JsObject target, string name, JsValue value) =>
        target.DefineOwnProperty(name, PropertyDescriptor.Data(value, writable: true, enumerable: true, configurable: true));

    // Web IDL default toJSON: the attributes in declaration order.
    private static JsValue Json(JsRealm realm, params ReadOnlySpan<(string Name, double Value)> members)
    {
        var result = new JsObject(realm.ObjectPrototype);
        foreach (var (name, value) in members)
        {
            Data(result, name, JsValue.Number(value));
        }

        return JsValue.Object(result);
    }

    // Web IDL § 3.2.17 reads dictionary members in lexicographic order.
    internal static DomPointInit ToPointInit(JsRealm realm, JsValue value)
    {
        var dictionary = IdlMarshal.ToDictionary(realm, value, "DOMPointInit");
        double w = Member(realm, dictionary, "w") ?? 1;
        double x = Member(realm, dictionary, "x") ?? 0;
        double y = Member(realm, dictionary, "y") ?? 0;
        double z = Member(realm, dictionary, "z") ?? 0;
        return new DomPointInit(x, y, z, w);
    }

    internal static DomRectInit ToRectInit(JsRealm realm, JsValue value)
    {
        var dictionary = IdlMarshal.ToDictionary(realm, value, "DOMRectInit");
        double height = Member(realm, dictionary, "height") ?? 0;
        double width = Member(realm, dictionary, "width") ?? 0;
        double x = Member(realm, dictionary, "x") ?? 0;
        double y = Member(realm, dictionary, "y") ?? 0;
        return new DomRectInit(x, y, width, height);
    }

    internal static DomQuadInit ToQuadInit(JsRealm realm, JsValue value)
    {
        var dictionary = IdlMarshal.ToDictionary(realm, value, "DOMQuadInit");
        return new DomQuadInit(QuadPoint("p1"), QuadPoint("p2"), QuadPoint("p3"), QuadPoint("p4"));

        DomPointInit QuadPoint(string name) => IdlMarshal.DictionaryMember(realm, dictionary, name) is { IsUndefined: false } point
            ? ToPointInit(realm, point)
            : DomPointInit.Origin;
    }

    /// <summary>Converts a <c>DOMMatrixInit</c> and runs "validate and fixup".</summary>
    private static AbstractMatrix ToMatrix(JsRealm realm, JsValue value)
    {
        var dictionary = IdlMarshal.ToDictionary(realm, value, "DOMMatrixInit");
        // DOMMatrix2DInit members come first, then those of DOMMatrixInit.
        var a = Member(realm, dictionary, "a");
        var b = Member(realm, dictionary, "b");
        var c = Member(realm, dictionary, "c");
        var d = Member(realm, dictionary, "d");
        var e = Member(realm, dictionary, "e");
        var f = Member(realm, dictionary, "f");
        var m11 = Member(realm, dictionary, "m11");
        var m12 = Member(realm, dictionary, "m12");
        var m21 = Member(realm, dictionary, "m21");
        var m22 = Member(realm, dictionary, "m22");
        var m41 = Member(realm, dictionary, "m41");
        var m42 = Member(realm, dictionary, "m42");
        var is2DValue = IdlMarshal.DictionaryMember(realm, dictionary, "is2D");
        bool? is2D = is2DValue.IsUndefined ? null : JsValue.ToBoolean(is2DValue);
        var init = new DomMatrixInit
        {
            A = a,
            B = b,
            C = c,
            D = d,
            E = e,
            F = f,
            M11 = m11,
            M12 = m12,
            M21 = m21,
            M22 = m22,
            M41 = m41,
            M42 = m42,
            Is2D = is2D,
            M13 = Member(realm, dictionary, "m13") ?? 0,
            M14 = Member(realm, dictionary, "m14") ?? 0,
            M23 = Member(realm, dictionary, "m23") ?? 0,
            M24 = Member(realm, dictionary, "m24") ?? 0,
            M31 = Member(realm, dictionary, "m31") ?? 0,
            M32 = Member(realm, dictionary, "m32") ?? 0,
            M33 = Member(realm, dictionary, "m33") ?? 1,
            M34 = Member(realm, dictionary, "m34") ?? 0,
            M43 = Member(realm, dictionary, "m43") ?? 0,
            M44 = Member(realm, dictionary, "m44") ?? 1,
        };
        return init.TryValidateAndFixup(out var matrix, out string? error)
            ? matrix
            : throw new JsThrow(realm.NewTypeError($"Invalid DOMMatrixInit: {error}"));
    }

    /// <summary>Converts a <c>DOMMatrix2DInit</c> and runs Geometry § 6.1
    /// "validate and fixup (2D)".</summary>
    internal static AbstractMatrix ToMatrix2D(JsRealm realm, JsValue value)
    {
        var dictionary = IdlMarshal.ToDictionary(realm, value, "DOMMatrix2DInit");
        var init = new DomMatrixInit
        {
            A = Member(realm, dictionary, "a"),
            B = Member(realm, dictionary, "b"),
            C = Member(realm, dictionary, "c"),
            D = Member(realm, dictionary, "d"),
            E = Member(realm, dictionary, "e"),
            F = Member(realm, dictionary, "f"),
            M11 = Member(realm, dictionary, "m11"),
            M12 = Member(realm, dictionary, "m12"),
            M21 = Member(realm, dictionary, "m21"),
            M22 = Member(realm, dictionary, "m22"),
            M41 = Member(realm, dictionary, "m41"),
            M42 = Member(realm, dictionary, "m42"),
            M13 = 0,
            M14 = 0,
            M23 = 0,
            M24 = 0,
            M31 = 0,
            M32 = 0,
            M33 = 1,
            M34 = 0,
            M43 = 0,
            M44 = 1,
        };
        return init.TryValidateAndFixup(out var matrix, out string? error)
            ? matrix
            : throw new JsThrow(realm.NewTypeError($"Invalid DOMMatrix2DInit: {error}"));
    }

    // An absent unrestricted double member is null.
    private static double? Member(JsRealm realm, JsObject? dictionary, string name) =>
        IdlMarshal.DictionaryMember(realm, dictionary, name) is { IsUndefined: false } value
            ? AbstractOperations.ToNumber(realm, value)
            : null;

    // The (DOMString or sequence<unrestricted double>) argument, or null when omitted.
    private abstract record MatrixConstructorInit;

    private sealed record TransformListInit(string Text) : MatrixConstructorInit;

    private sealed record SequenceInit(double[] Values) : MatrixConstructorInit;

    // Web IDL § 3.2.24: an object with @@iterator is the sequence; any other value is the string.
    private static MatrixConstructorInit? ToMatrixConstructorInit(JsRealm realm, JsValue[] args)
    {
        var value = IdlMarshal.Argument(args, 0);
        if (value.IsUndefined)
        {
            return null;
        }

        var vm = realm.ActiveVm;
        if (!value.IsObject || AbstractOperations.GetMethod(vm, value, SymbolCtor.Iterator) is not { IsUndefined: false } method)
        {
            return new TransformListInit(IdlMarshal.ToDomString(realm, value));
        }

        var iterator = AbstractOperations.Call(vm, method, value, []);
        if (!iterator.IsObject)
        {
            throw new JsThrow(realm.NewTypeError("The iterator method did not return an object."));
        }

        var record = new IteratorRecord(iterator, AbstractOperations.Get(vm, iterator.AsObject, "next"), Done: false);
        var values = new List<double>();
        while (AbstractOperations.IteratorStep(realm, vm, ref record) is { } step)
        {
            values.Add(AbstractOperations.ToNumber(realm, AbstractOperations.IteratorValue(vm, step)));
        }

        return new SequenceInit([.. values]);
    }

    private static AbstractMatrix MatrixFromConstructorInit(JsRealm realm, MatrixConstructorInit? init) => init switch
    {
        null => AbstractMatrix.Identity,
        TransformListInit text => AbstractMatrix.TryParse(text.Text, out var parsed)
            ? parsed
            : throw DomExceptionBinding.Throw(realm, "SyntaxError", $"Failed to parse '{text.Text}' as a transform list."),
        SequenceInit sequence => AbstractMatrix.TryFromSequence(sequence.Values, out var matrix)
            ? matrix
            : throw new JsThrow(realm.NewTypeError($"A matrix needs 6 or 16 values, not {sequence.Values.Length}.")),
        _ => throw new InvalidOperationException("Unknown matrix constructor argument."),
    };

    private static AbstractMatrix MatrixFromArray(JsRealm realm, JsValue[] args, JsTypedArrayKind kind)
    {
        string type = kind == JsTypedArrayKind.Float32 ? "Float32Array" : "Float64Array";
        if (IdlMarshal.Argument(args, 0) is not { IsObject: true } value
            || value.AsObject is not JsTypedArray array || array.Kind != kind || array.Buffer.IsShared || array.Buffer.IsResizable)
        {
            throw new JsThrow(realm.NewTypeError($"The argument is not a {type}."));
        }

        var bytes = array.IsOutOfBounds || array.Buffer.IsDetached ? [] : array.Buffer.GetSpan(array.ByteOffset, array.ByteLength);
        double[] values = kind == JsTypedArrayKind.Float32
            ? Array.ConvertAll(MemoryMarshal.Cast<byte, float>(bytes).ToArray(), v => (double)v)
            : MemoryMarshal.Cast<byte, double>(bytes).ToArray();
        return AbstractMatrix.TryFromSequence(values, out var matrix)
            ? matrix
            : throw new JsThrow(realm.NewTypeError($"A matrix needs 6 or 16 values, not {values.Length}."));
    }

    private static JsValue TypedArray(JsRealm realm, JsTypedArrayKind kind, ReadOnlySpan<byte> bytes) =>
        JsValue.Object(TypedArrayCtors.Create(realm, kind, bytes));
}
