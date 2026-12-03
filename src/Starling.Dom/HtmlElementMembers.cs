// SPDX-License-Identifier: Apache-2.0
using Starling.Dom.Events;

namespace Starling.Dom;

public static class HtmlElementMembers
{
    extension(Element element)
    {
        public string Value
        {
            get => HtmlFormControls.Value(element);
            set => HtmlFormControls.SetValue(element, value);
        }

        public bool Checked
        {
            get => HtmlFormControls.Checked(element);
            set => HtmlFormControls.SetChecked(element, value);
        }

        public bool Selected
        {
            get => element.HasAttribute("selected");
            set => element.ToggleAttribute("selected", value);
        }

        public bool Disabled
        {
            get => element.HasAttribute("disabled");
            set => element.ToggleAttribute("disabled", value);
        }

        public bool Async
        {
            get => element.HasAttribute("async");
            set => element.ToggleAttribute("async", value);
        }

        public string ButtonType
        {
            get => HtmlFormControls.InputType(element);
            set => element.SetAttribute("type", value);
        }

        public string InnerText
        {
            get => element.TextContent;
            set => element.TextContent = value;
        }

        public Element? Form => HtmlFormControls.FormOwner(element);
        public bool WillValidate => HtmlFormControls.WillValidate(element);
        public string ValidationMessage => HtmlFormControls.ValidationMessage(element);
        public bool CheckValidity() => HtmlFormControls.CheckValidity(element);
        public void SetCustomValidity(string message) => element.CustomValidationMessage = message;

        public int? ControlSelectionStart
        {
            get => HtmlFormControls.IsTextControl(element) ? element.SelectionStart : null;
            set => HtmlFormControls.SetSelectionRange(element, value ?? 0, element.SelectionEnd, element.SelectionDirection);
        }

        public int? ControlSelectionEnd
        {
            get => HtmlFormControls.IsTextControl(element) ? element.SelectionEnd : null;
            set => HtmlFormControls.SetSelectionRange(element, element.SelectionStart, value ?? 0, element.SelectionDirection);
        }

        public int SelectedIndex
        {
            get => GetSelectedIndex(element);
            set => SetSelectedIndex(element, value);
        }

        public void SetSelectionRange(int start, int end, string? direction) =>
            HtmlFormControls.SetSelectionRange(element, start, end, direction ?? "none");

        public void Submit()
        {
            if (element.LocalName == "form")
            {
                HtmlFormControls.RecordAutocompleteSubmission(element);
            }
        }

        public void RequestSubmit(Element? submitter)
        {
            if (element.LocalName != "form" || !DispatchInvalidEvents(element))
            {
                return;
            }

            var ev = new Event("submit", new EventInit(Bubbles: true, Cancelable: true));
            element.DispatchEvent(ev);
            if (!ev.DefaultPrevented)
            {
                element.Submit();
            }
        }

        public void Click() => element.DispatchEvent(new MouseEvent("click", new EventInit(Bubbles: true, Cancelable: true, Composed: true)));

        public void Focus()
        {
            if (element.OwnerDocument is { } doc)
            {
                doc.FocusedElement = element;
            }
        }

        public void Blur()
        {
            if (element.OwnerDocument is { } doc && ReferenceEquals(doc.FocusedElement, element))
            {
                doc.FocusedElement = null;
            }
        }
    }
    private static int GetSelectedIndex(Element element)
    {
        if (element.LocalName != "select")
        {
            return -1;
        }

        var index = 0;
        var fallback = -1;
        foreach (var option in element.DescendantElements())
        {
            if (option.LocalName != "option")
            {
                continue;
            }

            if (fallback < 0)
            {
                fallback = index;
            }

            if (option.HasAttribute("selected"))
            {
                return index;
            }

            index++;
        }
        return fallback;
    }

    private static void SetSelectedIndex(Element element, int selectedIndex)
    {
        if (element.LocalName != "select")
        {
            return;
        }

        var index = 0;
        foreach (var option in element.DescendantElements())
        {
            if (option.LocalName != "option")
            {
                continue;
            }

            if (index == selectedIndex)
            {
                option.SetAttribute("selected", string.Empty);
            }
            else if (!element.HasAttribute("multiple"))
            {
                option.RemoveAttribute("selected");
            }

            index++;
        }
    }

    private static bool DispatchInvalidEvents(Element form)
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
}
