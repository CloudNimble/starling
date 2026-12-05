// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Js.Bytecode;

namespace Starling.Js.Runtime;

public sealed partial class JsVm
{
    /// <summary>The <see cref="Opcode.LoadGlobalChecked"/> read of the free
    /// identifier at <paramref name="nameIndex"/> in the frame's constant pool.
    /// Throws a ReferenceError for an unresolvable name unless the realm reads
    /// it leniently, and for a global lexical binding in its TDZ.</summary>
    internal JsValue LoadGlobalChecked(CallFrame frame, int nameIndex)
    {
        if (frame.FrameVarStore is null && TryReadCachedGlobal(frame.Chunk, nameIndex, out var value))
        {
            return value;
        }

        return LoadGlobalSlow(frame, nameIndex, throwIfUnresolvable: true);
    }

    /// <summary>The <see cref="Opcode.LoadGlobal"/> read (the operand of
    /// <c>typeof</c>): like <see cref="LoadGlobalChecked"/>, but an
    /// unresolvable name reads as undefined.</summary>
    internal JsValue LoadGlobalUnchecked(CallFrame frame, int nameIndex)
    {
        if (frame.FrameVarStore is null && TryReadCachedGlobal(frame.Chunk, nameIndex, out var value))
        {
            return value;
        }

        return LoadGlobalSlow(frame, nameIndex, throwIfUnresolvable: false);
    }

    /// <summary>The <see cref="Opcode.StoreGlobal"/> write of
    /// <paramref name="value"/> to the free identifier at
    /// <paramref name="nameIndex"/>. Throws what PutValue throws: a TypeError
    /// for a const or a rejected strict write, a ReferenceError for a TDZ
    /// binding or a strict write to an unresolvable name.</summary>
    internal void StoreGlobal(CallFrame frame, int nameIndex, JsValue value)
    {
        if (frame.FrameVarStore is null && TryWriteCachedGlobal(frame.Chunk, nameIndex, value))
        {
            return;
        }

        StoreGlobalSlow(frame, nameIndex, value);
    }

    /// <summary>Whether the global environment of this VM's realm has a
    /// binding for the name at <paramref name="nameIndex"/>: §9.1.1.4.1
    /// HasBinding, which checks the declarative record before the global
    /// object.</summary>
    private bool GlobalEnvironmentHasBinding(CallFrame frame, int nameIndex)
    {
        if (TryGetValidGlobalCache(frame.Chunk, nameIndex) is not null)
        {
            return true;
        }

        var name = (string)frame.Constants[nameIndex]!;
        var realm = _runtime.Realm;
        return realm.GlobalLexicals.ContainsKey(name) || realm.GlobalObject.Has(name);
    }

    /// <summary>Reads a global binding through the chunk's cache, calling the
    /// getter of an accessor. False when the cache has no valid entry for the
    /// name or the binding is in its TDZ, which the slow path reports.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryReadCachedGlobal(Chunk chunk, int nameIndex, out JsValue value)
    {
        var caches = chunk.GlobalBindingCaches;
        if (caches is not null)
        {
            var realm = _runtime.Realm;
            var cache = caches[nameIndex];
            if (cache is GlobalPropertyCache property)
            {
                if (ReferenceEquals(property.Realm, realm)
                    && property.Layout == property.Properties.Layout
                    && property.LexicalCount == realm.GlobalLexicals.Count)
                {
                    ref var entry = ref property.Properties.EntryAt(property.Index);
                    if ((entry.Flags & PropertyMap.Live) != 0)
                    {
                        _lastLoadName = property.Name;
                        value = (entry.Flags & PropertyDescriptor.AccessorFlag) == 0
                            ? entry.Value
                            : CallGlobalGetter(realm, entry.Getter);
                        return true;
                    }
                }
            }
            else if (cache is GlobalLexicalCache lexical)
            {
                if (ReferenceEquals(lexical.Realm, realm) && lexical.Binding.Initialized)
                {
                    _lastLoadName = lexical.Name;
                    value = lexical.Binding.Value;
                    return true;
                }
            }
            else if (cache is GlobalHeldCache held && ReferenceEquals(held.Realm, realm))
            {
                _lastLoadName = held.Name;
                if (!held.Held.TryGet(out value))
                {
                    value = CallGlobalGetter(realm, held.Getter);
                }

                return true;
            }
        }

        value = default;
        return false;
    }

