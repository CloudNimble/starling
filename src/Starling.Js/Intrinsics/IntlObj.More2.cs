using System.Collections.Frozen;
using Starling.Common.Text;
using Starling.Js.Runtime;

namespace Starling.Js.Intrinsics;

/// <summary>ECMA-402 Intl.Segmenter (§19) and Intl.DisplayNames (§12) —
/// invariant-English locale data, .NET Globalization where it matches.</summary>
public static partial class IntlObj
{
    // =====================================================================
    //                          Intl.Segmenter
    // =====================================================================

    private enum SegmenterGranularity : byte
    {
        Grapheme,
        Word,
        Sentence,
    }

    private sealed class IntlSegmenterObject(JsObject prototype, string locale, SegmenterGranularity granularity) : JsObject(prototype)
    {
        public string Locale { get; } = locale;
        public SegmenterGranularity Granularity { get; } = granularity;
    }

    private sealed class IntlSegmentsObject(JsObject prototype, IntlSegmenterObject segmenter, string input) : JsObject(prototype)
    {
        public IntlSegmenterObject Segmenter { get; } = segmenter;
        public string Input { get; } = input;
    }

    // NextIndex is always a segment boundary of Input, so each step scans forward from it.
    private sealed class IntlSegmentIteratorObject(JsObject prototype, IntlSegmenterObject segmenter, string input) : JsObject(prototype)
    {
        public IntlSegmenterObject Segmenter { get; } = segmenter;
        public string Input { get; } = input;
        public int NextIndex { get; set; }
    }

    private static void InstallSegmenter(JsRealm realm, JsObject intl)
    {
        var proto = new JsObject(realm.ObjectPrototype);
        var ctor = new JsNativeFunction(realm, "Segmenter", 0, (newTarget, args) =>
        {
            if (!IntrinsicHelpers.IsConstructInvocation(newTarget))
            {
                throw new JsThrow(realm.NewTypeError("Constructor Intl.Segmenter requires 'new'"));
            }

            var locale = ResolveLocale(realm, args.Length > 0 ? args[0] : JsValue.Undefined);
            var options = GetOptionsObject(realm, args.Length > 1 ? args[1] : JsValue.Undefined);
            _ = GetOptionEnum(realm, options, "localeMatcher", ["lookup", "best fit"], "best fit");
            var granularity = GetOptionEnum(realm, options, "granularity", ["grapheme", "word", "sentence"], "grapheme") switch
            {
                "word" => SegmenterGranularity.Word,
                "sentence" => SegmenterGranularity.Sentence,
                _ => SegmenterGranularity.Grapheme,
            };
            var instProto = IntlPrototypeFor(realm, newTarget, "Segmenter", proto);
            return JsValue.Object(new IntlSegmenterObject(instProto, StripExtensions(locale.Name), granularity));
        }, isConstructor: true);
        WireIntlCtor(realm, intl, ctor, proto, "Segmenter", "Intl.Segmenter", IsAvailableLocale);

        var segmentsProto = MakeSegmentsPrototype(realm, MakeSegmentIteratorPrototype(realm));
        IntrinsicHelpers.DefineMethod(realm, proto, "segment", 1, (thisV, args) =>
        {
            var seg = thisV.IsObject && thisV.AsObject is IntlSegmenterObject so
                ? so
                : throw new JsThrow(realm.NewTypeError("Intl.Segmenter.prototype.segment called on incompatible receiver"));
            var arg = args.Length > 0 ? args[0] : JsValue.Undefined;
            if (arg.IsSymbol)
            {
                throw new JsThrow(realm.NewTypeError("Cannot convert a Symbol value to a string"));
            }

            var input = AbstractOperations.ToStringJs(realm.ActiveVm, arg);
            return JsValue.Object(new IntlSegmentsObject(segmentsProto, seg, input));
        });
        IntrinsicHelpers.DefineMethod(realm, proto, "resolvedOptions", 0, (thisV, _) =>
        {
            var seg = thisV.IsObject && thisV.AsObject is IntlSegmenterObject so
                ? so
                : throw new JsThrow(realm.NewTypeError("Intl.Segmenter.prototype.resolvedOptions called on incompatible receiver"));
            var o = realm.NewOrdinaryObject();
            o.Set("locale", JsValue.String(seg.Locale));
            o.Set("granularity", JsValue.String(seg.Granularity switch
            {
                SegmenterGranularity.Word => "word",
                SegmenterGranularity.Sentence => "sentence",
                _ => "grapheme",
            }));
            return JsValue.Object(o);
        });
    }

