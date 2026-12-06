// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Js.Tests.Intrinsics;

[TestClass]
public sealed class IntlSegmenterTests
{
    [Spec("ecma402", "https://tc39.es/ecma402/#sec-findboundary", "19.8.1 FindBoundary")]
    [Spec("uax29", "https://www.unicode.org/reports/tr29/#Grapheme_Cluster_Boundary_Rules", "3.1.1")]
    [SpecFact]
    [DataRow("e\\u0301x", "[\"e\u0301\",\"x\"]")]
    [DataRow("\\r\\na", """["\r\n","a"]""")]
    [DataRow("\\u{1F469}\\u200D\\u{1F469}\\u200D\\u{1F467}!", """["👩‍👩‍👧","!"]""")]
    [DataRow("\\u{1F1FA}\\u{1F1F8}\\u{1F1EB}\\u{1F1F7}\\u{1F1E9}", """["🇺🇸","🇫🇷","🇩"]""")]
    [DataRow("\\u1100\\u1161\\u11A8\\uAC01", "[\"\u1100\u1161\u11A8\",\"\uAC01\"]")]
    [DataRow("\\u0915\\u094D\\u0937a", """["क्ष","a"]""")]
    [DataRow("\\u{1F44D}\\u{1F3FD}", """["👍🏽"]""")]
    public void Grapheme_segments_follow_extended_grapheme_clusters(string source, string expected)
    {
        Segments("grapheme", source).Should().Be(expected);
    }

    [Spec("ecma402", "https://tc39.es/ecma402/#sec-findboundary", "19.8.1 FindBoundary")]
    [Spec("uax29", "https://www.unicode.org/reports/tr29/#Word_Boundary_Rules", "4.1.1")]
    [SpecFact]
    [DataRow("can't stop", """["can't"," ","stop"]""")]
    [DataRow("Pi is 3.14, ok", """["Pi"," ","is"," ","3.14",","," ","ok"]""")]
    [DataRow("a  b", """["a","  ","b"]""")]
    [DataRow("cafe\\u0301 bar", "[\"cafe\u0301\",\" \",\"bar\"]")]
    [DataRow("\\u{1F469}\\u200D\\u{1F469}\\u200D\\u{1F467} hi", """["👩‍👩‍👧"," ","hi"]""")]
    [DataRow("\\u{1F1FA}\\u{1F1F8}\\u{1F1EB}\\u{1F1F7}", """["🇺🇸","🇫🇷"]""")]
    [DataRow("\\uD55C\\uAD6D\\uC5B4 \\uD14D", """["한국어"," ","텍"]""")]
    [DataRow("a\\r\\nb", """["a","\r\n","b"]""")]
    [DataRow("snake_case x", """["snake_case"," ","x"]""")]
    public void Word_segments_follow_the_word_boundary_rules(string source, string expected)
    {
        Segments("word", source).Should().Be(expected);
    }

    [Spec("ecma402", "https://tc39.es/ecma402/#sec-createsegmentdataobject", "19.7.1 CreateSegmentDataObject")]
    [SpecFact]
    public void IsWordLike_is_true_for_letters_numbers_and_ideographs()
    {
        Eval("""
            Array.from(new Intl.Segmenter('en', { granularity: 'word' }).segment('Hi, 42 中\u{1F600} _ 한'),
                s => s.segment + ':' + s.isWordLike).join('|')
            """).AsString.Should().Be("Hi:true|,:false| :false|42:true| :false|中:true|😀:false| :false|_:false| :false|한:true");
    }

    [Spec("ecma402", "https://tc39.es/ecma402/#sec-findboundary", "19.8.1 FindBoundary")]
    [Spec("uax29", "https://www.unicode.org/reports/tr29/#Sentence_Boundary_Rules", "5.1")]
    [SpecFact]
    [DataRow("He said \"Stop!\" Then left.", """["He said \"Stop!\" ","Then left."]""")]
    [DataRow("(Yes.) No.", """["(Yes.) ","No."]""")]
    [DataRow("e.g. this works. Next.", """["e.g. this works. ","Next."]""")]
    [DataRow("Pi is 3.14 today.", """["Pi is 3.14 today."]""")]
    [DataRow("U.S.A. today is fine.", """["U.S.A. today is fine."]""")]
    [DataRow("Wait?! Yes.", """["Wait?! ","Yes."]""")]
    [DataRow("One\\r\\nTwo", """["One\r\n","Two"]""")]
    [DataRow("\\u4ECA\\u65E5\\u3002\\u660E\\u65E5\\u3002", """["今日。","明日。"]""")]
    [DataRow("Go.\\u0301 Now", "[\"Go.\u0301 \",\"Now\"]")]
    public void Sentence_segments_follow_the_sentence_boundary_rules(string source, string expected)
    {
        Segments("sentence", source).Should().Be(expected);
    }