    /// <summary>Writes a global binding through the chunk's cache, calling the
    /// setter of an accessor. False when the cache has no valid entry for the
    /// name or the write is rejected (TDZ, const, non-writable, no setter),
    /// which the slow path reports.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryWriteCachedGlobal(Chunk chunk, int nameIndex, JsValue value)
    {
        var caches = chunk.GlobalBindingCaches;
        if (caches is not null)
        {
            var realm = _runtime.Realm;
            var cache = caches[nameIndex];
            if (cache is GlobalPropertyCache property)
            {
                if (ReferenceEquals(property.Realm, realm)
                    && property.Layout == property.Properties.Layout
                    && property.LexicalCount == realm.GlobalLexicals.Count)
                {
                    ref var entry = ref property.Properties.EntryAt(property.Index);
                    var flags = entry.Flags;
                    const byte writableData = PropertyMap.Live | PropertyDescriptor.WritableFlag;
                    if ((flags & (writableData | PropertyDescriptor.AccessorFlag)) == writableData)
                    {
                        entry.Value = value;
                        return true;
                    }

                    const byte accessor = PropertyMap.Live | PropertyDescriptor.AccessorFlag;
                    if ((flags & accessor) == accessor && entry.Setter is { } setter)
                    {
                        CallGlobalSetter(realm, setter, value);
                        return true;
                    }
                }
            }
            else if (cache is GlobalLexicalCache lexical)
            {
                if (ReferenceEquals(lexical.Realm, realm) && lexical.Binding.Initialized && lexical.Binding.Mutable)
                {
                    lexical.Binding.Value = value;
                    return true;
                }
            }
            else if (cache is GlobalHeldCache held && ReferenceEquals(held.Realm, realm) && held.Setter is { } setter)
            {
                CallGlobalSetter(realm, setter, value);
                return true;
            }
        }

        return false;
    }

    // §10.1.8.1 OrdinaryGet and §10.1.9.2 OrdinarySetWithOwnDescriptor for an
    // own accessor, with the global object as the receiver.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private JsValue CallGlobalGetter(JsRealm realm, JsObject? getter) => getter switch
    {
        null => JsValue.Undefined,
        JsNativeFunction { Result: { } result } when result.TryGet(out var held) => held,
        _ => AbstractOperations.Call(this, JsValue.Object(getter), JsValue.Object(realm.GlobalObject), Array.Empty<JsValue>()),
    };

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CallGlobalSetter(JsRealm realm, JsObject setter, JsValue value)
        => AbstractOperations.Call(this, JsValue.Object(setter), JsValue.Object(realm.GlobalObject), [value]);

    /// <summary>The chunk's cache entry for the name when it still describes
    /// a binding of this VM's realm, else null.</summary>
    private GlobalBindingCache? TryGetValidGlobalCache(Chunk chunk, int nameIndex)
    {
        if (chunk.GlobalBindingCaches is not { } caches)
        {
            return null;
        }

        var realm = _runtime.Realm;
        return caches[nameIndex] switch
        {
            GlobalPropertyCache property when ReferenceEquals(property.Realm, realm)
                && property.Layout == property.Properties.Layout
                && property.LexicalCount == realm.GlobalLexicals.Count
                && (property.Properties.EntryAt(property.Index).Flags & PropertyMap.Live) != 0 => property,
            GlobalLexicalCache lexical when ReferenceEquals(lexical.Realm, realm) => lexical,
            GlobalHeldCache held when ReferenceEquals(held.Realm, realm) => held,
            _ => null,
        };
    }

