// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Geometry;
using Starling.Css.TypedOm;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>The CSS Typed OM 1 members that IdlGen cannot convert: unions,
/// variadic unions, sequences, overloads and the CSSNumericType dictionary.</summary>
internal static partial class TypedOmBindings
{
    // A script iterator can yield without end; a sequence argument stops here.
    private const int MaxSequenceLength = 100_000;

    private static partial JsValue CSSStyleValueStaticParse(JsRealm realm, string @property, string @cssText) =>
        IdlInterfaces.Wrap(realm, CssStyleValue.Parse(@property, @cssText));

    private static partial JsValue CSSStyleValueStaticParseAll(JsRealm realm, string @property, string @cssText) =>
        WrapAll(realm, CssStyleValue.ParseAll(@property, @cssText));

    private static partial void InstallStylePropertyMapReadOnlyIterable(JsRealm realm, JsObject prototype)
    {
        JsArray Snapshot(JsValue self, string name, Func<string, IReadOnlyList<CssStyleValue>, JsValue> select)
        {
            var map = IdlMarshal.Receiver<StylePropertyMapReadOnly>(realm, self, "StylePropertyMapReadOnly", name);
            return new JsArray(realm, [.. map.Entries().Select(entry => select(entry.Property, entry.Values))]);
        }

        JsValue Pair(string property, IReadOnlyList<CssStyleValue> values) =>
            JsValue.Object(new JsArray(realm, [JsValue.String(property), WrapAll(realm, values)]));

        IdlInterfaces.Operation(realm, prototype, "entries", 0, (self, _) =>
            IteratorIntrinsics.CreateArrayIterator(realm, JsValue.Object(Snapshot(self, "entries", Pair)), ArrayIteratorKind.Value));
        IdlInterfaces.Operation(realm, prototype, "keys", 0, (self, _) =>
            IteratorIntrinsics.CreateArrayIterator(realm, JsValue.Object(Snapshot(self, "keys", (p, _) => JsValue.String(p))), ArrayIteratorKind.Value));
        IdlInterfaces.Operation(realm, prototype, "values", 0, (self, _) =>
            IteratorIntrinsics.CreateArrayIterator(realm, JsValue.Object(Snapshot(self, "values", (_, v) => WrapAll(realm, v))), ArrayIteratorKind.Value));
        IdlInterfaces.Operation(realm, prototype, "forEach", 1, (self, args) =>
        {
            var map = IdlMarshal.Receiver<StylePropertyMapReadOnly>(realm, self, "StylePropertyMapReadOnly", "forEach");
            var callback = IdlMarshal.Argument(args, 0);
            if (!AbstractOperations.IsCallable(callback))
            {
                throw new JsThrow(realm.NewTypeError("StylePropertyMapReadOnly.forEach requires a callable."));
            }

            foreach (var (property, values) in map.Entries())
            {
                AbstractOperations.Call(realm.ActiveVm, callback, IdlMarshal.Argument(args, 1), [WrapAll(realm, values), JsValue.String(property), self]);
            }

            return JsValue.Undefined;
        });
        prototype.DefineOwnProperty(SymbolCtor.Iterator, PropertyDescriptor.Data(prototype.Get("entries"), writable: true, enumerable: false, configurable: true));
    }

    private static partial JsValue StylePropertyMapReadOnlyGet(JsRealm realm, StylePropertyMapReadOnly self, JsObject wrapper, string @property) =>
        self.Get(@property) is { } value ? IdlInterfaces.Wrap(realm, value) : JsValue.Undefined;

    private static partial JsValue StylePropertyMapReadOnlyGetAll(JsRealm realm, StylePropertyMapReadOnly self, JsObject wrapper, string @property) =>
        WrapAll(realm, self.GetAll(@property));

    private static partial JsValue StylePropertyMapSet(JsRealm realm, StylePropertyMap self, JsValue[] args)
    {
        var (property, values) = MapArguments(realm, args);
        self.Set(property, values);
        return JsValue.Undefined;
    }

    private static partial JsValue StylePropertyMapAppend(JsRealm realm, StylePropertyMap self, JsValue[] args)
    {
        var (property, values) = MapArguments(realm, args);
        self.Append(property, values);
        return JsValue.Undefined;
    }

    // (CSSStyleValue or USVString)... after the property name.
    private static (string Property, List<StylePropertyInput> Values) MapArguments(JsRealm realm, JsValue[] args)
    {
        string property = IdlMarshal.ToUsvString(realm, args[0]);
        var values = new List<StylePropertyInput>(Math.Max(0, args.Length - 1));
        foreach (var arg in args.Skip(1))
        {
            values.Add(IdlInterfaces.Unwrap<CssStyleValue>(arg) is { } value
                ? new StylePropertyInput.Value(value)
                : new StylePropertyInput.Text(IdlMarshal.ToUsvString(realm, arg)));
        }

        return (property, values);
    }

