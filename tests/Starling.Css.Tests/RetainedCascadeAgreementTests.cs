// SPDX-License-Identifier: Apache-2.0
using System.Text;
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Media;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.PropertiesValues;
using Starling.Css.Selectors;
using Starling.Dom;
using Starling.Spec;

namespace Starling.Css.Tests;

/// <summary>After every change, the styles a retained cascade cache brings up
/// to date equal the styles a new engine computes from scratch, and the cache
/// reports each element whose style values changed.</summary>
[TestClass]
public sealed class RetainedCascadeAgreementTests
{
    private const int Rounds = 120;

    private static readonly string[] Tags = ["div", "span", "p", "section", "li"];
    private static readonly string[] Classes = ["a", "b", "c", "d"];

    private static readonly string[] Simples =
    [
        ".a", ".b", ".c", ".d", "#i3", "#i7", "[id]", "[id='i7']", "[data-x]", "[data-x='1']", ":hover", ":focus", ":focus-visible",
        ":active", ":focus-within", ":target", ":empty", ":first-child", ":last-child", ":only-child",
        ":nth-child(2n+1)", ":nth-of-type(2)", ":nth-last-child(2)", ":not(.b)", ":is(.c, .d)", ":is(.c .d)",
        ":has(> .a)", ":has(.b)", ":has(+ .c)", ":has(~ [data-x])", ":has(:hover)", ":defined", ":nth-child(odd of .a)",
    ];

    private static readonly string[] Combinators = [" ", " > ", " + ", " ~ "];

    private const string SvgNamespace = "http://www.w3.org/2000/svg";

    private static readonly (string Name, string[] Values)[] PresentationAttributes =
    [
        ("fill", ["rgb(255, 0, 0)", "rgb(0, 0, 255)"]),
        ("stop-color", ["rgb(0, 128, 0)", "rgb(1, 2, 3)"]),
        ("stroke-width", ["2", "5px"]),
        ("opacity", ["0.5", "1"]),
        ("display", ["none", "inline"]),
    ];

    private static readonly string[] Declarations =
    [
        "color: rgb(200, 10, 10)", "background-color: rgb(10, 200, 10)", "margin-left: 7px", "font-size: 1.25em",
        "--v: 9px", "width: var(--v, 3px)", "padding-left: var(--r)", "--r: 4px", "outline: 2px solid",
        "display: none", "line-height: 2", "text-decoration-line: underline",
    ];

    private const string FixedRules = """
        @property --r { syntax: '<length>'; inherits: true; initial-value: 1px; }
        @layer base, top;
        @layer top { .b { margin-top: 5px } }
        @layer base { .b { margin-top: 3px; color: rgb(1, 1, 1) } }
        @media (min-width: 600px) { .a { color: rgb(9, 9, 9) } span { padding-top: 2px } }
        div { padding-right: 1em }
        """;

    private const string HasRules = """
        .a:has(+ .c) { margin-bottom: 4px }
        :has(~ [data-x='1']) { border-top: 2px solid }
        li:has(+ * .b) { --v: 11px }
        """;

    private const string ExtraSheet = ".c { padding-top: 4px } :hover > .d { border-left: 3px solid }";

    private const string ShadowSheet = ":host { margin-right: 2px } .a { color: rgb(3, 4, 5) } span:hover { padding-bottom: 6px }";