    /// <summary>A named read of a property of the realm's global object, such
    /// as <c>window.document</c>. An own property answers through the same cache
    /// entry as a free identifier of that name. A global lexical binding does
    /// not take part, so a name that has one is read without the cache.</summary>
    private JsValue LoadGlobalObjectProperty(Chunk chunk, int nameIndex, string name)
    {
        var realm = _runtime.Realm;
        var cache = chunk.GlobalBindingCaches?[nameIndex];
        if (cache is GlobalHeldCache held && ReferenceEquals(held.Realm, realm))
        {
            return held.Held.TryGet(out var heldValue) ? heldValue : CallGlobalGetter(realm, held.Getter);
        }

        if (cache is GlobalPropertyCache property
            && ReferenceEquals(property.Realm, realm)
            && property.Layout == property.Properties.Layout
            && property.LexicalCount == realm.GlobalLexicals.Count)
        {
            ref var entry = ref property.Properties.EntryAt(property.Index);
            if ((entry.Flags & PropertyMap.Live) != 0)
            {
                return (entry.Flags & PropertyDescriptor.AccessorFlag) == 0
                    ? entry.Value
                    : CallGlobalGetter(realm, entry.Getter);
            }
        }

        var global = realm.GlobalObject;
        var value = AbstractOperations.Get(this, global, name);
        if (realm.GlobalLexicals.Count == 0 || !realm.GlobalLexicals.ContainsKey(name))
        {
            CacheGlobalProperty(chunk, nameIndex, realm, name);
        }

        return value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private JsValue LoadGlobalSlow(CallFrame frame, int nameIndex, bool throwIfUnresolvable)
    {
        var name = (string)frame.Constants[nameIndex]!;
        _lastLoadName = name;
        // wp:M3-73 — a free identifier resolves through this frame's
        // eval-introduced var store (a var/function a direct eval injected)
        // before the global environment (spec order: local -> upvalue ->
        // var-env -> global).
        if (frame.FrameVarStore is not null && frame.FrameVarStore.TryGet(name, out var evalVar))
        {
            return evalVar.Value;
        }

        if (TryReadCachedGlobal(frame.Chunk, nameIndex, out var cached))
        {
            return cached;
        }

        // §9.1.1.4.1 — the global [[DeclarativeRecord]] shadows the global
        // object. A hit that is still in its TDZ throws even for the unchecked
        // load (typeof of an uninitialized lexical is a ReferenceError).
        var realm = _runtime.Realm;
        if (realm.GlobalLexicals.Count != 0 && realm.GlobalLexicals.TryGetValue(name, out var lexical))
        {
            CacheGlobalLexical(frame.Chunk, nameIndex, realm, name, lexical);
            if (!lexical.Initialized)
            {
                throw new JsThrow(realm.NewReferenceError("Cannot access '" + name + "' before initialization"));
            }

            return lexical.Value;
        }

        // §6.2.5.5 GetValue — an unresolvable Reference throws a
        // ReferenceError. An embedder (the browser, for host globals it has
        // not implemented) can make the read yield undefined instead through
        // ThrowOnUnresolvedGlobalRead or LenientGlobalNames.
        var globalObj = realm.GlobalObject;
        if (ValidInheritedCache(frame.Chunk, nameIndex, realm) is { } inherited)
        {
            if (inherited.Holder is null)
            {
                return Unresolvable(realm, name, throwIfUnresolvable);
            }

            if (inherited.Holder.GetOwnPropertyDescriptor(name) is { } found)
            {
                return found.IsAccessor ? CallGlobalGetter(realm, found.Getter) : found.Value;
            }
        }

        if (throwIfUnresolvable && !globalObj.Has(name))
        {
            CacheInheritedGlobal(frame.Chunk, nameIndex, realm, name);
            return Unresolvable(realm, name, throwIfUnresolvable);
        }

        // gap:opcode-fast-path-bypasses-accessors — route through
        // AbstractOperations.Get so an accessor on the global object (e.g.
        // `location`) invokes its getter.
        var value = AbstractOperations.Get(this, globalObj, name, JsValue.Object(globalObj));
        CacheGlobalProperty(frame.Chunk, nameIndex, realm, name);
        CacheInheritedGlobal(frame.Chunk, nameIndex, realm, name);
        return value;
    }

    private static JsValue Unresolvable(JsRealm realm, string name, bool throwIfUnresolvable)
    {
        if (throwIfUnresolvable && realm.ThrowOnUnresolvedGlobalRead && !realm.LenientGlobalNames.Contains(name))
        {
            throw new JsThrow(realm.NewReferenceError(name + " is not defined"));
        }

        return JsValue.Undefined;
    }

    private static GlobalInheritedCache? ValidInheritedCache(Chunk chunk, int nameIndex, JsRealm realm) =>
        chunk.GlobalBindingCaches?[nameIndex] is GlobalInheritedCache inherited
            && ReferenceEquals(inherited.Realm, realm)
            && inherited.Layout == inherited.GlobalProperties.Layout
            && inherited.EntryCount == inherited.GlobalProperties.EntryCount
            && inherited.LexicalCount == realm.GlobalLexicals.Count
            && inherited.ProtoEpoch == Volatile.Read(ref JsObject.ProtoEpoch)
            && ReferenceEquals(inherited.GlobalPrototype, realm.GlobalObject.Prototype)
            && (inherited.Versioned is null || inherited.Versioned.NameAbsenceVersion() == inherited.Version)
            ? inherited
            : null;

    /// <summary>Caches where a name that is not an own property of the global
    /// resolves on its prototype chain. Only ordinary prototypes and at most
    /// one exotic object that promises a <see cref="JsObject.NameAbsenceVersion(string)"/>
    /// qualify; a name that exotic object exposes is not cached.</summary>
    private static void CacheInheritedGlobal(Chunk chunk, int nameIndex, JsRealm realm, string name)
    {
        if (realm.GlobalObject is not JsGlobalObject global
            || global.DictionaryProperties is not { } properties
            || properties.ContainsKey(name))
        {
            return;
        }

        var protoEpoch = Volatile.Read(ref JsObject.ProtoEpoch);
        JsObject? holder = null;
        JsObject? versioned = null;
        long version = 0;
        for (var o = global.GetPrototypeOf(); o is not null; o = o.GetPrototypeOf())
        {
            if (!o.SupportsInlineCache)
            {
                if (versioned is not null || o.NameAbsenceVersion(name) is not { } absent)
                {
                    return;
                }

                versioned = o;
                version = absent;
                continue;
            }

            if (o.HasUnshadowedNames)
            {
                return;
            }

            if (o.GetOwnPropertyDescriptor(name) is not null)
            {
                holder = o;
                break;
            }
        }

        GlobalBindingCachesOf(chunk)[nameIndex] = new GlobalInheritedCache(realm, name, properties, realm.GlobalLexicals.Count, protoEpoch, holder)
        {
            GlobalPrototype = global.Prototype,
            Versioned = versioned,
            Version = version,
        };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void StoreGlobalSlow(CallFrame frame, int nameIndex, JsValue value)
    {
        // wp:M3-73 — a binding a direct eval injected into this frame's
        // variable environment comes before the global environment.
        if (frame.FrameVarStore is { } vars
            && vars.TryGet((string)frame.Constants[nameIndex]!, out var evalVar))
        {
            evalVar.Value = value;
            return;
        }

        StoreGlobalEnvironment(frame, nameIndex, value);
    }

    /// <summary>§9.1.1.4.5 SetMutableBinding on the global Environment Record:
    /// the declarative part first, then the global object.</summary>
    private void StoreGlobalEnvironment(CallFrame frame, int nameIndex, JsValue value)
    {
        if (TryWriteCachedGlobal(frame.Chunk, nameIndex, value))
        {
            return;
        }

        StoreGlobalEnvironmentSlow(frame, nameIndex, value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void StoreGlobalEnvironmentSlow(CallFrame frame, int nameIndex, JsValue value)
    {
        var name = (string)frame.Constants[nameIndex]!;
        // §9.1.1.4 — a global lexical binding shadows the global object for
        // writes too: TDZ before initialization, and a const (immutable)
        // binding always rejects with TypeError (global lexicals are strict).
        var realm = _runtime.Realm;
        if (realm.GlobalLexicals.Count != 0 && realm.GlobalLexicals.TryGetValue(name, out var lex))
        {
            CacheGlobalLexical(frame.Chunk, nameIndex, realm, name, lex);
            if (!lex.Initialized)
            {
                throw new JsThrow(realm.NewReferenceError("Cannot access '" + name + "' before initialization"));
            }

            if (!lex.Mutable)
            {
                throw new JsThrow(realm.NewTypeError("Assignment to constant variable."));
            }

            lex.Value = value;
            return;
        }

        var globalObj = realm.GlobalObject;
        // §9.1.1.2.5 — in strict code, a binding that no longer exists on the
        // global object (or its prototype chain) is a ReferenceError; no
        // implicit global is created.
        if (frame.FrameStrict && !globalObj.Has(name))
        {
            throw new JsThrow(realm.NewReferenceError(name + " is not defined"));
        }

        // §10.1.9 — a strict assignment that the [[Set]] rejects
        // (non-writable prop, accessor without setter) throws TypeError.
        var ok = AbstractOperations.Set(this, globalObj, name, value, JsValue.Object(globalObj));
        if (!ok && frame.FrameStrict)
        {
            throw new JsThrow(realm.NewTypeError("Cannot assign to read-only property '" + name + "'"));
        }

        CacheGlobalProperty(frame.Chunk, nameIndex, realm, name);
    }

    private static void CacheGlobalLexical(Chunk chunk, int nameIndex, JsRealm realm, string name, GlobalLexicalBinding binding)
    {
        var caches = GlobalBindingCachesOf(chunk);
        if (caches[nameIndex] is GlobalLexicalCache current && ReferenceEquals(current.Binding, binding))
        {
            return;
        }

        caches[nameIndex] = new GlobalLexicalCache(realm, name, binding);
    }

    /// <summary>Caches the location of the name's own property on the realm's
    /// global object, unless its stored value is not the property's value.</summary>
    private static void CacheGlobalProperty(Chunk chunk, int nameIndex, JsRealm realm, string name)
    {
        // A deferred intrinsic still stores its placeholder, and only reads
        // through JsGlobalObject materialize it.
        if (realm.GlobalObject is not JsGlobalObject global
            || global.DictionaryProperties is not { } properties
            || global.IsDeferred(name))
        {
            return;
        }

        var index = properties.IndexOf(name);
        if (index < 0)
        {
            return;
        }

        var caches = GlobalBindingCachesOf(chunk);
        if (caches[nameIndex] is GlobalHeldCache cached && ReferenceEquals(cached.Realm, realm))
        {
            return;
        }

        var layout = properties.Layout;
        var lexicalCount = realm.GlobalLexicals.Count;
        // A write the property rejects takes the slow path every time; keep
        // the entry instead of allocating an equal one.
        if (caches[nameIndex] is GlobalPropertyCache current
            && ReferenceEquals(current.Realm, realm)
            && current.Index == index
            && current.Layout == layout
            && current.LexicalCount == lexicalCount)
        {
            return;
        }

        if (global.GetOwnPropertyDescriptor(name) is { IsAccessor: true, Configurable: false, Getter: JsNativeFunction { Result: { } held } getter } descriptor)
        {
            caches[nameIndex] = new GlobalHeldCache(realm, name, getter, descriptor.Setter, held);
            return;
        }

        caches[nameIndex] = new GlobalPropertyCache(realm, name, properties, index, layout, lexicalCount);
    }

    private static GlobalBindingCache?[] GlobalBindingCachesOf(Chunk chunk)
        => chunk.GlobalBindingCaches ??= new GlobalBindingCache?[chunk.Constants.Count];
}
