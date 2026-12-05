// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

/// <summary>The form owner and disabled state changes that queue the
/// callbacks of form-associated custom elements (HTML §4.13.7).</summary>
public static partial class HtmlFormControls
{
    /// <summary>Queues formAssociatedCallback when the element's form owner
    /// changed, then formDisabledCallback when its disabled state changed,
    /// since the last report.</summary>
    internal static void UpdateFormAssociatedState(Element element)
    {
        if (element.FormAssociated is not { } face || element.OwnerDocument?.CustomElementHost is not { } host)
        {
            return;
        }

        var owner = FormOwner(element);
        if (!ReferenceEquals(owner, face.NotifiedFormOwner))
        {
            face.NotifiedFormOwner = owner;
            host.FormAssociated(element, owner);
        }

        var disabled = IsActuallyDisabled(element);
        if (disabled != face.NotifiedDisabled)
        {
            face.NotifiedDisabled = disabled;
            host.FormDisabled(element, disabled);
        }
    }

    /// <summary>The attribute change steps that can change the form owner or
    /// disabled state of form-associated custom elements: their own
    /// <c>form</c> and <c>disabled</c> attributes and a fieldset's
    /// <c>disabled</c> attribute.</summary>
    internal static void FormAssociatedAttributeChanged(Element element, string localName)
    {
        if (element.IsFormAssociatedCustomElement && localName is "form" or "disabled")
        {
            UpdateFormAssociatedState(element);
            return;
        }

        if (localName == "disabled" && element is { LocalName: "fieldset", Namespace: Element.HtmlNamespace })
        {
            foreach (var descendant in element.DescendantElements())
            {
                if (descendant.IsFormAssociatedCustomElement)
                {
                    UpdateFormAssociatedState(descendant);
                }
            }
        }
    }
}