    [Spec("css-cascade-5", "https://www.w3.org/TR/css-cascade-5/#cascading", section: "6")]
    [Spec("selectors-4", "https://www.w3.org/TR/selectors-4/#relational", section: "14.1")]
    [SpecFact]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(5)]
    [DataRow(6)]
    [DataRow(7)]
    [DataRow(8)]
    public void Retained_styles_match_a_cascade_from_scratch_after_each_change(int seed)
    {
        var random = new Random(seed);
        // Half the corpora leave out :has(), whose anchors would also restyle what other paths must.
        var world = new World(random, withHas: seed % 2 == 1);
        world.Restyle();

        for (var round = 0; round < Rounds; round++)
        {
            var before = world.Snapshot();
            var change = world.Mutate();
            world.Restyle();
            world.CheckAgainstScratch(change);
            world.CheckReport(before, change);
        }

        world.Engine.WorkCounts.Cascaded.Should().BeGreaterThan(0);
    }

    [Spec("selectors-4", "https://www.w3.org/TR/selectors-4/#relational", section: "14.1")]
    [SpecFact]
    public void An_insertion_inside_a_later_sibling_restyles_the_has_anchor_before_it()
    {
        var document = new Document();
        var list = document.CreateElement("ul");
        var first = document.CreateElement("li");
        var second = document.CreateElement("li");
        var inner = document.CreateElement("div");
        document.AppendChild(list);
        list.AppendChild(first);
        list.AppendChild(second);
        second.AppendChild(inner);
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet("li:has(+ li .b) { color: rgb(255, 0, 0) }"));
        var cache = new CascadeCache();
        document.TryDrainStyleChanges(out _);
        engine.PrecomputeTree(list, cache);
        var inputs = engine.CaptureRuleInputs();

        var hot = document.CreateElement("span");
        hot.SetAttribute("class", "b");
        inner.AppendChild(hot);
        var complete = document.TryDrainStyleChanges(out var changes);
        engine.InvalidateSince(cache, document, inputs, complete, changes);
        engine.PrecomputeTree(list, cache);

        engine.Compute(first, context: null, cache).GetPropertyValue("color").Should().Be("rgb(255, 0, 0)");
    }

    [Spec("selectors-4", "https://www.w3.org/TR/selectors-4/#id-selectors", section: "6.7")]
    [TestMethod]
    [DataRow("#x span { color: rgb(255, 0, 0) }", null, "x", true)]
    [DataRow("#x span { color: rgb(255, 0, 0) }", "x", null, false)]
    [DataRow("#x span { color: rgb(255, 0, 0) }", "x", "y", false)]
    [DataRow("#x ~ p span { color: rgb(255, 0, 0) }", null, "x", true)]
    [DataRow("#x ~ p span { color: rgb(255, 0, 0) }", "x", null, false)]
    [DataRow("[id=x] span { color: rgb(255, 0, 0) }", "y", "x", true)]
    [DataRow("[id] span { color: rgb(255, 0, 0) }", null, "z", true)]
    [DataRow("p:has(~ #x) span { color: rgb(255, 0, 0) }", null, "x", true)]
    [DataRow("p:has(~ #x) span { color: rgb(255, 0, 0) }", "x", "y", false)]
    public void An_id_write_restyles_a_retained_cascade(string rule, string? before, string? after, bool red)
    {
        // <section><p><span/></p><div><span/></div><p><span/></p></section>
        var document = new Document();
        var parent = document.CreateElement("section");
        document.AppendChild(parent);
        var target = document.CreateElement("div");
        foreach (var child in (Element[])[document.CreateElement("p"), target, document.CreateElement("p")])
        {
            parent.AppendChild(child);
            child.AppendChild(document.CreateElement("span"));
        }

        if (before is not null)
        {
            target.SetAttribute("id", before);
        }

        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet(rule));
        var cache = new CascadeCache();
        document.TryDrainStyleChanges(out _);
        engine.PrecomputeTree(parent, cache);
        var inputs = engine.CaptureRuleInputs();

        if (after is null)
        {
            target.RemoveAttribute("id");
        }
        else
        {
            target.SetAttribute("id", after);
        }

        var complete = document.TryDrainStyleChanges(out var changes);
        engine.InvalidateSince(cache, document, inputs, complete, changes);
        engine.PrecomputeTree(parent, cache);

        var fresh = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        fresh.AddStyleSheet(CssParser.ParseStyleSheet(rule));
        var reds = 0;
        foreach (var span in parent.DescendantElements().Where(e => e.LocalName == "span"))
        {
            var retained = engine.Compute(span, context: null, cache).GetPropertyValue("color");
            retained.Should().Be(fresh.Compute(span, context: null).GetPropertyValue("color"));
            reds += retained == "rgb(255, 0, 0)" ? 1 : 0;
        }

        (reds > 0).Should().Be(red);
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/semantics-other.html#selector-invalid", section: "4.16.3")]
    [TestMethod]
    public void A_form_id_write_restyles_the_form_a_control_names()
    {
        var document = new Document();
        var body = document.CreateElement("body");
        document.AppendChild(body);
        var form = document.CreateElement("form");
        form.SetAttribute("id", "f");
        var input = document.CreateElement("input");
        input.SetAttribute("form", "g");
        input.SetAttribute("required", "");
        body.AppendChild(form);
        body.AppendChild(input);
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet("form:invalid { color: rgb(255, 0, 0) }"));
        var cache = new CascadeCache();
        document.TryDrainStyleChanges(out _);
        engine.PrecomputeTree(body, cache);
        var inputs = engine.CaptureRuleInputs();
        engine.Compute(form, context: null, cache).GetPropertyValue("color").Should().NotBe("rgb(255, 0, 0)");

        form.SetAttribute("id", "g");
        var complete = document.TryDrainStyleChanges(out var changes);
        engine.InvalidateSince(cache, document, inputs, complete, changes);
        engine.PrecomputeTree(body, cache);

        engine.Compute(form, context: null, cache).GetPropertyValue("color").Should().Be("rgb(255, 0, 0)");
    }

    private sealed class World
    {
        private readonly Random _random;
        private readonly string[] _simples;
        private readonly StyleSheet _main;
        private readonly StyleSheet _extra = CssParser.ParseStyleSheet(ExtraSheet);
        private readonly StyleSheet _shadow = CssParser.ParseStyleSheet(ShadowSheet);
        private readonly ShadowRoot _shadowRoot;
        private readonly Element _body;
        private bool _extraAttached;
        private StyleEngine.RuleInputs? _inputs;
        private readonly HashSet<Element> _moved = new(ReferenceEqualityComparer.Instance);
        private int _ids;

        public World(Random random, bool withHas)
        {
            _random = random;
            _simples = withHas ? Simples : [.. Simples.Where(simple => !simple.Contains(":has", StringComparison.Ordinal))];
            _main = CssParser.ParseStyleSheet(FixedRules + (withHas ? HasRules : "") + RandomRules());
            Document = new Document();
            var html = Document.CreateElement("html");
            _body = Document.CreateElement("body");
            Document.AppendChild(html);
            html.AppendChild(_body);
            for (var i = 0; i < 45; i++)
            {
                Parent().AppendChild(NewElement());
            }

            var host = Document.CreateElement("div");
            host.SetAttribute("id", "host");
            _body.AppendChild(host);
            host.AppendChild(NewElement());
            _shadowRoot = host.AttachShadow(new ShadowRootInit
            {
                Mode = ShadowRootMode.Open,
                DelegatesFocus = false,
                SlotAssignment = SlotAssignmentMode.Named,
                Clonable = false,
                Serializable = false,
            });
            var inner = Document.CreateElement("span");
            inner.SetAttribute("class", "a");
            inner.AppendChild(Document.CreateElement("slot"));
            _shadowRoot.AppendChild(inner);
            _shadowRoot.AppendChild(Document.CreateElement("p"));

            var svg = Document.CreateElementNS(SvgNamespace, "svg");
            _body.AppendChild(svg);
            for (var i = 0; i < 3; i++)
            {
                var group = Document.CreateElementNS(SvgNamespace, "g");
                svg.AppendChild(group);
                group.AppendChild(Document.CreateElementNS(SvgNamespace, "rect"));
                group.AppendChild(Document.CreateElementNS(SvgNamespace, "stop"));
            }

            Engine = new StyleEngine(new CustomPropertyRegistry());
            Engine.AddStyleSheet(_main);
            Engine.AddStyleSheet(_shadow, _shadowRoot);
            Engine.MediaContext = new MediaContext(ViewportWidthPx: 800);
            Engine.InteractionContext = new SelectorMatchContext();
            Document.TryDrainStyleChanges(out _);
        }

        public Document Document { get; }

        public StyleEngine Engine { get; }

        public CascadeCache Cache { get; } = new();

        public void Restyle()
        {
            var complete = Document.TryDrainStyleChanges(out var changes);
            if (_inputs is { } inputs)
            {
                Engine.InvalidateSince(Cache, Document, inputs, complete, changes);
            }

            Engine.PrecomputeTree(Document.DocumentElement!, Cache);
            _inputs = Engine.CaptureRuleInputs();
        }

        public Dictionary<Element, ComputedStyle> Snapshot()
        {
            Cache.TakeRestyled();
            var styles = new Dictionary<Element, ComputedStyle>(ReferenceEqualityComparer.Instance);
            foreach (var element in Elements())
            {
                styles[element] = Engine.Compute(element, context: null, Cache);
            }

            return styles;
        }

        public string Mutate()
        {
            _moved.Clear();
            var element = RandomElement();
            switch (_random.Next(16))
            {
                case 0:
                case 1:
                    var token = Classes[_random.Next(Classes.Length)];
                    var tokens = (element.GetAttribute("class") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
                    if (!tokens.Remove(token))
                    {
                        tokens.Add(token);
                    }

                    element.SetAttribute("class", string.Join(' ', tokens));
                    return $"class of {Name(element)} to '{element.GetAttribute("class")}'";
                case 2:
                    if (_random.Next(3) == 0)
                    {
                        element.RemoveAttribute("data-x");
                    }
                    else
                    {
                        element.SetAttribute("data-x", _random.Next(2).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    }

                    return $"data-x of {Name(element)}";
                case 3:
                    if (_random.Next(4) == 0)
                    {
                        element.RemoveAttribute("id");
                        return $"id of {Name(element)} removed";
                    }

                    var id = $"i{_random.Next(10)}";
                    element.SetAttribute("id", id);
                    return $"id of an element to {id}";
                case 4:
                    Engine.InteractionContext = With(hovered: Maybe());
                    return $"hover to {Name(Engine.InteractionContext.HoveredElement)}";
                case 5:
                    Engine.InteractionContext = With(focused: Maybe(), focusVisible: _random.Next(2) == 0);
                    return $"focus to {Name(Engine.InteractionContext.FocusedElement)}";
                case 6:
                    Engine.InteractionContext = With(active: Maybe());
                    return $"active to {Name(Engine.InteractionContext.ActiveElement)}";
                case 7:
                    Engine.InteractionContext = With(target: Maybe());
                    return $"target to {Name(Engine.InteractionContext.TargetElement)}";
                case 8:
                    var inserted = NewElement();
                    var parent = Parent();
                    var children = parent.ChildNodes.ToList();
                    parent.InsertBefore(inserted, children.Count == 0 ? null : children[_random.Next(children.Count)]);
                    MarkMoved(inserted);
                    return $"insert {Name(inserted)} into {Name(parent)}";
                case 9:
                    if (element.ParentNode is { } from && element != _body && element.ShadowRoot is null && from != _shadowRoot)
                    {
                        from.RemoveChild(element);
                        return $"remove {Name(element)}";
                    }

                    return "nothing";
                case 10:
                    var to = Parent();
                    if (element != _body && element.ShadowRoot is null && !element.Contains(to) && element.ParentNode != _shadowRoot)
                    {
                        to.AppendChild(element);
                        MarkMoved(element);
                        return $"move {Name(element)} under {Name(to)}";
                    }

                    return "nothing";
                case 11:
                    var holders = Elements().Where(e => e.FirstChild is Text).ToList();
                    if (holders.Count != 0 && _random.Next(3) != 0)
                    {
                        element = holders[_random.Next(holders.Count)];
                    }

                    if (element.FirstChild is Text text)
                    {
                        text.Data = text.Data.Length == 0 ? "x" : "";
                    }
                    else
                    {
                        element.InsertBefore(Document.CreateTextNode("t"), element.FirstChild);
                    }

                    return $"text of {Name(element)}";
                case 12:
                    if (_random.Next(3) == 0)
                    {
                        element.RemoveAttribute("style");
                    }
                    else
                    {
                        element.SetAttribute("style", $"color: rgb({_random.Next(255)}, 0, 0); --v: {_random.Next(20)}px");
                    }

                    return $"inline style of {Name(element)}";
                case 13:
                    _extraAttached = !_extraAttached;
                    if (_extraAttached)
                    {
                        Engine.AddStyleSheet(_extra);
                    }
                    else
                    {
                        Engine.RemoveStyleSheet(_extra);
                    }

                    return $"extra sheet attached: {_extraAttached}";
                case 14:
                    var painted = Elements().Where(e => e.Namespace == SvgNamespace).ToList();
                    if (painted.Count == 0)
                    {
                        return "nothing";
                    }

                    var target = painted[_random.Next(painted.Count)];
                    var attribute = PresentationAttributes[_random.Next(PresentationAttributes.Length)];
                    if (_random.Next(4) == 0)
                    {
                        target.RemoveAttribute(attribute.Name);
                    }
                    else
                    {
                        target.SetAttribute(attribute.Name, attribute.Values[_random.Next(attribute.Values.Length)]);
                    }

                    return $"{attribute.Name} of {Name(target)}";
                default:
                    Engine.MediaContext = new MediaContext(ViewportWidthPx: Engine.MediaContext.ViewportWidthPx > 600 ? 500 : 800);
                    return $"viewport width {Engine.MediaContext.ViewportWidthPx}";
            }
        }

        public void CheckAgainstScratch(string change)
        {
            var scratch = new StyleEngine(new CustomPropertyRegistry());
            scratch.AddStyleSheet(_main);
            if (_extraAttached)
            {
                scratch.AddStyleSheet(_extra);
            }

            scratch.AddStyleSheet(_shadow, _shadowRoot);
            scratch.MediaContext = Engine.MediaContext;
            scratch.InteractionContext = Engine.InteractionContext;
            // No cache on this side, so no style is shared: a wrong share on
            // the retained side cannot be matched by the same share here.
            foreach (var element in Elements())
            {
                var retained = Engine.Compute(element, context: null, Cache);
                var expected = scratch.Compute(element, context: null);
                Difference(retained, expected).Should().BeNull($"{Name(element)} after {change}");
            }
        }

        public void CheckReport(Dictionary<Element, ComputedStyle> before, string change)
        {
            var report = new Dictionary<Element, PropertyChange>(ReferenceEqualityComparer.Instance);
            foreach (var restyled in Cache.TakeRestyled())
            {
                report[restyled.Element] = restyled.Change;
            }

            foreach (var element in Elements())
            {
                if (!before.TryGetValue(element, out var old) || _moved.Contains(element))
                {
                    continue;
                }

                var now = Engine.Compute(element, context: null, Cache);
                var expected = PropertyChange.Unknown;
                foreach (var property in PropertyRegistry.All)
                {
                    var name = PropertyRegistry.Name(property);
                    if (old.GetPropertyValue(name) != now.GetPropertyValue(name) && PropertyRegistry.ChangeOf(property) > expected)
                    {
                        expected = PropertyRegistry.ChangeOf(property);
                    }
                }

                if (expected == PropertyChange.Unknown && old.ValuesEqual(now))
                {
                    continue;
                }

                report.Should().ContainKey(element, $"{Name(element)} changed after {change}");
                ((int)report[element]).Should().BeGreaterThanOrEqualTo((int)expected, $"{Name(element)} after {change}");
            }
        }

        private IEnumerable<Element> Elements()
        {
            var stack = new Stack<Node>();
            stack.Push(Document.DocumentElement!);
            while (stack.TryPop(out var node))
            {
                if (node is Element element)
                {
                    yield return element;
                    if (element.ShadowRoot is { } shadow)
                    {
                        stack.Push(shadow);
                    }
                }

                for (var child = node.FirstChild; child is not null; child = child.NextSibling)
                {
                    if (child is Element)
                    {
                        stack.Push(child);
                    }
                }
            }
        }

        private void MarkMoved(Element root)
        {
            _moved.Add(root);
            foreach (var node in root.Descendants())
            {
                if (node is Element element)
                {
                    _moved.Add(element);
                }
            }
        }

        private SelectorMatchContext With(
            Element? hovered = null, Element? focused = null, bool? focusVisible = null, Element? active = null, Element? target = null)
        {
            var current = Engine.InteractionContext!;
            return new SelectorMatchContext
            {
                HoveredElement = hovered ?? current.HoveredElement,
                FocusedElement = focused ?? current.FocusedElement,
                FocusVisible = focusVisible ?? current.FocusVisible,
                ActiveElement = active ?? current.ActiveElement,
                TargetElement = target ?? current.TargetElement,
            };
        }

        private Element? Maybe() => _random.Next(4) == 0 ? null : RandomElement();

        private Element RandomElement()
        {
            var all = Elements().Where(e => e.LocalName != "html").ToList();
            return all[_random.Next(all.Count)];
        }

        private Node Parent()
        {
            var candidates = Elements().Where(e => e.LocalName is not ("html" or "slot") && e.ShadowRoot is null).Cast<Node>().ToList();
            return candidates[_random.Next(candidates.Count)];
        }

        private Element NewElement()
        {
            var element = Document.CreateElement(Tags[_random.Next(Tags.Length)]);
            if (_random.Next(2) == 0)
            {
                element.SetAttribute("class", Classes[_random.Next(Classes.Length)]);
            }

            if (_random.Next(4) == 0)
            {
                element.SetAttribute("id", $"i{_ids++ % 10}");
            }

            if (_random.Next(5) == 0)
            {
                element.SetAttribute("data-x", "1");
            }

            return element;
        }

        private string RandomRules()
        {
            var css = new StringBuilder();
            for (var i = 0; i < 40; i++)
            {
                var parts = _random.Next(1, 4);
                for (var p = 0; p < parts; p++)
                {
                    if (p > 0)
                    {
                        css.Append(Combinators[_random.Next(Combinators.Length)]);
                    }

                    if (_random.Next(3) == 0)
                    {
                        css.Append(Tags[_random.Next(Tags.Length)]);
                    }

                    css.Append(_simples[_random.Next(_simples.Length)]);
                }

                css.Append(" { ").Append(Declarations[_random.Next(Declarations.Length)]).Append(" }\n");
            }

            return css.ToString();
        }

        private static string Name(Node? node) => node switch
        {
            Element element => $"{element.LocalName}#{element.Id}.{element.GetAttribute("class")}",
            null => "none",
            _ => node.NodeName,
        };

        // The first property or custom property whose value differs, or null.
        private static string? Difference(ComputedStyle actual, ComputedStyle expected)
        {
            foreach (var property in PropertyRegistry.All)
            {
                var name = PropertyRegistry.Name(property);
                if (actual.GetPropertyValue(name) != expected.GetPropertyValue(name))
                {
                    return $"{name}: {actual.GetPropertyValue(name)} instead of {expected.GetPropertyValue(name)}";
                }
            }

            if (!actual.ValuesEqual(expected))
            {
                return "a property value that serializes the same";
            }

            var names = actual.CustomProperties.Keys.Union(expected.CustomProperties.Keys, StringComparer.Ordinal);
            foreach (var name in names)
            {
                var a = actual.CustomProperties.TryGetValue(name, out var x) ? ComputedStyle.SerializeCustomProperty(x) : "(none)";
                var b = expected.CustomProperties.TryGetValue(name, out var y) ? ComputedStyle.SerializeCustomProperty(y) : "(none)";
                if (a != b)
                {
                    return $"{name}: {a} instead of {b}";
                }
            }

            return null;
        }
    }
}