    private static partial void InstallCSSUnparsedValueIterable(JsRealm realm, JsObject prototype) => ArrayIterable(realm, prototype);

    private static partial Func<CssUnparsedValue> ConstructCSSUnparsedValue(JsRealm realm, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 1, "CSSUnparsedValue", "constructor");
        var members = Sequence(realm, args[0], value => Segment(realm, value));
        return () => new CssUnparsedValue(members);
    }

    private static partial JsValue CSSUnparsedValueIndexedGetter(JsRealm realm, CssUnparsedValue self, int index) => self.Item(index) switch
    {
        CssUnparsedSegment.Text { Value: var text } => JsValue.String(text),
        CssUnparsedSegment.Variable { Reference: var reference } => IdlInterfaces.Wrap(realm, reference),
        _ => throw new InvalidOperationException(),
    };

    private static partial void CSSUnparsedValueIndexedSetter(JsRealm realm, CssUnparsedValue self, int index, JsValue value) =>
        self.SetItem((uint)index, Segment(realm, value));

    // CSSUnparsedSegment = (USVString or CSSVariableReferenceValue).
    private static CssUnparsedSegment Segment(JsRealm realm, JsValue value) =>
        IdlInterfaces.Unwrap<CssVariableReferenceValue>(value) is { } reference
            ? new CssUnparsedSegment.Variable(reference)
            : new CssUnparsedSegment.Text(IdlMarshal.ToUsvString(realm, value));

    private static partial JsValue CSSNumericValueAdd(JsRealm realm, CssNumericValue self, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, self.Add(Numberish(realm, args)));

    private static partial JsValue CSSNumericValueSub(JsRealm realm, CssNumericValue self, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, self.Sub(Numberish(realm, args)));

    private static partial JsValue CSSNumericValueMul(JsRealm realm, CssNumericValue self, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, self.Mul(Numberish(realm, args)));

    private static partial JsValue CSSNumericValueDiv(JsRealm realm, CssNumericValue self, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, self.Div(Numberish(realm, args)));

    private static partial JsValue CSSNumericValueMin(JsRealm realm, CssNumericValue self, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, self.Min(Numberish(realm, args)));

    private static partial JsValue CSSNumericValueMax(JsRealm realm, CssNumericValue self, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, self.Max(Numberish(realm, args)));

    private static partial JsValue CSSNumericValueEquals(JsRealm realm, CssNumericValue self, JsValue[] args) =>
        JsValue.Boolean(self.EqualsAll(Numberish(realm, args)));

    private static partial JsValue CSSNumericValueToSum(JsRealm realm, CssNumericValue self, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, self.ToSum([.. args.Select(arg => IdlMarshal.ToUsvString(realm, arg))]));

    // The CSSNumericType dictionary: members in lexicographic order, a zero power omitted.
    private static partial JsValue CSSNumericValueType(JsRealm realm, CssNumericValue self, JsObject wrapper)
    {
        var type = self.NumericType;
        var members = new SortedDictionary<string, JsValue>(StringComparer.Ordinal);
        foreach (var (baseType, power) in type.Entries)
        {
            members[BaseTypeName(baseType)] = JsValue.Number(power);
        }

        if (type.PercentHint is { } hint)
        {
            members["percentHint"] = JsValue.String(BaseTypeName(hint));
        }

        var result = new JsObject(realm.ObjectPrototype);
        foreach (var (name, value) in members)
        {
            result.DefineOwnProperty(name, PropertyDescriptor.Data(value, writable: true, enumerable: true, configurable: true));
        }

        return JsValue.Object(result);
    }

    private static string BaseTypeName(CssNumericBaseType baseType) => baseType switch
    {
        CssNumericBaseType.Length => "length",
        CssNumericBaseType.Angle => "angle",
        CssNumericBaseType.Time => "time",
        CssNumericBaseType.Frequency => "frequency",
        CssNumericBaseType.Resolution => "resolution",
        CssNumericBaseType.Flex => "flex",
        CssNumericBaseType.Percent => "percent",
        _ => throw new InvalidOperationException(),
    };

    private static partial JsValue CSSNumericValueStaticParse(JsRealm realm, string @cssText) =>
        IdlInterfaces.Wrap(realm, CssNumericValue.Parse(@cssText));

    private static partial Func<CssMathSum> ConstructCSSMathSum(JsRealm realm, JsValue[] args)
    {
        var values = Numberish(realm, args);
        return () => new CssMathSum(values);
    }

    private static partial Func<CssMathProduct> ConstructCSSMathProduct(JsRealm realm, JsValue[] args)
    {
        var values = Numberish(realm, args);
        return () => new CssMathProduct(values);
    }

    private static partial Func<CssMathNegate> ConstructCSSMathNegate(JsRealm realm, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 1, "CSSMathNegate", "constructor");
        var value = Numberish(realm, args[0]);
        return () => new CssMathNegate(value);
    }

    private static partial Func<CssMathInvert> ConstructCSSMathInvert(JsRealm realm, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 1, "CSSMathInvert", "constructor");
        var value = Numberish(realm, args[0]);
        return () => new CssMathInvert(value);
    }

    private static partial Func<CssMathMin> ConstructCSSMathMin(JsRealm realm, JsValue[] args)
    {
        var values = Numberish(realm, args);
        return () => new CssMathMin(values);
    }

    private static partial Func<CssMathMax> ConstructCSSMathMax(JsRealm realm, JsValue[] args)
    {
        var values = Numberish(realm, args);
        return () => new CssMathMax(values);
    }

    private static partial Func<CssMathClamp> ConstructCSSMathClamp(JsRealm realm, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 3, "CSSMathClamp", "constructor");
        var lower = Numberish(realm, args[0]);
        var value = Numberish(realm, args[1]);
        var upper = Numberish(realm, args[2]);
        return () => new CssMathClamp(lower, value, upper);
    }

    private static partial void InstallCSSNumericArrayIterable(JsRealm realm, JsObject prototype) => ArrayIterable(realm, prototype);

    private static partial void InstallCSSTransformValueIterable(JsRealm realm, JsObject prototype) => ArrayIterable(realm, prototype);

    private static partial Func<CssTransformValue> ConstructCSSTransformValue(JsRealm realm, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 1, "CSSTransformValue", "constructor");
        var transforms = Sequence(realm, args[0], value => IdlMarshal.ToInterface<CssTransformComponent>(realm, value, "CSSTransformComponent"));
        return () => new CssTransformValue(transforms);
    }

    private static partial JsValue GetCSSRotateX(JsRealm realm, CssRotate self, JsObject wrapper) => IdlInterfaces.Wrap(realm, self.X);

    private static partial void SetCSSRotateX(JsRealm realm, CssRotate self, JsObject wrapper, JsValue value) => self.X = Numberish(realm, value);

    private static partial JsValue GetCSSRotateY(JsRealm realm, CssRotate self, JsObject wrapper) => IdlInterfaces.Wrap(realm, self.Y);

    private static partial void SetCSSRotateY(JsRealm realm, CssRotate self, JsObject wrapper, JsValue value) => self.Y = Numberish(realm, value);

    private static partial JsValue GetCSSRotateZ(JsRealm realm, CssRotate self, JsObject wrapper) => IdlInterfaces.Wrap(realm, self.Z);

    private static partial void SetCSSRotateZ(JsRealm realm, CssRotate self, JsObject wrapper, JsValue value) => self.Z = Numberish(realm, value);

    // Overloads by argument count: (angle) or (x, y, z, angle).
    private static partial Func<CssRotate> ConstructCSSRotate(JsRealm realm, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 1, "CSSRotate", "constructor");
        if (args.Length < 4)
        {
            if (args.Length > 1)
            {
                throw new JsThrow(realm.NewTypeError("CSSRotate takes an angle, or x, y, z and an angle."));
            }

            var angle = IdlMarshal.ToInterface<CssNumericValue>(realm, args[0], "CSSNumericValue");
            return () => new CssRotate(angle);
        }

        var x = Numberish(realm, args[0]);
        var y = Numberish(realm, args[1]);
        var z = Numberish(realm, args[2]);
        var angle3d = IdlMarshal.ToInterface<CssNumericValue>(realm, args[3], "CSSNumericValue");
        return () => new CssRotate(x, y, z, angle3d);
    }

    private static partial JsValue GetCSSScaleX(JsRealm realm, CssScale self, JsObject wrapper) => IdlInterfaces.Wrap(realm, self.X);

    private static partial void SetCSSScaleX(JsRealm realm, CssScale self, JsObject wrapper, JsValue value) => self.X = Numberish(realm, value);

    private static partial JsValue GetCSSScaleY(JsRealm realm, CssScale self, JsObject wrapper) => IdlInterfaces.Wrap(realm, self.Y);

    private static partial void SetCSSScaleY(JsRealm realm, CssScale self, JsObject wrapper, JsValue value) => self.Y = Numberish(realm, value);

    private static partial JsValue GetCSSScaleZ(JsRealm realm, CssScale self, JsObject wrapper) => IdlInterfaces.Wrap(realm, self.Z);

    private static partial void SetCSSScaleZ(JsRealm realm, CssScale self, JsObject wrapper, JsValue value) => self.Z = Numberish(realm, value);

    private static partial Func<CssScale> ConstructCSSScale(JsRealm realm, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 2, "CSSScale", "constructor");
        var x = Numberish(realm, args[0]);
        var y = Numberish(realm, args[1]);
        var z = IdlMarshal.Argument(args, 2) is { IsUndefined: false } third ? Numberish(realm, third) : null;
        return () => new CssScale(x, y, z);
    }

    private static partial JsValue GetCSSPerspectiveLength(JsRealm realm, CssPerspective self, JsObject wrapper) => self.Length switch
    {
        CssPerspectiveLength.Length { Value: var value } => IdlInterfaces.Wrap(realm, value),
        CssPerspectiveLength.Keyword { Value: var keyword } => IdlInterfaces.Wrap(realm, keyword),
        _ => throw new InvalidOperationException(),
    };

    private static partial void SetCSSPerspectiveLength(JsRealm realm, CssPerspective self, JsObject wrapper, JsValue value) =>
        self.Length = PerspectiveValue(realm, value);

    private static partial Func<CssPerspective> ConstructCSSPerspective(JsRealm realm, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 1, "CSSPerspective", "constructor");
        var length = PerspectiveValue(realm, args[0]);
        return () => new CssPerspective(length);
    }

    // CSSPerspectiveValue = (CSSNumericValue or CSSKeywordish); a string is a keyword.
    private static CssPerspectiveLength PerspectiveValue(JsRealm realm, JsValue value)
    {
        if (IdlInterfaces.Unwrap<CssNumericValue>(value) is { } numeric)
        {
            return new CssPerspectiveLength.Length(numeric);
        }

        if (IdlInterfaces.Unwrap<CssKeywordValue>(value) is { } keyword)
        {
            return new CssPerspectiveLength.Keyword(keyword);
        }

        return new CssPerspectiveLength.Keyword(new CssKeywordValue(IdlMarshal.ToDomString(realm, value)));
    }

    private static partial Func<CssMatrixComponent> ConstructCSSMatrixComponent(JsRealm realm, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 1, "CSSMatrixComponent", "constructor");
        var matrix = IdlMarshal.ToInterface<DomMatrixReadOnly>(realm, args[0], "DOMMatrixReadOnly");
        var options = IdlMarshal.ToDictionary(realm, IdlMarshal.Argument(args, 1), "CSSMatrixComponentOptions");
        bool? is2D = IdlMarshal.DictionaryMember(realm, options, "is2D") is { IsUndefined: false } flag ? JsValue.ToBoolean(flag) : null;
        return () => new CssMatrixComponent(matrix, is2D);
    }

    // Web IDL § 3.7.9: an indexed value iterable uses the Array.prototype methods.
    private static void ArrayIterable(JsRealm realm, JsObject prototype)
    {
        foreach (string name in new[] { "entries", "keys", "values", "forEach" })
        {
            prototype.DefineOwnProperty(name, PropertyDescriptor.Data(realm.ArrayPrototype.Get(name), writable: true, enumerable: true, configurable: true));
        }

        IdlInterfaces.ArrayValuesIterator(realm, prototype);
    }

    private static JsValue WrapAll(JsRealm realm, IEnumerable<CssStyleValue> values) =>
        JsValue.Object(new JsArray(realm, [.. values.Select(value => IdlInterfaces.Wrap(realm, value))]));

    // "Rectify a numberish value": a number becomes a CSSUnitValue in "number".
    private static CssNumericValue Numberish(JsRealm realm, JsValue value) =>
        IdlInterfaces.Unwrap<CssNumericValue>(value) ?? new CssUnitValue(IdlMarshal.ToDouble(realm, value), "number");

    private static List<CssNumericValue> Numberish(JsRealm realm, JsValue[] values) => [.. values.Select(value => Numberish(realm, value))];

    // Web IDL § 3.2.24 sequence<T>.
    private static List<T> Sequence<T>(JsRealm realm, JsValue value, Func<JsValue, T> convert)
    {
        if (!value.IsObject)
        {
            throw new JsThrow(realm.NewTypeError("The value is not a sequence."));
        }

        var vm = realm.ActiveVm;
        var record = AbstractOperations.GetIterator(realm, vm, value);
        var items = new List<T>();
        while (AbstractOperations.IteratorStep(realm, vm, ref record) is { } step)
        {
            if (items.Count == MaxSequenceLength)
            {
                AbstractOperations.IteratorClose(vm, record);
                throw new JsThrow(realm.NewRangeError($"A sequence argument can hold at most {MaxSequenceLength} items."));
            }

            items.Add(convert(AbstractOperations.IteratorValue(vm, step)));
        }

        return items;
    }
}
