// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class DomTreeBindings
{
    // DOM §4.9: only an HTML element in an HTML document lower-cases the name.
    // Element.SetAttribute always lower-cases, so other elements keep the case here.
    private static partial JsValue ElementSetAttribute(JsRealm realm, Element self, JsObject wrapper, string qualifiedName, string value)
    {
        if (self.Namespace == Element.HtmlNamespace && (self.OwnerDocument?.IsHtml ?? true))
        {
            self.SetAttribute(qualifiedName, value);
        }
        else if (self.Attributes.GetNamedItem(qualifiedName) is { } existing && existing.Name == qualifiedName)
        {
            existing.Value = value;
        }
        else
        {
            self.Attributes.SetNamedItem(new AttrNode(qualifiedName, value));
        }

        NodeBindings.AfterReflectedAttributeSet(realm, self, qualifiedName);
        return JsValue.Undefined;
    }

    // ShadowRootInit has enumeration members and a default that is not false,
    // which the generator does not convert. Web IDL reads dictionary members
    // in lexicographical order.
    private static partial JsValue ElementAttachShadow(JsRealm realm, Element self, JsValue[] args)
    {
        var dictionary = IdlMarshal.ToDictionary(realm, IdlMarshal.Argument(args, 0), "ShadowRootInit");
        var clonable = JsValue.ToBoolean(IdlMarshal.DictionaryMember(realm, dictionary, "clonable"));
        var delegatesFocus = JsValue.ToBoolean(IdlMarshal.DictionaryMember(realm, dictionary, "delegatesFocus"));
        var mode = IdlMarshal.ToDomString(realm, IdlMarshal.RequiredMember(realm, dictionary, "ShadowRootInit", "mode")) switch
        {
            "open" => ShadowRootMode.Open,
            "closed" => ShadowRootMode.Closed,
            var other => throw new JsThrow(realm.NewTypeError(
                $"Failed to read the 'mode' property from 'ShadowRootInit': '{other}' is not a valid enum value of type ShadowRootMode.")),
        };
        var serializable = JsValue.ToBoolean(IdlMarshal.DictionaryMember(realm, dictionary, "serializable"));
        var slotAssignmentValue = IdlMarshal.DictionaryMember(realm, dictionary, "slotAssignment");
        var slotAssignment = slotAssignmentValue.IsUndefined
            ? SlotAssignmentMode.Named
            : IdlMarshal.ToDomString(realm, slotAssignmentValue) switch
            {
                "named" => SlotAssignmentMode.Named,
                "manual" => SlotAssignmentMode.Manual,
                var other => throw new JsThrow(realm.NewTypeError(
                    $"Failed to read the 'slotAssignment' property from 'ShadowRootInit': '{other}' is not a valid enum value of type SlotAssignmentMode.")),
            };

        return IdlMarshal.Wrap(realm, self.AttachShadow(new ShadowRootInit
        {
            Mode = mode,
            DelegatesFocus = delegatesFocus,
            SlotAssignment = slotAssignment,
            Clonable = clonable,
            Serializable = serializable,
        }));
    }
}
