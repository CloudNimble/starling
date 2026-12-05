// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Diagnostics;

namespace Starling.Dom;

/// <summary>HTMLOptionsCollection (HTML §2.7.2.3): the live list of options of a select, which
/// can also add, remove and replace them.</summary>
public sealed class HtmlOptionsCollection : HtmlCollection
{
    private HtmlOptionsCollection(Element select)
        : base(select, () => HtmlFormControls.Options(select)) => Select = select;

    public Element Select { get; }

    /// <summary>The select's collection. One object serves each select.</summary>
    public static HtmlOptionsCollection For(Element select) =>
        select.FormState.OptionsCollection ??= new HtmlOptionsCollection(select);

    public int SelectedIndex
    {
        get => HtmlFormControls.SelectedIndex(Select);
        set => HtmlFormControls.SetSelectedIndex(Select, value);
    }

    /// <summary>The length setter: appends empty options or removes options from the end. A
    /// length above 100,000 changes nothing. A negative length is an unsigned value above 2^31.</summary>
    public void SetLength(int length)
    {
        var options = Items;
        if (length is < 0 or > 100_000)
        {
            return;
        }

        if (length > options.Count)
        {
            var document = Select.OwnerDocument;
            for (var i = options.Count; i < length; i++)
            {
                Select.AppendChild(document?.CreateElement("option") ?? new Element("option"));
            }
        }
        else
        {
            for (var i = options.Count - 1; i >= length; i--)
            {
                options[i].RemoveFromParent();
            }
        }
    }

    /// <summary>The indexed setter. A null option removes the option at the index; an index past
    /// the end pads with empty options first.</summary>
    public void SetOption(int index, Element? option)
    {
        if (option is null)
        {
            Remove(index);
            return;
        }

        var options = Items;
        var padding = index - options.Count;
        if (padding >= 0)
        {
            var document = Select.OwnerDocument;
            for (var i = 0; i < padding; i++)
            {
                Select.AppendChild(document?.CreateElement("option") ?? new Element("option"));
            }

            Select.PreAppend(option);
            return;
        }

        var current = options[index];
        current.ParentNode?.ReplaceChild(option, current);
    }

    /// <summary>add(element, before). The before argument is an element, an index into the
    /// options, or neither to append.</summary>
    /// <exception cref="DomException">HierarchyRequestError when the element is an ancestor of the
    /// select; NotFoundError when the before element is not a descendant of the select.</exception>
    public void Add(Element element, Element? beforeElement, int? beforeIndex)
    {
        for (Node? ancestor = Select; ancestor is not null; ancestor = ancestor.ParentNode)
        {
            if (ReferenceEquals(ancestor, element))
            {
                throw DomException.Create("HierarchyRequestError", "The new element is an ancestor of the select.");
            }
        }

        if (beforeElement is not null && !Select.Contains(beforeElement))
        {
            throw DomException.Create("NotFoundError", "The before element is not a descendant of the select.");
        }

        if (ReferenceEquals(element, beforeElement))
        {
            return;
        }

        Node? reference = beforeElement ?? (beforeIndex is { } index ? Item(index) : null);
        var parent = reference?.ParentNode ?? Select;
        parent.PreInsert(element, reference);
    }

    /// <summary>remove(index): removes the option at the index, if any.</summary>
    public void Remove(int index)
    {
        if (Item(index) is { } option)
        {
            option.RemoveFromParent();
        }
    }
}

/// <summary>HTMLFormControlsCollection (HTML §2.7.2.2): the live list of a form's listed
/// elements, whose named lookup returns a RadioNodeList for a shared name.</summary>
public sealed class HtmlFormControlsCollection : HtmlCollection
{
    private readonly Dictionary<string, RadioNodeList> _radioLists = new(StringComparer.Ordinal);
    private readonly ControlsSnapshot _snapshot;

    private HtmlFormControlsCollection(ControlsSnapshot snapshot)
        : base(() => snapshot.Elements) => _snapshot = snapshot;

    public static HtmlFormControlsCollection For(Element form) =>
        form.FormState.ControlsCollection ??= new HtmlFormControlsCollection(new ControlsSnapshot(form));

    /// <summary>The element with the ID or name, a RadioNodeList when several match, or null.
    /// The cost is one dictionary lookup while the document is unchanged.</summary>
    public object? NamedControl(string name)
    {
        if (name.Length == 0 || !_snapshot.MatchCounts.TryGetValue(name, out var match))
        {
            return null;
        }

        return match.Count > 1 ? RadioList(name) : match.First;
    }

    private RadioNodeList RadioList(string name)
    {
        if (!_radioLists.TryGetValue(name, out var list))
        {
            list = new RadioNodeList(() => Items.Where(e => Matches(e, name)).ToList<Node>());
            _radioLists.Add(name, list);
        }

        return list;
    }

    internal static bool Matches(Element element, string name) =>
        element.Id == name || element.GetAttribute("name") == name;

    // The form's listed elements and the names they answer to, rebuilt only when the owner
    // document's mutation version moves. Every tree and attribute change moves it.
    private sealed class ControlsSnapshot(Element form)
    {
        private Document? _document;
        private int _version = -1;
        private IReadOnlyList<Element> _elements = [];
        private Dictionary<string, (Element First, int Count)> _matchCounts = new(StringComparer.Ordinal);

        public IReadOnlyList<Element> Elements
        {
            get
            {
                Refresh();
                return _elements;
            }
        }

        public Dictionary<string, (Element First, int Count)> MatchCounts
        {
            get
            {
                Refresh();
                return _matchCounts;
            }
        }

        private void Refresh()
        {
            var document = form.OwnerDocument;
            if (document is not null && ReferenceEquals(document, _document) && document.MutationVersion == _version)
            {
                return;
            }

            StarlingTelemetry.Counter("dom.form_controls.snapshot", 1);
            _elements = HtmlFormControls.FormElements(form);
            _matchCounts = new(StringComparer.Ordinal);
            foreach (var element in _elements)
            {
                var id = element.Id;
                var name = element.GetAttribute("name");
                Count(id);
                if (name != id)
                {
                    Count(name);
                }

                void Count(string? key)
                {
                    if (string.IsNullOrEmpty(key))
                    {
                        return;
                    }

                    _matchCounts[key] = _matchCounts.TryGetValue(key, out var match)
                        ? (match.First, match.Count + 1)
                        : (element, 1);
                }
            }

            _document = document;
            _version = document?.MutationVersion ?? -1;
        }
    }
}

/// <summary>RadioNodeList (HTML §2.7.2.2): a live list of form controls that share a name, with
/// the value of its checked radio button.</summary>
public sealed class RadioNodeList(Func<IReadOnlyList<Node>> source) : DomNodeList(source)
{
    /// <summary>The value of the first checked radio button, or the empty string. Setting it
    /// checks the first radio button with that value.</summary>
    public string Value
    {
        get
        {
            foreach (var node in Items)
            {
                if (node is Element element && IsRadio(element) && HtmlFormControls.Checked(element))
                {
                    return HtmlFormControls.Value(element);
                }
            }

            return "";
        }

        set
        {
            foreach (var node in Items)
            {
                if (node is Element element && IsRadio(element) && HtmlFormControls.Value(element) == value)
                {
                    HtmlFormControls.SetChecked(element, true);
                    return;
                }
            }
        }
    }

    private static bool IsRadio(Element element) =>
        element.LocalName == "input" && HtmlFormControls.InputType(element) == "radio";
}