    [Spec("ecma402", "https://tc39.es/ecma402/#sec-%intlsegmentsprototype%.containing", "19.5.2.1 %IntlSegmentsPrototype%.containing")]
    [SpecFact]
    public void Containing_returns_the_segment_around_a_code_unit_index()
    {
        Eval("""
            const s = new Intl.Segmenter('en', { granularity: 'sentence' }).segment('He said "Stop!" Then left.');
            const d = s.containing(17);
            [d.segment, d.index, d.input === s.containing(0).input, s.containing(15).index, s.containing(-1), s.containing(26), s.containing(1.9).index].join('|')
            """).AsString.Should().Be("Then left.|16|true|0|||0");
        Eval("""
            const w = new Intl.Segmenter('en', { granularity: 'word' }).segment('a \u{1F1FA}\u{1F1F8}\u{1F1EB}\u{1F1F7}');
            const d = w.containing(7);
            [d.segment, d.index, d.isWordLike].join('|')
            """).AsString.Should().Be("🇫🇷|6|false");
        Eval("String(new Intl.Segmenter().segment('e\\u0301').containing(1).segment === 'e\\u0301')").AsString.Should().Be("true");
    }

    [Spec("ecma402", "https://tc39.es/ecma402/#sec-%intlsegmentiteratorprototype%-object", "19.6.2 The %IntlSegmentIteratorPrototype% Object")]
    [SpecFact]
    public void Iterator_has_the_segment_iterator_prototype()
    {
        Eval("""
            const it = new Intl.Segmenter().segment('ab')[Symbol.iterator]();
            const proto = Object.getPrototypeOf(it);
            const iterProto = Object.getPrototypeOf(Object.getPrototypeOf([][Symbol.iterator]()));
            [proto[Symbol.toStringTag], Object.getPrototypeOf(proto) === iterProto, Object.hasOwn(it, 'next'),
                typeof proto.next, it.next().value.segment, it.next().value.index, it.next().done].join('|')
            """).AsString.Should().Be("Segmenter String Iterator|true|false|function|a|1|true");
    }

    [Spec("ecma402", "https://tc39.es/ecma402/#sec-%intlsegmentiteratorprototype%.next", "19.6.2.1 %IntlSegmentIteratorPrototype%.next")]
    [SpecFact]
    public void Iterator_next_rejects_a_foreign_receiver()
    {
        Eval("""
            const it = new Intl.Segmenter().segment('ab')[Symbol.iterator]();
            try { Object.getPrototypeOf(it).next.call({}); 'ok'; } catch (e) { e.name; }
            """).AsString.Should().Be("TypeError");
    }

    [Spec("ecma402", "https://tc39.es/ecma402/#sec-%intlsegmentsprototype%-object", "19.5.2 The %IntlSegmentsPrototype% Object")]
    [SpecFact]
    public void Segments_prototype_has_no_string_tag()
    {
        Eval("Object.prototype.toString.call(new Intl.Segmenter().segment('a'))").AsString.Should().Be("[object Object]");
    }

    [Spec("ecma402", "https://tc39.es/ecma402/#sec-findboundary", "19.8.1 FindBoundary")]
    [SpecFact]
    public void Empty_and_lone_surrogate_input_segments_by_code_unit()
    {
        Eval("""
            const g = new Intl.Segmenter().segment('');
            [Array.from(g).length, g.containing(0)].join('|')
            """).AsString.Should().Be("0|");
        foreach (var granularity in new[] { "grapheme", "word", "sentence" })
        {
            Eval($$"""
                Array.from(new Intl.Segmenter('en', { granularity: '{{granularity}}' }).segment('𐀀\uDC00'), s => s.index).join()
                """).AsString.Should().Be(granularity == "sentence" ? "0" : "0,2");
        }
    }

    [Spec("ecma402", "https://tc39.es/ecma402/#sec-intl.segmenter.prototype.resolvedoptions", "19.3.2 Intl.Segmenter.prototype.resolvedOptions")]
    [SpecFact]
    public void ResolvedOptions_and_supportedLocalesOf_report_the_locale_and_granularity()
    {
        Eval("JSON.stringify(new Intl.Segmenter('en-US', { granularity: 'word' }).resolvedOptions())")
            .AsString.Should().Be("""{"locale":"en-US","granularity":"word"}""");
        Eval("JSON.stringify(new Intl.Segmenter().resolvedOptions().granularity)").AsString.Should().Be("\"grapheme\"");
        Eval("Intl.Segmenter.supportedLocalesOf(['en-US']).join()").AsString.Should().Be("en-US");
        Eval("try { new Intl.Segmenter('en', { granularity: 'line' }); 'ok'; } catch (e) { e.name; }").AsString.Should().Be("RangeError");
    }

    [SpecFact]
    [Spec("ecma402", "https://tc39.es/ecma402/#sec-%intlsegmentiteratorprototype%.next", "19.6.2.1 %IntlSegmentIteratorPrototype%.next")]
    public void Iteration_over_a_megabyte_covers_every_code_unit()
    {
        Eval("""
            const text = 'Word one, two. '.repeat(70000);
            let n = 0, sum = 0;
            for (const g of ['grapheme', 'word', 'sentence']) {
                for (const s of new Intl.Segmenter('en', { granularity: g }).segment(text)) { n++; sum += s.segment.length; }
            }
            [sum === 3 * text.length, n].join('|')
            """).AsString.Should().Be("true|1680000");
    }

    private static string Segments(string granularity, string source)
        => Eval($"JSON.stringify(Array.from(new Intl.Segmenter('en', {{ granularity: '{granularity}' }}).segment(\"{source.Replace("\"", "\\\"")}\"), s => s.segment))").AsString;

    private static JsValue Eval(string src)
    {
        var program = new JsParser(src).ParseProgram();
        var chunk = JsCompiler.CompileForEval(program);
        return new JsVm(new JsRuntime()).Run(chunk);
    }
}