    /// <summary>§19.5.2 %IntlSegmentsPrototype%.</summary>
    private static JsObject MakeSegmentsPrototype(JsRealm realm, JsObject iteratorProto)
    {
        var segmentsProto = new JsObject(realm.ObjectPrototype);
        IntrinsicHelpers.DefineMethod(realm, segmentsProto, "containing", 1, (thisV, cargs) =>
        {
            var segments = thisV.IsObject && thisV.AsObject is IntlSegmentsObject so
                ? so
                : throw new JsThrow(realm.NewTypeError("%IntlSegmentsPrototype%.containing called on incompatible receiver"));
            var n = AbstractOperations.ToIntegerOrInfinity(realm, cargs.Length > 0 ? cargs[0] : JsValue.Undefined);
            var input = segments.Input;
            if (n < 0 || n >= input.Length)
            {
                return JsValue.Undefined;
            }

            var index = (int)n;
            var granularity = segments.Segmenter.Granularity;
            var start = granularity switch
            {
                SegmenterGranularity.Word => WordBreaks.Preceding(input, index + 1),
                SegmenterGranularity.Sentence => SentenceBreaks.Preceding(input, index + 1),
                _ => GraphemeBreaks.Preceding(input, index + 1),
            };
            return MakeSegmentData(realm, granularity, input, start, NextBoundary(granularity, input, start));
        });
        var iterFn = new JsNativeFunction(realm, "[Symbol.iterator]", 0, (thisV, _) =>
        {
            var segments = thisV.IsObject && thisV.AsObject is IntlSegmentsObject so
                ? so
                : throw new JsThrow(realm.NewTypeError("%IntlSegmentsPrototype%[@@iterator] called on incompatible receiver"));
            return JsValue.Object(new IntlSegmentIteratorObject(iteratorProto, segments.Segmenter, segments.Input));
        }, isConstructor: false);
        segmentsProto.DefineOwnProperty(SymbolCtor.Iterator,
            PropertyDescriptor.Data(JsValue.Object(iterFn), writable: true, enumerable: false, configurable: true));
        return segmentsProto;
    }

    /// <summary>§19.6.2 %IntlSegmentIteratorPrototype%.</summary>
    private static JsObject MakeSegmentIteratorPrototype(JsRealm realm)
    {
        var iteratorProto = new JsObject(realm.IteratorPrototype);
        IntrinsicHelpers.DefineMethod(realm, iteratorProto, "next", 0, (thisV, _) =>
        {
            var iterator = thisV.IsObject && thisV.AsObject is IntlSegmentIteratorObject it
                ? it
                : throw new JsThrow(realm.NewTypeError("%IntlSegmentIteratorPrototype%.next called on incompatible receiver"));
            var input = iterator.Input;
            var start = iterator.NextIndex;
            if (start >= input.Length)
            {
                return IteratorIntrinsics.MakeResult(realm, JsValue.Undefined, done: true);
            }

            var granularity = iterator.Segmenter.Granularity;
            var end = NextBoundary(granularity, input, start);
            iterator.NextIndex = end;
            return IteratorIntrinsics.MakeResult(realm, MakeSegmentData(realm, granularity, input, start, end), done: false);
        });
        iteratorProto.DefineOwnProperty(SymbolCtor.ToStringTag,
            PropertyDescriptor.Data(JsValue.String("Segmenter String Iterator"), writable: false, enumerable: false, configurable: true));
        return iteratorProto;
    }

    // The boundary after start, which must itself be a boundary.
    private static int NextBoundary(SegmenterGranularity granularity, string input, int start) => granularity switch
    {
        SegmenterGranularity.Word => WordBreaks.Next(input, start),
        SegmenterGranularity.Sentence => SentenceBreaks.Next(input, start),
        _ => GraphemeBreaks.Next(input, start),
    };

    /// <summary>§19.7.1 CreateSegmentDataObject.</summary>
    private static JsValue MakeSegmentData(JsRealm realm, SegmenterGranularity granularity, string input, int start, int end)
    {
        var d = realm.NewOrdinaryObject();
        d.Set("segment", JsValue.String(input[start..end]));
        d.Set("index", JsValue.Number(start));
        d.Set("input", JsValue.String(input));
        if (granularity == SegmenterGranularity.Word)
        {
            d.Set("isWordLike", JsValue.Boolean(IsWordLike(input.AsSpan(start, end - start))));
        }

        return JsValue.Object(d);
    }

    // A word segment is word-like when it holds a letter, which includes ideographs and kana, or a decimal or
    // letter number, as ICU's letter, number, kana and ideographic rule statuses mark it.
    private static bool IsWordLike(ReadOnlySpan<char> segment)
    {
        foreach (var rune in segment.EnumerateRunes())
        {
            switch (System.Text.Rune.GetUnicodeCategory(rune))
            {
                case System.Globalization.UnicodeCategory.UppercaseLetter:
                case System.Globalization.UnicodeCategory.LowercaseLetter:
                case System.Globalization.UnicodeCategory.TitlecaseLetter:
                case System.Globalization.UnicodeCategory.ModifierLetter:
                case System.Globalization.UnicodeCategory.OtherLetter:
                case System.Globalization.UnicodeCategory.DecimalDigitNumber:
                case System.Globalization.UnicodeCategory.LetterNumber:
                    return true;
            }
        }

        return false;
    }

