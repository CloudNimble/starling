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
