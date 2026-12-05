// SPDX-License-Identifier: Apache-2.0

using Starling.IdlGen.Model;

namespace Starling.IdlGen.Surface;

// Where script finds a member of a Window-exposed interface.
public enum SurfacePlacement
{
    Prototype,        // a regular attribute or operation: Interface.prototype
    InterfaceObject,  // a constant or a static member: the interface object
    Instance,         // a member of a [Global] interface or a [LegacyUnforgeable] member: each instance
}

public sealed record SurfaceMember(string Name, SurfacePlacement Placement);

// One interface or namespace that Web IDL exposes on Window, with the named
// members script can look up: attributes, operations and constants. Overloads
// count once. Constructors, special operations and iterable declarations have
// no property name of their own and are not listed.
public sealed record SurfaceObject(string Name, bool IsNamespace, IReadOnlyList<SurfaceMember> Members);

// The surface a browser exposes on Window for a set of IDL documents. It reads
// the documents before merging, because [Exposed] on a partial definition or on
// a mixin limits only the members that definition adds.
public static class WindowSurface
{
    // The global names of a dedicated worker's global object (HTML §10.2.1.3).
    public static readonly IReadOnlySet<string> DedicatedWorkerGlobals = new HashSet<string>(StringComparer.Ordinal) { "Worker", "DedicatedWorker" };

    private static readonly IReadOnlySet<string> WindowGlobals = new HashSet<string>(StringComparer.Ordinal) { "Window" };

    public static IReadOnlyList<SurfaceObject> Build(IEnumerable<IdlDocument> docs) => Build(docs, WindowGlobals);

    // The surface exposed in a global object with any of these global names.
    public static IReadOnlyList<SurfaceObject> Build(IEnumerable<IdlDocument> docs, IReadOnlySet<string> globals)
    {
        var defs = docs.SelectMany(d => d.Definitions).ToList();
        var mixins = defs.OfType<IdlInterface>().Where(i => i.Mixin).ToLookup(i => i.Name, StringComparer.Ordinal);
        var includes = defs.OfType<IdlIncludes>().ToLookup(i => i.Name, StringComparer.Ordinal);
        var result = new List<SurfaceObject>();

        foreach (var parts in defs.OfType<IdlInterface>().Where(i => !i.Mixin && !i.Callback)
                     .GroupBy(i => i.Name, StringComparer.Ordinal))
        {
            var main = parts.FirstOrDefault(i => !i.Partial);
            if (main is null || ExposedIn(main.ExtendedAttributes, globals) != true)
            {
                continue;
            }

            bool global = main.ExtendedAttributes.Any(a => a.Name == "Global");
            var members = new MemberList(global, globals);
            members.Add(main.Members, exposedByDefault: true);
            // Every other definition adds members, as in IdlMerger: a partial, or a
            // second full definition when two levels of a spec both define the interface.
            foreach (var part in parts.Where(i => !ReferenceEquals(i, main)))
            {
                members.Add(part.Members, ExposedIn(part.ExtendedAttributes, globals) ?? true);
            }

            foreach (var mixin in includes[parts.Key].SelectMany(inc => mixins[inc.Mixin]))
            {
                members.Add(mixin.Members, ExposedIn(mixin.ExtendedAttributes, globals) ?? true);
            }

            result.Add(new SurfaceObject(parts.Key, IsNamespace: false, members.Items));
        }

        foreach (var parts in defs.OfType<IdlNamespace>().GroupBy(n => n.Name, StringComparer.Ordinal))
        {
            var main = parts.FirstOrDefault(n => !n.Partial);
            if (main is null || ExposedIn(main.ExtendedAttributes, globals) != true)
            {
                continue;
            }

            // A namespace has no prototype: every member is on the namespace object.
            var members = new MemberList(global: false, globals, SurfacePlacement.InterfaceObject);
            foreach (var part in parts)
            {
                members.Add(part.Members, exposedByDefault: true);
            }

            result.Add(new SurfaceObject(parts.Key, IsNamespace: true, members.Items));
        }

        result.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return result;
    }

    // Null when the list has no [Exposed], so the caller applies its default.
    private static bool? ExposedIn(IReadOnlyList<IdlExtendedAttribute> attributes, IReadOnlySet<string> globals)
    {
        foreach (var a in attributes)
        {
            if (a.Name == "Exposed")
            {
                return a.Kind switch
                {
                    IdlExtAttrKind.Wildcard => true,
                    IdlExtAttrKind.Ident => globals.Contains(a.Identifier!),
                    IdlExtAttrKind.IdentList => a.Identifiers.Any(globals.Contains),
                    _ => null,
                };
            }
        }

        return null;
    }

    private sealed class MemberList(bool global, IReadOnlySet<string> globals, SurfacePlacement? fixedPlacement = null)
    {
        private readonly HashSet<(string Name, SurfacePlacement Placement)> _seen = [];

        public List<SurfaceMember> Items { get; } = [];

        public void Add(IEnumerable<IdlMember> members, bool exposedByDefault)
        {
            foreach (var m in members)
            {
                if (!(ExposedIn(m.ExtendedAttributes, globals) ?? exposedByDefault))
                {
                    continue;
                }

                (string? name, bool onInterfaceObject) = m switch
                {
                    IdlAttribute a => (a.Name, a.Static),
                    IdlOperation o => (o.Name, o.Static),
                    IdlConstant c => (c.Name, true),
                    _ => (null, false),
                };
                if (name is null)
                {
                    continue;
                }

                var placement = fixedPlacement
                    ?? (onInterfaceObject ? SurfacePlacement.InterfaceObject
                        : global || m.ExtendedAttributes.Any(a => a.Name == "LegacyUnforgeable") ? SurfacePlacement.Instance
                        : SurfacePlacement.Prototype);
                if (_seen.Add((name, placement)))
                {
                    Items.Add(new SurfaceMember(name, placement));
                }
            }
        }
    }
}
