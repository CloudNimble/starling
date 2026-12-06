// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Url;

namespace Starling.Js.Hosting;

/// <summary>The parts of HTML "follow the hyperlink", form submission and "navigate" that read only the
/// document, so a host can apply them to a page that has no script realm.</summary>
public static class NavigationTargets
{
    /// <summary>HTML "get an element's target": <paramref name="attribute"/> of <paramref name="element"/>, else
    /// the <c>target</c> of the first <c>base</c> element of its document that has one, else the empty string.</summary>
    public static string Of(Element element, string attribute)
    {
        ArgumentNullException.ThrowIfNull(element);
        var target = element.GetAttribute(attribute);
        if (target is null && element.OwnerDocument is { } document)
        {
            foreach (var candidate in document.DescendantElements())
            {
                if (candidate.LocalName == "base" && candidate.GetAttribute("target") is { } baseTarget)
                {
                    target = baseTarget;
                    break;
                }
            }
        }

        // A name that could hide dangling markup opens a new navigable instead.
        return target is not null && target.AsSpan().IndexOfAny('\t', '\n', '\r') >= 0 && target.Contains('<', StringComparison.Ordinal)
            ? "_blank"
            : target ?? "";
    }

    /// <summary>The target of a submission of <paramref name="form"/>: the submitter's <c>formtarget</c>, else
    /// the form's target.</summary>
    public static string OfSubmission(Element form, Element submitter)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(submitter);
        return !ReferenceEquals(submitter, form) && submitter.GetAttribute("formtarget") is { } formTarget ? formTarget : Of(form, "target");
    }

    /// <summary>True when <paramref name="target"/> chooses the navigable of a top-level document with no frames:
    /// the empty string, <c>_self</c>, <c>_parent</c> or <c>_top</c>.</summary>
    public static bool ChoosesTopLevelSelf(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Length == 0 || target.Equals("_self", StringComparison.OrdinalIgnoreCase)
            || target.Equals("_parent", StringComparison.OrdinalIgnoreCase) || target.Equals("_top", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when "navigate" to <paramref name="url"/> from a document at <paramref name="current"/> is a
    /// fragment navigation: the URL has a fragment and differs from the current URL at most in it.</summary>
    public static bool IsFragmentNavigation(string url, string current) =>
        UrlParser.Parse(url) is { IsOk: true, Value.Fragment: not null } && SameExceptFragment(url, current);

    /// <summary>HTML "find a potential indicated element" for the fragment of <paramref name="url"/>: the first
    /// element whose ID is the fragment, else the first <c>a</c> element so named. Null when the URL has no
    /// fragment or nothing matches.</summary>
    public static Element? IndicatedPart(Document document, string url)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (UrlParser.Parse(url) is not { IsOk: true } parsed || string.IsNullOrEmpty(parsed.Value.Fragment))
        {
            return null;
        }

        var fragment = Uri.UnescapeDataString(parsed.Value.Fragment);
        foreach (var element in document.DescendantElements())
        {
            if (element.GetAttribute("id") == fragment
                || (element.LocalName == "a" && element.GetAttribute("name") == fragment))
            {
                return element;
            }
        }

        return null;
    }

    /// <summary>True when an attribute of <paramref name="document"/> holds a <c>javascript:</c> URL that a link
    /// or form can navigate to: the <c>href</c> of an <c>a</c> or <c>area</c>, a form's <c>action</c>, or a
    /// submitter's <c>formaction</c>. Running one needs the document's script realm.</summary>
    public static bool HasJavaScriptUrl(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        foreach (var element in document.DescendantElements())
        {
            var url = element.LocalName switch
            {
                "a" or "area" => element.GetAttribute("href"),
                "form" => element.GetAttribute("action"),
                "button" or "input" => element.GetAttribute("formaction"),
                _ => null,
            };
            // The URL parser drops tabs and newlines anywhere, so only the parsed scheme tells.
            if (url is not null && UrlParser.Parse(url, document.BaseUrl) is { IsOk: true, Value.Scheme: "javascript" })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when both URLs parse and differ at most in their fragments.</summary>
    public static bool SameExceptFragment(string first, string second) =>
        UrlParser.Parse(first) is { IsOk: true } a && UrlParser.Parse(second) is { IsOk: true } b
            && (a.Value with { Fragment = null }).ToString() == (b.Value with { Fragment = null }).ToString();

    /// <summary>HTML "fetch scheme" plus <c>about</c>, <c>blob</c> and <c>data</c>: the schemes "navigate" loads a
    /// document for.</summary>
    public static bool IsFetchScheme(string url) =>
        UrlParser.Parse(url) is { IsOk: true } parsed && parsed.Value.Scheme is "about" or "blob" or "data" or "file" or "http" or "https";
}
