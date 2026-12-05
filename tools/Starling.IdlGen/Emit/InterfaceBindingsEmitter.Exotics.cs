// SPDX-License-Identifier: Apache-2.0
using Starling.IdlGen.Model;

namespace Starling.IdlGen.Emit;

public sealed partial class InterfaceBindingsEmitter
{
    private void EmitExoticRegistrations()
    {
        foreach (var exotic in group.Exotics ?? [])
        {
            if (group.Interfaces.FirstOrDefault(i => i.Name == exotic.Interface) is { } bound)
            {
                Line($"        IdlInterfaces.RegisterWrapper<{bound.Implementation}>(realm, (proto, self) => {bound.Name}Properties.Wrap(realm, proto, self));");
            }
        }
    }

    private void EmitExotics()
    {
        foreach (var exotic in group.Exotics ?? [])
        {
            var iface = Interface(exotic.Interface);
            var specials = iface.Members.OfType<IdlOperation>().Where(op => op.Special != IdlSpecialKind.None).ToList();
            var index = specials.SingleOrDefault(op => op is { Special: IdlSpecialKind.Getter, Arguments: [{ Type.Name: "unsigned long" }] });
            var name = specials.SingleOrDefault(op => op is { Special: IdlSpecialKind.Getter, Arguments: [{ Type.Name: "DOMString" }] });
            var setter = specials.SingleOrDefault(op => op is { Special: IdlSpecialKind.Setter, Arguments: [{ Type.Name: "DOMString" }, { Type.Name: "DOMString" }], ReturnType.Name: "undefined" });
            var indexSetter = specials.SingleOrDefault(op => op is { Name: null, Special: IdlSpecialKind.Setter, Arguments: [{ Type.Name: "unsigned long" }, _], ReturnType.Name: "undefined" });
            var deleter = specials.SingleOrDefault(op => op is { Special: IdlSpecialKind.Deleter, Arguments: [{ Type.Name: "DOMString" }], ReturnType.Name: "undefined" });

            // An anonymous indexed getter or setter names its implementation method in the configuration.
            if (specials.Any(op => (op.Name is null && op != indexSetter && (op != index || exotic.IndexedGetter is null))
                    || op != index && op != name && op != setter && op != deleter && op != indexSetter)
                || (indexSetter is null) != (exotic.IndexedSetter is null)
                || (iface.Inherits is not null && (name is not null || setter is not null))
                || iface.ExtendedAttributes.Any(a => a.Name is "Global" or "LegacyOverrideBuiltIns")
                || (name is null) != (exotic.SupportedNames is null) || (name is null && exotic.NamedGetter is not null))
            {
                throw new InvalidOperationException($"{iface.Name}: unsupported legacy property contract.");
            }

            string type = Identifier(exotic.Implementation);
            string wrapper = $"IdlLegacyObject<{type}>";
            string names = "null";
            if (name is not null)
            {
                string get = exotic.NamedGetter is { } alias ? Identifier(alias) : MemberName(iface.Name, name.Name!);
                string enumerable = iface.ExtendedAttributes.Any(a => a.Name == "LegacyUnenumerableNamedProperties") ? "false" : "true";
                names = $"new(self => self.{Identifier(exotic.SupportedNames!)}, (realm, self, key) => {Result(name, get, "key")}, Enumerable: {enumerable})";
            }

            Line();
            if (index is not null && setter is null && deleter is null)
            {
                string length = MemberName(iface.Name, "length");
                Line($"    internal static readonly {wrapper}.Indexed {iface.Name}Properties = new(");
                string getter = index.Name is null ? Identifier(exotic.IndexedGetter!) : MemberName(iface.Name, index.Name);
                if (indexSetter is null)
                {
                    Line($"        self => self.{length}, (realm, self, index) => {IndexedResult(index, getter, length)}, {names});");
                }
                else
                {
                    // Web IDL §3.9.2: an indexed setter receives every array index, also one past the length.
                    string value = Convert(indexSetter.Arguments[1].Type, "value")
                        ?? throw new InvalidOperationException($"{iface.Name}: no conversion for the indexed setter value.");
                    Line($"        self => self.{length}, (realm, self, index) => {IndexedResult(index, getter, length)}, {names})");
                    Line("    {");
                    Line($"        SetIndex = (realm, self, index, value) => self.{Identifier(exotic.IndexedSetter!)}({value}, index),");
                    Line("    };");
                }
            }
            else if (index is null && name is not null && setter is not null && deleter is not null)
            {
                Line($"    internal static readonly {wrapper}.Mutable {iface.Name}Properties = new(");
                Line($"        {names},");
                Line($"        (realm, self, key, value) => self.{MemberName(iface.Name, setter.Name!)}(key, IdlMarshal.ToDomString(realm, value)),");
                Line($"        (self, key) => self.{MemberName(iface.Name, deleter.Name!)}(key));");
            }
            else
            {
                throw new InvalidOperationException($"{iface.Name}: unsupported combination of indexed and named operations.");
            }
        }
    }

    private string Result(IdlOperation op, string member, string key) =>
        op.ReturnType.Nullable && Wrap(op.ReturnType, $"self.{member}({key})") is { } result ? result
        : throw new InvalidOperationException($"{op.Name}: the getter must return a supported nullable type.");

    // Web IDL §3.9: an index is supported below the length. A getter whose
    // type is not nullable cannot report a missing index by returning null.
    private string IndexedResult(IdlOperation op, string member, string length) =>
        op.ReturnType.Nullable ? Result(op, member, "index")
        : Wrap(op.ReturnType, $"self.{member}(index)") is { } result ? $"(uint)index < (uint)self.{length} ? {result} : JsValue.Null"
        : throw new InvalidOperationException($"{op.Name}: the getter must return a supported type.");

    private static string Identifier(string value) => value.Length > 0 && char.IsAsciiLetter(value[0]) && value.All(char.IsAsciiLetterOrDigit)
        ? value : throw new InvalidOperationException($"Expected an implementation identifier: {value}.");
}
