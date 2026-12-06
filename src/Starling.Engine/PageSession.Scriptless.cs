// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Hosting;

namespace Starling.Engine;

// A document with no script, event handler attribute, frame or javascript: URL loads without a script session. Its
// links, forms, fragment navigations and meta refresh run here, with the steps of HTML "navigate" that script cannot
// observe: no navigate, popstate or hashchange event can have a listener.
public sealed partial class PageSession
{
    // The meta refresh of the page on screen, due at DueMs on the frame clock.
    private ScheduledRefresh? _refresh;

    private sealed record ScheduledRefresh(long DueMs, DocumentNavigationRequest.Load Request);

    private void StartScriptlessNavigation()
    {
        _refresh = null;
        var page = RequirePage();
        if (page.Scripting is not null)
        {
            return;
        }

        var document = page.Document;
        HtmlFocus.RunAutofocus(document);
        HtmlActivation.SetHyperlinkHandler(document, (anchor, href, userInvolved) =>
            ReferenceEquals(_page?.Document, document) && FollowHyperlinkWithoutScript(anchor, href, userInvolved));
        HtmlActivation.SetFormSubmissionHandler(document, (form, submitter, userInvolved) =>
            ReferenceEquals(_page?.Document, document) && SubmitFormWithoutScript(form, submitter, userInvolved));
        ScheduleRefresh(page);
    }

    // HTML "follow the hyperlink". Frames give a document a script session, so the only navigable a target can
    // choose here is this one; _blank and any other name choose none.
    private bool FollowHyperlinkWithoutScript(Element anchor, string href, bool userInvolved)
    {
        if (anchor.OwnerDocument?.ResolveUrl(href) is not { } resolved)
        {
            return false;
        }

        if (NavigationTargets.ChoosesTopLevelSelf(NavigationTargets.Of(anchor, "target")))
        {
            NavigateWithoutScript(resolved.ToString(), anchor, userInvolved, post: null);
        }

        return true;
    }

    // HTML "form submission algorithm" from the target choice on. The document has completely loaded before any
    // input reaches it, so the navigation replaces the entry only when "navigate" says so.
    private bool SubmitFormWithoutScript(Element form, Element submitter, bool userInvolved)
    {
        if (!NavigationTargets.ChoosesTopLevelSelf(NavigationTargets.OfSubmission(form, submitter)))
        {
            return true;
        }

        if (FormNavigation.Build(form, submitter) is not { } target)
        {
            return false;
        }

        if (Url.UrlParser.Parse(target.Url) is { IsOk: true } action
            && !Bindings.DocumentDirectives.AllowsFormAction(RequirePage().Document, action.Value))
        {
            return true;
        }

        NavigateWithoutScript(target.Url, submitter, userInvolved, target.Post);
        return true;
    }

    // HTML "navigate" for a navigation this document starts.
    private void NavigateWithoutScript(string url, Element source, bool userInvolved, FormPostBody? post)
    {
        if (post is null && TryNavigateToFragmentWithoutScript(url))
        {
            return;
        }

        if (!NavigationTargets.IsFetchScheme(url))
        {
            return;
        }

        var page = RequirePage();
        _scriptNavigation = new DocumentNavigationRequest.Load(url, MustReplace(url))
        {
            Post = post,
            Initiator = page.InitiatorFor(source) with { UserActivation = userInvolved },
        };
    }

    // HTML "navigate to a fragment": a new or replaced entry for the same document, and a scroll to the indicated
    // part, or to the top when nothing is indicated.
    private bool TryNavigateToFragmentWithoutScript(string url)
    {
        if (_page is not { Scripting: null } page || Url.UrlParser.Parse(url) is not { IsOk: true } parsed
            || !NavigationTargets.IsFragmentNavigation(url, _history.Reload()))
        {
            return false;
        }

        url = parsed.Value.ToString();
        _history.Commit(url, new SerializedValue.Null(), _history.CurrentEntry.NavigationState, replace: url == _history.Reload());
        var host = new BoxLayoutHost(page.Root, page.Style, page.Document, relayout: null, page.ScrollState);
        if (NavigationTargets.IndicatedPart(page.Document, url) is { } target)
        {
            ElementScrolling.IntoView(host, target, ScrollAlign.Start, ScrollAlign.Nearest);
        }
        else
        {
            host.SetRootScrollOffset(0, 0);
        }

        return true;
    }

    // HTML "navigate": a navigation from or to about:blank replaces the entry, as does one to the current URL.
    private bool MustReplace(string url) =>
        url == _history.Reload() || url.StartsWith("about:blank", StringComparison.Ordinal)
            || _history.Reload().StartsWith("about:blank", StringComparison.Ordinal);

    // HTML "shared declarative refresh steps": the refresh replaces the entry once its delay has passed on the frame
    // clock, which starts when the document is shown.
    private void ScheduleRefresh(LaidOutPage page)
    {
        if (DeclarativeRefresh.Of(page.Document) is not { } refresh || refresh.Seconds > long.MaxValue / 1000
            || (refresh.Url is null ? _history.Reload() : page.Document.ResolveUrl(refresh.Url)?.ToString()) is not { } url
            || url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var request = new DocumentNavigationRequest.Load(url, Replace: true) { Initiator = page.InitiatorFor(null) with { UserActivation = false } };
        _refresh = new ScheduledRefresh(refresh.Seconds * 1000, request);
        RunDueRefresh();
    }

    private void RunDueRefresh()
    {
        if (_refresh is { } refresh && _frameTimeMs >= refresh.DueMs)
        {
            _refresh = null;
            _scriptNavigation = refresh.Request;
        }
    }
}
