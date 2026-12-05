// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

// The generator cannot emit interfaces that inherit an exotic collection, an indexed setter or
// [LegacyOverrideBuiltIns], so these interfaces are installed here.
internal static class FormCollectionBindings
{
    private static readonly IdlLegacyObject<HtmlOptionsCollection>.Indexed OptionsProperties = new(
        self => self.Length,
        (realm, self, index) => IdlMarshal.Wrap(realm, self.Item(index)),
        new(self => self.SupportedNames, (realm, self, key) => IdlMarshal.Wrap(realm, self.NamedItem(key)), Enumerable: false))
    {
        SetIndex = (realm, self, index, value) =>
            Translate(realm, () => self.SetOption(index, OptionArgument(realm, value))),
    };

    private static readonly IdlLegacyObject<HtmlFormControlsCollection>.Indexed ControlsProperties = new(
        self => self.Length,
        (realm, self, index) => IdlMarshal.Wrap(realm, self.Item(index)),
        new(self => self.SupportedNames, (realm, self, key) => WrapNamedControl(realm, self.NamedControl(key)), Enumerable: false));

    private static readonly IdlLegacyObject<DomStringMap>.Mutable DatasetProperties = new(
        new(self => self.Names, (_, self, key) => IdlMarshal.WrapString(self.Get(key)), Enumerable: true),
        (realm, self, key, value) => Translate(realm, () => self.Set(key, IdlMarshal.ToDomString(realm, value))),
        (self, key) => self.Remove(key))
    {
        OverrideBuiltIns = true,
    };

    private static readonly ConditionalWeakTable<JsRealm, ConditionalWeakTable<Element, Dictionary<string, JsObject>>> SameObjectLists = [];

    internal static void Install(JsRealm realm)
    {
        NodeBindings.HtmlCollectionPrototype(realm);
        NodeBindings.NodeListPrototype(realm);

        IdlInterfaces.RegisterWrapper<HtmlOptionsCollection>(realm, (proto, self) => OptionsProperties.Wrap(realm, proto, self));
        IdlInterfaces.RegisterWrapper<HtmlFormControlsCollection>(realm, (proto, self) => ControlsProperties.Wrap(realm, proto, self));
        IdlInterfaces.RegisterWrapper<RadioNodeList>(realm, (proto, self) => CollectionsBindings.NodeListProperties.Wrap(realm, proto, self));
        IdlInterfaces.RegisterWrapper<DomStringMap>(realm, (proto, self) => DatasetProperties.Wrap(realm, proto, self));

        InstallOptionsCollection(realm);
        InstallFormControlsCollection(realm);
        InstallRadioNodeList(realm);
        IdlInterfaces.Define<DomStringMap>(realm, "DOMStringMap", null);
        if (realm.HtmlInterfacePrototypesByTag?.TryGetValue("option", out var optionPrototype) == true)
        {
            InstallOptionFactory(realm, optionPrototype);
        }
    }

