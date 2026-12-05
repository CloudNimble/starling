// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Runtime;

/// <summary>
/// Where a global-name site of a chunk last resolved, in one realm. Stored in
/// <see cref="Bytecode.Chunk.GlobalBindingCaches"/> at the name's constant
/// index. A chunk can run in several realms, so every hit checks
/// <see cref="Realm"/>. Instances are immutable: a refill replaces the entry.
/// </summary>
internal abstract class GlobalBindingCache(JsRealm realm, string name)
{
    public JsRealm Realm { get; } = realm;

    public string Name { get; } = name;
}

/// <summary>The name resolved to a binding of the realm's global declarative
/// record. Those bindings are never removed or replaced, so the binding stays
/// the resolution for the realm's life. Hits still check the TDZ and, for
/// writes, mutability.</summary>
internal sealed class GlobalLexicalCache(JsRealm realm, string name, GlobalLexicalBinding binding)
    : GlobalBindingCache(realm, name)
{
    public GlobalLexicalBinding Binding { get; } = binding;
}

/// <summary>The name resolved to an own property of the realm's global object,
/// at <see cref="Index"/> of its dictionary storage. A hit requires the same
/// <see cref="PropertyMap.Layout"/>, the same number of global lexical
/// bindings (a new one can shadow the property) and a live entry, whose
/// current flags decide between a data access and an accessor call.</summary>
internal sealed class GlobalPropertyCache(JsRealm realm, string name, PropertyMap properties, int index, int layout, int lexicalCount)
    : GlobalBindingCache(realm, name)
{
    public PropertyMap Properties { get; } = properties;

    public int Index { get; } = index;

    public int Layout { get; } = layout;

    public int LexicalCount { get; } = lexicalCount;
}

/// <summary>The name resolved to an own non-configurable accessor of the realm's
/// global object whose native getter can hold its result in <see cref="Held"/>.
/// No script can redefine or delete such a property, and no global lexical
/// binding can take its name (§9.1.1.4.15 CanDeclareGlobalLexical), so the
/// entry stays the resolution for the realm's life. A hit reads the held
/// result, and calls <see cref="Getter"/> only when the host has cleared it.</summary>
internal sealed class GlobalHeldCache(JsRealm realm, string name, JsNativeFunction getter, JsObject? setter, JsGetterValue held)
    : GlobalBindingCache(realm, name)
{
    public JsNativeFunction Getter { get; } = getter;

    public JsObject? Setter { get; } = setter;

    public JsGetterValue Held { get; } = held;
}

/// <summary>The name is not an own property of the realm's global object and
/// resolved on its prototype chain to <see cref="Holder"/>, or to nothing when
/// it is null. A hit requires that the global gained no property
/// (<see cref="Layout"/> and <see cref="EntryCount"/>) and kept its
/// <see cref="GlobalPrototype"/>, no global lexical
/// binding was added, no prototype changed (<see cref="ProtoEpoch"/>), and
/// the one exotic object on the chain, if any, still reports
/// <see cref="Version"/>.</summary>
internal sealed class GlobalInheritedCache(
    JsRealm realm, string name, PropertyMap globalProperties, int lexicalCount, int protoEpoch, JsObject? holder)
    : GlobalBindingCache(realm, name)
{
    public PropertyMap GlobalProperties { get; } = globalProperties;

    public int Layout { get; } = globalProperties.Layout;

    public int EntryCount { get; } = globalProperties.EntryCount;

    public int LexicalCount { get; } = lexicalCount;

    public int ProtoEpoch { get; } = protoEpoch;

    public JsObject? Holder { get; } = holder;

    public required JsObject? GlobalPrototype { get; init; }

    public JsObject? Versioned { get; init; }

    public long Version { get; init; }
}
