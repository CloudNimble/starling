// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Runtime;

namespace Starling.Bindings;

// Each generated contract is shared by all wrappers; only its typed receiver and realm vary.
internal sealed class IdlLegacyObject<T>(JsRealm realm, JsObject prototype, T model, IdlLegacyObject<T>.Properties properties)
    : IdlInterfaces.PlatformObject(realm, prototype, model) where T : class
{
    internal sealed record Names(Func<T, IEnumerable<string>> Keys, Func<JsRealm, T, string, JsValue> Get, bool Enumerable);
    internal abstract record Properties(Names? Named)
    {
        /// <summary>[LegacyOverrideBuiltIns]: only own properties hide a named property.</summary>
        public bool OverrideBuiltIns { get; init; }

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

        if (properties.OverrideBuiltIns)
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
        if (properties is Indexed indexed && JsArray.IsArrayIndex(name, out var i))
        {
            if (i <= int.MaxValue && indexed.Get(Realm, model, (int)i) is { IsNull: false } item)
            {
                return PropertyDescriptor.Data(item, writable: indexed.SetIndex is not null, enumerable: true, configurable: true);
            }
        }
        else if (properties.Named is { } named && named.Get(Realm, model, name) is { IsNull: false } value && !Shadowed(name))
        {
            return PropertyDescriptor.Data(value, writable: properties is Mutable, enumerable: named.Enumerable, configurable: true);
        }

        return base.GetOwnPropertyDescriptor(name);
    }

    public override JsValue Get(string name) => GetOwnPropertyDescriptor(name) is { IsAccessor: false } d ? d.Value : base.Get(name);
    public override bool HasOwn(string name) => GetOwnPropertyDescriptor(name) is not null;

    // A missing index rejects writes too. By contrast, deleting it succeeds.
    private bool? DefineExotic(string name, PropertyDescriptor descriptor, bool isData)
    {
        if (properties is Indexed indexed && JsArray.IsArrayIndex(name, out var index))
        {
            if (indexed.SetIndex is not { } set || !isData || index > int.MaxValue)
            {
                return false;
            }

            try
            {
                set(Realm, model, (int)index, descriptor.Value);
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

        if (properties.Named is not { } names || Shadowed(name))
        {
            return null;
        }

        if (properties is Mutable mutable)
        {
            if (isData)
            {
                mutable.Set(Realm, model, name, descriptor.Value);
            }

            return isData;
        }

        return names.Get(Realm, model, name).IsNull ? null : false;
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
        if (properties is Indexed indexed && JsArray.IsArrayIndex(name, out var index))
        {
            return index >= indexed.Length(model);
        }

        if (properties.Named is { } named && !Shadowed(name) && !named.Get(Realm, model, name).IsNull)
        {
            if (properties is Mutable mutable)
            {
                mutable.Remove(model, name);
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
        if (properties is Indexed indexed)
        {
            var length = indexed.Length(model);
            for (int i = 0; i < length; i++)
            {
                yield return JsArray.IndexToString((uint)i);
            }
        }

        if (properties.Named is { } named && (!enumerableOnly || named.Enumerable))
        {
            foreach (var name in named.Keys(model))
            {
                if (!(properties is Indexed && JsArray.IsArrayIndex(name, out _)) && !Shadowed(name))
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