    // HTML §4.10.10: Option(text, value, defaultSelected, selected) is a legacy factory function
    // of HTMLOptionElement, so its prototype property is HTMLOptionElement.prototype.
    private static void InstallOptionFactory(JsRealm realm, JsObject optionPrototype)
    {
        var factory = new JsNativeFunction(realm, "Option", 0, (newTarget, args) =>
        {
            IdlInterfaces.RequireNew(realm, newTarget, "Option");
            var text = args.Length > 0 && !args[0].IsUndefined ? IdlMarshal.ToDomString(realm, args[0]) : "";
            string? value = args.Length > 1 && !args[1].IsUndefined ? IdlMarshal.ToDomString(realm, args[1]) : null;
            var defaultSelected = args.Length > 2 && JsValue.ToBoolean(args[2]);
            var selected = args.Length > 3 && JsValue.ToBoolean(args[3]);
            var option = HtmlFormControls.CreateOption(WindowBinding.AssociatedDocument(realm), text, value, defaultSelected, selected);
            var wrapper = DomWrappers.Wrap(realm, option);
            wrapper.SetPrototypeOf(IdlInterfaces.NewTargetPrototype(realm, newTarget, "HTMLOptionElement", optionPrototype));
            return JsValue.Object(wrapper);
        }, isConstructor: true);
        factory.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(optionPrototype), writable: false, enumerable: false, configurable: false));
        realm.GlobalObject.DefineOwnProperty("Option",
            PropertyDescriptor.Data(JsValue.Object(factory), writable: true, enumerable: false, configurable: true));
    }

    private static void InstallOptionsCollection(JsRealm realm)
    {
        var prototype = IdlInterfaces.Define<HtmlOptionsCollection>(realm, "HTMLOptionsCollection", "HTMLCollection");
        IdlInterfaces.Accessor(realm, prototype, "length",
            thisValue => JsValue.Number(Options(realm, thisValue, "length").Length),
            (thisValue, value) => Options(realm, thisValue, "length").SetLength(IdlMarshal.ToUnsignedLong(realm, value)));
        IdlInterfaces.Accessor(realm, prototype, "selectedIndex",
            thisValue => JsValue.Number(Options(realm, thisValue, "selectedIndex").SelectedIndex),
            (thisValue, value) => Options(realm, thisValue, "selectedIndex").SelectedIndex = AbstractOperations.ToInt32(realm, value));
        IdlInterfaces.Operation(realm, prototype, "add", 1, (thisValue, args) =>
        {
            var self = Options(realm, thisValue, "add");
            Add(realm, self, args);
            return JsValue.Undefined;
        });
        IdlInterfaces.Operation(realm, prototype, "remove", 1, (thisValue, args) =>
        {
            var self = Options(realm, thisValue, "remove");
            IdlMarshal.RequireArguments(realm, args, 1, "HTMLOptionsCollection", "remove");
            self.Remove(AbstractOperations.ToInt32(realm, args[0]));
            return JsValue.Undefined;
        });
    }

    private static void InstallFormControlsCollection(JsRealm realm)
    {
        var prototype = IdlInterfaces.Define<HtmlFormControlsCollection>(realm, "HTMLFormControlsCollection", "HTMLCollection");
        IdlInterfaces.Operation(realm, prototype, "namedItem", 1, (thisValue, args) =>
        {
            var self = IdlMarshal.Receiver<HtmlFormControlsCollection>(realm, thisValue, "HTMLFormControlsCollection", "namedItem");
            IdlMarshal.RequireArguments(realm, args, 1, "HTMLFormControlsCollection", "namedItem");
            return WrapNamedControl(realm, self.NamedControl(IdlMarshal.ToDomString(realm, args[0])));
        });
    }

    private static void InstallRadioNodeList(JsRealm realm)
    {
        var prototype = IdlInterfaces.Define<RadioNodeList>(realm, "RadioNodeList", "NodeList");
        IdlInterfaces.Accessor(realm, prototype, "value",
            thisValue => JsValue.String(IdlMarshal.Receiver<RadioNodeList>(realm, thisValue, "RadioNodeList", "value").Value),
            (thisValue, value) => IdlMarshal.Receiver<RadioNodeList>(realm, thisValue, "RadioNodeList", "value").Value = IdlMarshal.ToDomString(realm, value));
    }

    private static HtmlOptionsCollection Options(JsRealm realm, JsValue thisValue, string member) =>
        IdlMarshal.Receiver<HtmlOptionsCollection>(realm, thisValue, "HTMLOptionsCollection", member);

    /// <summary>add(element, before) of HTMLSelectElement and HTMLOptionsCollection. The element
    /// is an HTMLOptionElement or HTMLOptGroupElement. Before is an HTMLElement, a long or null.</summary>
    internal static void Add(JsRealm realm, HtmlOptionsCollection options, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 1, null, "add");
        var element = IdlMarshal.ToInterface<Element>(realm, args[0], "HTMLOptionElement or HTMLOptGroupElement");
        if (!ElementInterfaces.Implements(element, "HTMLOptionElement") && !ElementInterfaces.Implements(element, "HTMLOptGroupElement"))
        {
            throw new JsThrow(realm.NewTypeError("The element is not an HTMLOptionElement or HTMLOptGroupElement."));
        }

        var before = IdlMarshal.Argument(args, 1);
        Element? beforeElement = null;
        int? beforeIndex = null;
        if (!before.IsNullish)
        {
            if (DomWrappers.UnwrapElement(before) is { } candidate && ElementInterfaces.Implements(candidate, "HTMLElement"))
            {
                beforeElement = candidate;
            }
            else
            {
                beforeIndex = AbstractOperations.ToInt32(realm, before);
            }
        }

        Translate(realm, () => options.Add(element, beforeElement, beforeIndex));
    }

    private static Element? OptionArgument(JsRealm realm, JsValue value)
    {
        if (value.IsNullish)
        {
            return null;
        }

        return DomWrappers.UnwrapElement(value) is { } option && ElementInterfaces.Implements(option, "HTMLOptionElement")
            ? option
            : throw new JsThrow(realm.NewTypeError("The value is not of type 'HTMLOptionElement'."));
    }

    private static JsValue WrapNamedControl(JsRealm realm, object? control) => control switch
    {
        Element element => IdlMarshal.Wrap(realm, element),
        RadioNodeList list => IdlInterfaces.Wrap(realm, list),
        _ => JsValue.Null,
    };

    /// <summary>The [SameObject] list of an element attribute: one wrapper per element, member
    /// and realm.</summary>
    internal static JsValue SameObject(JsRealm realm, Element element, string member, Func<JsValue> create)
    {
        var lists = SameObjectLists.GetValue(realm, _ => []).GetValue(element, _ => new(StringComparer.Ordinal));
        if (!lists.TryGetValue(member, out var list))
        {
            list = create().AsObject;
            lists.Add(member, list);
        }

        return JsValue.Object(list);
    }

    internal static void Translate(JsRealm realm, Action action)
    {
        try
        {
            action();
        }
        catch (DomException ex)
        {
            throw IdlMarshal.Translate(realm, ex);
        }
    }
}

