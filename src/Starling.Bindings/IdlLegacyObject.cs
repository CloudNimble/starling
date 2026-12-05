// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Runtime;

namespace Starling.Bindings;

// Each generated contract is shared by all wrappers; only its typed receiver and realm vary.
internal sealed class IdlLegacyObject<T> : IdlInterfaces.PlatformObject where T : class
{
    private readonly T _model;
    private readonly Properties _properties;

    private IdlLegacyObject(JsRealm realm, JsObject prototype, T model, Properties properties)
        : base(realm, prototype, model)
    {
        _model = model;
        _properties = properties;
        IsHTMLDDA = properties.IsHTMLDDA;

        // An index hides a prototype property of the same name, and so does a
        // supported name of a [LegacyOverrideBuiltIns] interface. Any other
        // supported name is exposed only when nothing shadows it.
        if (_properties is Indexed || _properties.OverrideBuiltIns)
        {
            DisableInlineCache();
        }
        else
        {
            ExposeOnlyUnshadowedNames();
        }
    }

    internal sealed record Names(Func<T, IEnumerable<string>> Keys, Func<JsRealm, T, string, JsValue> Get, bool Enumerable);
    internal abstract record Properties(Names? Named)
    {
        /// <summary>[LegacyOverrideBuiltIns]: only own properties hide a named property.</summary>
        public bool OverrideBuiltIns { get; init; }

        /// <summary>HTML §2.6.2.1: the wrapper has [[IsHTMLDDA]], as <c>document.all</c> does.</summary>
        public bool IsHTMLDDA { get; init; }

        internal IdlLegacyObject<T> Wrap(JsRealm realm, JsObject prototype, T target) => new(realm, prototype, target, this);
    }

    internal sealed record Indexed(Func<T, int> Length, Func<JsRealm, T, int, JsValue> Get, Names? Names) : Properties(Names)
    {
        /// <summary>The indexed property setter, or null when the interface has none.</summary>
        public Action<JsRealm, T, int, JsValue>? SetIndex { get; init; }
    }

    internal sealed record Mutable(Names Names, Action<JsRealm, T, string, JsValue> Set, Action<T, string> Remove) : Properties(Names);

    private bool Shadowed(string name)
    {
        if (base.HasOwn(name))
        {
            return true;
        }

        if (_properties.OverrideBuiltIns)
        {
            return false;
        }

        for (var proto = GetPrototypeOf(); proto is not null; proto = proto.GetPrototypeOf())
        {
            if (proto.GetOwnPropertyDescriptor(name) is not null)
            {
                return true;
            }
        }

        return false;
    }

    public override PropertyDescriptor? GetOwnPropertyDescriptor(string name)
    {
        if (_properties is Indexed indexed && JsArray.IsArrayIndex(name, out var i))
        {
            if (i <= int.MaxValue && indexed.Get(Realm, _model, (int)i) is { IsNull: false } item)
            {
                return PropertyDescriptor.Data(item, writable: indexed.SetIndex is not null, enumerable: true, configurable: true);
            }
        }
        else if (_properties.Named is { } named && named.Get(Realm, _model, name) is { IsNull: false } value && !Shadowed(name))
        {
            return PropertyDescriptor.Data(value, writable: _properties is Mutable, enumerable: named.Enumerable, configurable: true);
        }

        return base.GetOwnPropertyDescriptor(name);
    }

    public override JsValue Get(string name) => GetOwnPropertyDescriptor(name) is { IsAccessor: false } d ? d.Value : base.Get(name);
    public override bool HasOwn(string name) => GetOwnPropertyDescriptor(name) is not null;

    // A missing index rejects writes too. By contrast, deleting it succeeds.
    private bool? DefineExotic(string name, PropertyDescriptor descriptor, bool isData)
    {
        if (_properties is Indexed indexed && JsArray.IsArrayIndex(name, out var index))
        {
            if (indexed.SetIndex is not { } set || !isData || index > int.MaxValue)
            {
                return false;
            }

            try
            {
                set(Realm, _model, (int)index, descriptor.Value);
            }
            catch (Dom.DomException ex)
            {
                throw DomExceptionBinding.Throw(Realm, ex.Name, ex.Message);
            }
            catch (Dom.WebIdlTypeError ex)
            {
                throw new JsThrow(Realm.NewTypeError(ex.Message));
            }

            return true;
        }

        if (_properties.Named is not { } names || Shadowed(name))
        {
            return null;
        }

        if (_properties is Mutable mutable)
        {
            if (isData)
            {
                mutable.Set(Realm, _model, name, descriptor.Value);
            }

            return isData;
        }

        return names.Get(Realm, _model, name).IsNull ? null : false;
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
        if (_properties is Indexed indexed && JsArray.IsArrayIndex(name, out var index))
        {
            return index >= indexed.Length(_model);
        }

        if (_properties.Named is { } named && !Shadowed(name) && !named.Get(Realm, _model, name).IsNull)
        {
            if (_properties is Mutable mutable)
            {
                mutable.Remove(_model, name);
                return true;
            }

            return false;
        }

        return base.Delete(name);
    }

    public override bool PreventExtensions() => false;
    public override IEnumerable<string> Keys => StringKeys(false);
    public override IEnumerable<string> EnumerableKeys() => StringKeys(true);

    private IEnumerable<string> StringKeys(bool enumerableOnly)
    {
        if (_properties is Indexed indexed)
        {
            var length = indexed.Length(_model);
            for (int i = 0; i < length; i++)
            {
                yield return JsArray.IndexToString((uint)i);
            }
        }

        if (_properties.Named is { } named && (!enumerableOnly || named.Enumerable))
        {
            foreach (var name in named.Keys(_model))
            {
                if (!(_properties is Indexed && JsArray.IsArrayIndex(name, out _)) && !Shadowed(name))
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
