// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom.Events;

namespace Starling.Dom;

/// <summary>
/// Follows a hyperlink for an activated <c>a</c> or <c>area</c> element. <paramref name="href"/> is the raw
/// attribute value. Returns true when the handler navigated or queued the navigation.
/// </summary>
public delegate bool HyperlinkHandler(Element anchor, string href);

/// <summary>Navigates for <paramref name="form"/> after its <c>submit</c> event was not canceled.</summary>
public delegate void FormSubmissionHandler(Element form, Element submitter);

/// <summary>
/// HTML activation behavior, run by event dispatch for <c>click</c> MouseEvents whether a user or a script
/// dispatched them.
/// </summary>
public static class HtmlActivation
{
    private static readonly ConditionalWeakTable<Document, HyperlinkHandler> HyperlinkHandlers = [];
    private static readonly ConditionalWeakTable<Document, FormSubmissionHandler> FormSubmissionHandlers = [];
    private static readonly ConditionalWeakTable<Element, object> ClicksInProgress = [];

    /// <summary>The handler that follows hyperlinks in <paramref name="document"/>, or null when none is set.</summary>
    public static HyperlinkHandler? GetHyperlinkHandler(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return HyperlinkHandlers.TryGetValue(document, out var handler) ? handler : null;
    }

    /// <summary>Replaces the handler that follows hyperlinks in <paramref name="document"/>.</summary>
    public static void SetHyperlinkHandler(Document document, HyperlinkHandler handler)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(handler);
        HyperlinkHandlers.AddOrUpdate(document, handler);
    }

    /// <summary>Replaces the handler that navigates for submitted forms in <paramref name="document"/>.</summary>
    public static void SetFormSubmissionHandler(Document document, FormSubmissionHandler handler)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(handler);
        FormSubmissionHandlers.AddOrUpdate(document, handler);
    }

    /// <summary>[HTML] <c>HTMLElement.click()</c>.</summary>
    public static void Click(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (HtmlFormControls.IsFormControl(element) && element.HasAttribute("disabled"))
        {
            return;
        }

        if (ClicksInProgress.TryGetValue(element, out _))
        {
            return;
        }

        ClicksInProgress.Add(element, element);
        try
        {
            // [HTML] "fire a synthetic pointer event": no pointing device caused this click.
            element.DispatchEvent(new PointerEvent("click", new EventInit(Bubbles: true, Cancelable: true, Composed: true))
            {
                PointerId = PointerEvent.NonPointerId,
                View = element.OwnerDocument?.WindowTarget,
            });
        }
        finally
        {
            ClicksInProgress.Remove(element);
        }
    }

    // [DOM] Dispatch step 5: only a MouseEvent named click selects an activation target.
    internal static bool IsActivationEvent(Event @event) => @event is MouseEvent { Type: "click" };

    internal static bool HasActivationBehavior(Element element) => element.LocalName switch
    {
        "input" or "button" or "label" or "summary" => true,
        "a" or "area" => element.HasAttribute("href"),
        _ => false,
    };

    internal static PreActivation LegacyPreActivation(Element element)
    {
        if (element.LocalName != "input")
        {
            return PreActivation.None.Instance;
        }

        switch (HtmlFormControls.InputType(element))
        {
            case "checkbox":
                {
                    var wasChecked = HtmlFormControls.Checked(element);
                    HtmlFormControls.SetChecked(element, !wasChecked);
                    return new PreActivation.CheckboxToggled(wasChecked);
                }
            case "radio":
                {
                    var wasChecked = HtmlFormControls.Checked(element);
                    Element? previous = null;
                    foreach (var other in HtmlFormControls.OtherRadioGroupMembers(element))
                    {
                        if (HtmlFormControls.Checked(other))
                        {
                            previous = other;
                            break;
                        }
                    }

                    HtmlFormControls.SetChecked(element, true);
                    return new PreActivation.RadioChecked(wasChecked, previous);
                }
            default:
                return PreActivation.None.Instance;
        }
    }

    internal static void LegacyCanceledActivation(Element element, PreActivation pre)
    {
        switch (pre)
        {
            case PreActivation.CheckboxToggled toggled:
                HtmlFormControls.SetChecked(element, toggled.WasChecked);
                break;
            case PreActivation.RadioChecked { WasChecked: false } radio:
                // A listener may have changed the type, so restore both radios explicitly rather than rely on
                // group exclusivity.
                HtmlFormControls.SetChecked(element, false);
                if (radio.PreviouslyChecked is { } previous
                    && HtmlFormControls.OtherRadioGroupMembers(element).Contains(previous))
                {
                    HtmlFormControls.SetChecked(previous, true);
                }

                break;
        }
    }

    internal static void Activate(Element element, Event @event, PreActivation pre)
    {
        switch (element.LocalName)
        {
            case "input":
                ActivateInput(element, pre);
                break;
            case "button":
                ActivateButton(element);
                break;
            case "a" or "area":
                FollowHyperlink(element);
                break;
            case "label":
                ActivateLabel(element, @event);
                break;
            case "summary":
                ActivateSummary(element);
                break;
        }
    }

    private static void ActivateInput(Element input, PreActivation pre)
    {
        var type = HtmlFormControls.InputType(input);
        if (type is not ("checkbox" or "radio") && input.HasAttribute("disabled"))
        {
            return;
        }

        switch (type)
        {
            case "checkbox" when input.IsConnected:
                FireInputAndChange(input);
                break;
            case "radio" when input.IsConnected && pre is PreActivation.RadioChecked { WasChecked: false }:
                FireInputAndChange(input);
                break;
            case "submit" or "image":
                SubmitFormOwner(input);
                break;
            case "reset":
                ResetFormOwner(input);
                break;
        }
    }

    private static void ActivateButton(Element button)
    {
        if (button.HasAttribute("disabled"))
        {
            return;
        }

        switch (HtmlFormControls.InputType(button))
        {
            case "reset":
                ResetFormOwner(button);
                break;
            case "button":
                break;
            default:
                SubmitFormOwner(button);
                break;
        }
    }

    private static void FireInputAndChange(Element input)
    {
        input.DispatchEvent(new Event("input", new EventInit(Bubbles: true, Composed: true)));
        input.DispatchEvent(new Event("change", new EventInit(Bubbles: true)));
    }

    // [HTML] Form submission algorithm, from a submit button. A form that is not connected cannot navigate.
    private static void SubmitFormOwner(Element submitter)
    {
        if (HtmlFormControls.FormOwner(submitter) is not { IsConnected: true } form)
        {
            return;
        }

        if (!submitter.HasAttribute("formnovalidate") && !form.HasAttribute("novalidate") && !AllControlsValid(form))
        {
            return;
        }

        if (!form.DispatchEvent(new Event("submit", new EventInit(Bubbles: true, Cancelable: true))))
        {
            return;
        }

        HtmlFormControls.RecordAutocompleteSubmission(form);
        if (form.OwnerDocument is { } document && FormSubmissionHandlers.TryGetValue(document, out var handler))
        {
            handler(form, submitter);
        }
    }

    // [HTML] Interactive validation: fire invalid at every control that fails its constraints.
    private static bool AllControlsValid(Element form)
    {
        var valid = true;
        foreach (var control in HtmlFormControls.FormControls(form))
        {
            if (HtmlFormControls.Validity(control).Valid)
            {
                continue;
            }

            valid = false;
            control.DispatchEvent(new Event("invalid", new EventInit(Cancelable: true)));
        }

        return valid;
    }

    private static void ResetFormOwner(Element control)
    {
        if (HtmlFormControls.FormOwner(control) is not { IsConnected: true } form)
        {
            return;
        }

        var reset = new Event("reset", new EventInit(Bubbles: true, Cancelable: true));
        if (!form.DispatchEvent(reset))
        {
            return;
        }

        // Checkedness and option selection live in content attributes, so only text values have a separate
        // default to return to.
        foreach (var field in HtmlFormControls.FormControls(form))
        {
            if (HtmlFormControls.IsTextControl(field))
            {
                field.InputValue = null;
            }
        }
    }

    private static void FollowHyperlink(Element anchor)
    {
        if (!anchor.IsConnected || anchor.OwnerDocument is not { } document
            || anchor.GetAttribute("href") is not { } href)
        {
            return;
        }

        GetHyperlinkHandler(document)?.Invoke(anchor, href);
    }

    // [HTML] A label does nothing for clicks on its interactive content or on its labeled control; otherwise it
    // runs the control's activation through a synthetic click.
    private static void ActivateLabel(Element label, Event @event)
    {
        var target = @event.Target switch
        {
            Element element => element,
            Node node => node.ParentElement,
            _ => null,
        };
        for (var e = target; e is not null && !ReferenceEquals(e, label); e = e.ParentElement)
        {
            if (IsInteractiveContent(e))
            {
                return;
            }
        }

        if (LabeledControl(label) is not { } control)
        {
            return;
        }

        for (var e = target; e is not null; e = e.ParentElement)
        {
            if (ReferenceEquals(e, control))
            {
                return;
            }
        }

        Click(control);
    }

    private static Element? LabeledControl(Element label)
    {
        if (label.GetAttribute("for") is { } id)
        {
            return label.OwnerDocument?.GetElementById(id) is { } byId && IsLabelable(byId) ? byId : null;
        }

        foreach (var descendant in label.DescendantElements())
        {
            if (IsLabelable(descendant))
            {
                return descendant;
            }
        }

        return null;
    }

    private static bool IsLabelable(Element element) => element.LocalName switch
    {
        "input" => HtmlFormControls.InputType(element) != "hidden",
        "button" or "meter" or "output" or "progress" or "select" or "textarea" => true,
        _ => false,
    };

    private static bool IsInteractiveContent(Element element) => element.LocalName switch
    {
        "a" => element.HasAttribute("href"),
        "audio" or "video" => element.HasAttribute("controls"),
        "img" => element.HasAttribute("usemap"),
        "input" => HtmlFormControls.InputType(element) != "hidden",
        "button" or "details" or "embed" or "iframe" or "label" or "select" or "textarea" => true,
        _ => false,
    };

    // [HTML] Only the first summary child of a details element toggles it.
    private static void ActivateSummary(Element summary)
    {
        if (summary.ParentElement is not { LocalName: "details" } details)
        {
            return;
        }

        foreach (var child in details.Children)
        {
            if (child.LocalName != "summary")
            {
                continue;
            }

            if (ReferenceEquals(child, summary))
            {
                details.ToggleAttribute("open", !details.HasAttribute("open"));
            }

            return;
        }
    }
}

/// <summary>State saved by legacy-pre-activation behavior for the canceled-activation and activation steps.</summary>
internal abstract record PreActivation
{
    private PreActivation()
    {
    }

    internal sealed record None : PreActivation
    {
        public static readonly None Instance = new();
    }

    internal sealed record CheckboxToggled(bool WasChecked) : PreActivation;

    internal sealed record RadioChecked(bool WasChecked, Element? PreviouslyChecked) : PreActivation;
}