/// <summary>The wrapper of an HTML form or select element, which carries the element's indexed
/// and named properties (HTML §4.10.3, §4.10.7).</summary>
internal sealed class JsFormElementWrapper : JsObject
{
    private readonly Element _element;
    private readonly JsRealm _realm;

    public JsFormElementWrapper(JsObject prototype, Element element, JsRealm realm) : base(prototype)
    {
        _element = element;
        _realm = realm;

        // An index or a control name hides a prototype property of the same name.
        DisableInlineCache();
    }

    private bool IsSelect => _element.LocalName == "select";

    private JsValue IndexedItem(uint index) =>
        index > int.MaxValue
            ? JsValue.Null
            : IdlMarshal.Wrap(_realm, IsSelect
                ? HtmlOptionsCollection.For(_element).Item((int)index)
                : HtmlFormControlsCollection.For(_element).Item((int)index));

    private int Length => IsSelect ? HtmlOptionsCollection.For(_element).Length : HtmlFormControlsCollection.For(_element).Length;

    // HTMLFormElement is [LegacyOverrideBuiltIns], so only own properties hide its named properties.
    private JsValue NamedItem(string name) =>
        IsSelect || base.HasOwn(name)
            ? JsValue.Null
            : HtmlFormControlsCollection.For(_element).NamedControl(name) switch
            {
                Element control => IdlMarshal.Wrap(_realm, control),
                RadioNodeList list => IdlInterfaces.Wrap(_realm, list),
                _ => JsValue.Null,
            };

    public override PropertyDescriptor? GetOwnPropertyDescriptor(string name)
    {
        if (JsArray.IsArrayIndex(name, out var index))
        {
            return IndexedItem(index) is { IsNull: false } item
                ? PropertyDescriptor.Data(item, writable: IsSelect, enumerable: true, configurable: true)
                : base.GetOwnPropertyDescriptor(name);
        }

        return NamedItem(name) is { IsNull: false } value
            ? PropertyDescriptor.Data(value, writable: false, enumerable: false, configurable: true)
            : base.GetOwnPropertyDescriptor(name);
    }

    public override JsValue Get(string name) => GetOwnPropertyDescriptor(name) is { IsAccessor: false } d ? d.Value : base.Get(name);

    public override bool HasOwn(string name) => GetOwnPropertyDescriptor(name) is not null;

    private bool? DefineExotic(string name, PropertyDescriptor descriptor, bool isData)
    {
        if (JsArray.IsArrayIndex(name, out var index))
        {
            if (!IsSelect || !isData || index > int.MaxValue)
            {
                return false;
            }

            var options = HtmlOptionsCollection.For(_element);
            FormCollectionBindings.Translate(_realm, () => options.SetOption((int)index, OptionValue(descriptor.Value)));
            return true;
        }

        return NamedItem(name).IsNull ? null : false;
    }

    private Element? OptionValue(JsValue value)
    {
        if (value.IsNullish)
        {
            return null;
        }

        return DomWrappers.UnwrapElement(value) is { } option && ElementInterfaces.Implements(option, "HTMLOptionElement")
            ? option
            : throw new JsThrow(_realm.NewTypeError("The value is not of type 'HTMLOptionElement'."));
    }

    public override bool DefineOwnProperty(string name, PropertyDescriptor desc) =>
        DefineExotic(name, desc, !desc.IsAccessor) ?? base.DefineOwnProperty(name, desc);

    protected override bool DefineOwnPropertyPartial(JsPropertyKey key, PropertyDescriptor desc, DescriptorFields present) =>
        (key.IsString ? DefineExotic(key.AsString, desc, present.HasValue || present.HasWritable) : null)
        ?? base.DefineOwnPropertyPartial(key, desc, present);

    public override void Set(string name, JsValue value)
    {
        if (DefineExotic(name, PropertyDescriptor.Data(value), true) is null)
        {
            base.Set(name, value);
        }
    }

    public override bool Delete(string name)
    {
        if (JsArray.IsArrayIndex(name, out var index))
        {
            return index >= Length;
        }

        return NamedItem(name).IsNull && base.Delete(name);
    }

    public override IEnumerable<string> Keys => StringKeys(false);

    public override IEnumerable<string> EnumerableKeys() => StringKeys(true);

    private IEnumerable<string> StringKeys(bool enumerableOnly)
    {
        var length = Length;
        for (var i = 0; i < length; i++)
        {
            yield return JsArray.IndexToString((uint)i);
        }

        if (!enumerableOnly && !IsSelect)
        {
            foreach (var name in HtmlFormControlsCollection.For(_element).SupportedNames)
            {
                if (!JsArray.IsArrayIndex(name, out _) && !base.HasOwn(name))
                {
                    yield return name;
                }
            }
        }

        foreach (var name in enumerableOnly ? base.EnumerableKeys() : base.Keys)
        {
            yield return name;
        }
    }
}