    // =====================================================================
    //                          Intl.DisplayNames
    // =====================================================================

    private sealed class IntlDisplayNamesObject(
        JsObject prototype, string locale, string type, string style, string fallback, string? languageDisplay) : JsObject(prototype)
    {
        public string Locale { get; } = locale;
        public string Type { get; } = type;
        public string Style { get; } = style;
        public string Fallback { get; } = fallback;
        public string? LanguageDisplay { get; } = languageDisplay;
    }

    private static readonly FrozenDictionary<string, string> EnCurrencyNames = ParseNameTable(CldrEnCurrencyNames);

    private static readonly FrozenDictionary<string, string> EnCalendarNames = ParseNameTable(CldrEnCalendarNames);

    /// <summary>Reads a generated "key=name|key=name" table.</summary>
    private static FrozenDictionary<string, string> ParseNameTable(string data)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in data.Split('|'))
        {
            var sep = entry.IndexOf('=', StringComparison.Ordinal);
            map[entry[..sep]] = entry[(sep + 1)..];
        }

        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static void InstallDisplayNames(JsRealm realm, JsObject intl)
    {
        var proto = new JsObject(realm.ObjectPrototype);
        JsNativeFunction? ctor = null;
        ctor = new JsNativeFunction(realm, "DisplayNames", 2, (newTarget, args) =>
        {
            if (!IntrinsicHelpers.IsConstructInvocation(newTarget))
            {
                throw new JsThrow(realm.NewTypeError("Constructor Intl.DisplayNames requires 'new'"));
            }

            // §12.1.1 step 2 — OrdinaryCreateFromConstructor reads
            // newTarget.prototype before any option validation.
            var instProto = IntlPrototypeFor(realm, newTarget, "DisplayNames", proto);
            var locale = ResolveLocale(realm, args.Length > 0 ? args[0] : JsValue.Undefined);
            // §12.1.1 step 3 — options is REQUIRED (GetOptionsObject, then a
            // required `type`).
            if (args.Length < 2 || args[1].IsUndefined)
            {
                throw new JsThrow(realm.NewTypeError("Intl.DisplayNames requires an options argument with a 'type'"));
            }

            var options = GetOptionsObject(realm, args[1]);
            _ = GetOptionEnum(realm, options, "localeMatcher", ["lookup", "best fit"], "best fit");
            var style = GetOptionEnum(realm, options, "style", ["narrow", "short", "long"], "long")!;
            var type = GetOptionEnum(realm, options, "type",
                ["language", "region", "script", "currency", "calendar", "dateTimeField"], null)
                ?? throw new JsThrow(realm.NewTypeError("Intl.DisplayNames options must include a 'type'"));
            var fallback = GetOptionEnum(realm, options, "fallback", ["code", "none"], "code")!;
            var languageDisplay = GetOptionEnum(realm, options, "languageDisplay", ["dialect", "standard"], "dialect")!;
            return JsValue.Object(new IntlDisplayNamesObject(
                instProto, StripExtensions(locale.Name), type, style, fallback,
                type == "language" ? languageDisplay : null));
        }, isConstructor: true);
        WireIntlCtor(realm, intl, ctor, proto, "DisplayNames", "Intl.DisplayNames", IsAvailableLocale);

        IntrinsicHelpers.DefineMethod(realm, proto, "of", 1, (thisV, args) =>
        {
            var dn = thisV.IsObject && thisV.AsObject is IntlDisplayNamesObject d
                ? d
                : throw new JsThrow(realm.NewTypeError("Intl.DisplayNames.prototype.of called on incompatible receiver"));
            var code = AbstractOperations.ToStringJs(realm.ActiveVm, args.Length > 0 ? args[0] : JsValue.Undefined);
            code = CanonicalizeDisplayNamesCode(realm, dn.Type, code);
            var name = DisplayNameOf(realm, dn.Type, code);
            if (name is not null)
            {
                return JsValue.String(name);
            }

            return dn.Fallback == "code" ? JsValue.String(code) : JsValue.Undefined;
        });
        IntrinsicHelpers.DefineMethod(realm, proto, "resolvedOptions", 0, (thisV, _) =>
        {
            var dn = thisV.IsObject && thisV.AsObject is IntlDisplayNamesObject d
                ? d
                : throw new JsThrow(realm.NewTypeError("Intl.DisplayNames.prototype.resolvedOptions called on incompatible receiver"));
            var o = realm.NewOrdinaryObject();
            o.Set("locale", JsValue.String(dn.Locale));
            o.Set("style", JsValue.String(dn.Style));
            o.Set("type", JsValue.String(dn.Type));
            o.Set("fallback", JsValue.String(dn.Fallback));
            if (dn.LanguageDisplay is not null)
            {
                o.Set("languageDisplay", JsValue.String(dn.LanguageDisplay));
            }

            return JsValue.Object(o);
        });
    }

    private static string CanonicalizeDisplayNamesCode(JsRealm realm, string type, string code)
    {
        switch (type)
        {
            case "language":
                {
                    if (!TryParseUnicodeLocaleId(code, out var id)
                        || id.HasT || id.HasU || id.OtherExtensions.Count > 0 || id.PrivateUse is not null)
                    {
                        throw new JsThrow(realm.NewRangeError($"Invalid language code: '{code}'"));
                    }

                    CanonicalizeLocaleId(id);
                    return id.BaseName();
                }

            case "region":
                if (!IsRegionSubtag(code))
                {
                    throw new JsThrow(realm.NewRangeError($"Invalid region code: '{code}'"));
                }

                return code.ToUpperInvariant();
            case "script":
                if (!IsScriptSubtag(code))
                {
                    throw new JsThrow(realm.NewRangeError($"Invalid script code: '{code}'"));
                }

                return TitleCaseSubtag(code);
            case "currency":
                if (!IsWellFormedCurrencyCode(code))
                {
                    throw new JsThrow(realm.NewRangeError($"Invalid currency code: '{code}'"));
                }

                return code.ToUpperInvariant();
            case "calendar":
                if (!IsWellFormedNumberingSystem(code))
                {
                    throw new JsThrow(realm.NewRangeError($"Invalid calendar: '{code}'"));
                }

                return CanonicalizeCalendarAlias(code.ToLowerInvariant());
            default:
                return code;
        }
    }

    private static string? DisplayNameOf(JsRealm realm, string type, string code)
    {
        switch (type)
        {
            case "language":
                return code switch
                {
                    "en" => "English",
                    "en-US" => "American English",
                    "en-GB" => "British English",
                    "de" => "German",
                    "fr" => "French",
                    "es" => "Spanish",
                    "it" => "Italian",
                    "ja" => "Japanese",
                    "ko" => "Korean",
                    "zh" => "Chinese",
                    "pt" => "Portuguese",
                    "ru" => "Russian",
                    "ar" => "Arabic",
                    "hi" => "Hindi",
                    "nl" => "Dutch",
                    "pl" => "Polish",
                    "th" => "Thai",
                    "tr" => "Turkish",
                    "sv" => "Swedish",
                    _ => null,
                };

            case "region":
                return code switch
                {
                    "US" => "United States",
                    "GB" => "United Kingdom",
                    "DE" => "Germany",
                    "FR" => "France",
                    "ES" => "Spain",
                    "IT" => "Italy",
                    "JP" => "Japan",
                    "KR" => "South Korea",
                    "CN" => "China",
                    "BR" => "Brazil",
                    "RU" => "Russia",
                    "IN" => "India",
                    "CA" => "Canada",
                    "AU" => "Australia",
                    "MX" => "Mexico",
                    "NL" => "Netherlands",
                    "419" => "Latin America",
                    _ => null,
                };

            case "script":
                return code switch
                {
                    "Latn" => "Latin",
                    "Cyrl" => "Cyrillic",
                    "Arab" => "Arabic",
                    "Hans" => "Simplified Han",
                    "Hant" => "Traditional Han",
                    "Grek" => "Greek",
                    "Hebr" => "Hebrew",
                    "Kana" => "Katakana",
                    "Hira" => "Hiragana",
                    "Deva" => "Devanagari",
                    _ => null,
                };

            case "currency":
                if (code.Length != 3 || !code.All(char.IsAsciiLetter))
                {
                    throw new JsThrow(realm.NewRangeError($"Invalid currency code: '{code}'"));
                }

                return EnCurrencyNames.GetValueOrDefault(code.ToUpperInvariant());

            case "calendar":
                return EnCalendarNames.GetValueOrDefault(code);

            case "dateTimeField":
                return code switch
                {
                    "era" => "era",
                    "year" => "year",
                    "quarter" => "quarter",
                    "month" => "month",
                    "weekOfYear" => "week",
                    "weekday" => "day of the week",
                    "day" => "day",
                    "dayPeriod" => "AM/PM",
                    "hour" => "hour",
                    "minute" => "minute",
                    "second" => "second",
                    "timeZoneName" => "time zone",
                    _ => throw new JsThrow(realm.NewRangeError($"Invalid dateTimeField: '{code}'")),
                };

            default:
                return null;
        }
    }

}
