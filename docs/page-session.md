# Page sessions

`Starling.Engine.PageSession` owns one live page without a window. Use it from a .NET app or a host that will expose commands. It handles navigation, input, page queries, logs and CPU frames. MCP and CLI integration is planned in the [roadmap](roadmap.md).

## Load, inspect and draw a page

Install the `Starling.Engine` NuGet package, or reference `src/Starling.Engine/Starling.Engine.csproj` from a source checkout. No desktop framework is required.

```csharp
using Starling.Engine;

await using var page = new PageSession(
    new RenderOptions(new ViewportSize(800, 600), 16));

var load = await page.NavigateAsync("https://example.com/");
if (load.IsErr)
{
    throw new InvalidOperationException(load.Error.Message);
}

var headings = await page.QueryAsync("h1");
using var frame = await page.RenderAsync();
// frame.Rgba contains top-down RGBA bytes, with frame.Width * 4 bytes per row.
```

The host displays or encodes those pixels. `RenderAsync` always uses CPU paint, regardless of the process paint-backend setting. The returned buffer belongs to the caller and remains valid after navigation or disposal.

`RenderOptions`, `ResizeAsync` and `PageState.Viewport` use `Starling.Engine.ViewportSize`, with integer width and height in CSS pixels. Replace `SixLabors.ImageSharp.Size` with `ViewportSize` in existing callers. The page-session API does not expose ImageSharp types; the renderer still uses ImageSharp internally.

## Drive a live page

| Action | API |
|---|---|
| Load and traverse history | `NavigateAsync`, `BackAsync`, `ForwardAsync`, `ReloadAsync` |
| Read URL, title, viewport, scroll and history | `GetStateAsync` |
| Change viewport | `ResizeAsync` |
| Scroll the page or the container at a point | `ScrollToAsync`, `ScrollAsync` |
| Send input | `MoveAsync`, `ClickAsync`, `MouseDownAsync`, `MouseUpAsync`, `FocusAsync`, `TypeTextAsync`, `PressKeyAsync` |
| Compose text with an input method | `StartCompositionAsync`, `UpdateCompositionAsync`, `CommitCompositionAsync`, `CancelCompositionAsync` |
| Read elements, CSS or accessibility | `QueryAsync`, `GetComputedStyleAsync`, `GetAccessibilityTreeAsync` |
| Read diagnostics | `GetConsoleAsync`, `GetNetworkAsync` |
| Run timers, scroll events and animation frames | `AdvanceAsync` |
| Wait for the image, style sheet and script fetches in flight | `WaitForResourceFetchesAsync` |
| Get viewport pixels | `RenderAsync` |
| Set device pixels per CSS pixel | `SetDeviceScaleAsync` |
| Read the next frame's pixel size, or whether it would change | `GetFrameSizeAsync`, `NeedsRenderAsync` |

Coordinates use viewport CSS pixels. Frames use device pixels: the viewport size times `RenderOptions.DeviceScaleFactor` or the value from `SetDeviceScaleAsync`, each rounded up. Scripts read the factor as `window.devicePixelRatio`, and CSS `resolution` media queries and `matchMedia` match it. A change on a loaded page cascades its styles again. After a resize or scale change, an `<img>` whose `srcset` or `<picture>` now selects another source loads it and fires `load`. The old image shows until then, and stays when the new one fails. An image still fetching keeps the source it chose. A lazy image that has not started fetching selects again. An iframe document paints at the factor in effect when the page loads.

After `ResizeAsync` the page gets `resize` on the window and on `visualViewport`. Then each `MediaQueryList` from `matchMedia` whose result flipped gets `change`. A scale change from `SetDeviceScaleAsync` fires the same `change` events. A `keydown` (other than Escape) or a `mousedown` that the session sends gives the page user activation. `navigator.userActivation.isActive` then stays true for 5 seconds of page time.

`NeedsRenderAsync` returns false only when `RenderAsync` would repeat the last frame. It compares layout inputs, scroll offsets, device scale, canvas bitmaps and the documents that frames show with the last render. Layout inputs include DOM and stylesheet changes that can affect rendering, focus, hover state that a stylesheet can read, viewport size, web fonts and animations. A timer or animation-frame loop that changes none of these leaves the frame clean. Setting `document.title` normally leaves it clean too. A host loop can call `AdvanceAsync`, then render only when `NeedsRenderAsync` is true. `ScrollToAsync` uses absolute document offsets. Selector clicks target the first match and send mouse events at `(0, 0)` without scrolling it into view. Use coordinate clicks to test hit targets.

`PressKeyAsync` presses one `key` value, such as `a`, `Enter` or `ArrowLeft`, with modifiers held. `TypeTextAsync` presses each character in turn, and a surrogate pair is one character. It holds Shift for characters that need it on a US keyboard. Each key fires `keydown`, its default actions, then `keyup`. Each key event targets the element focused when it fires, or the body when nothing has focus. A `keydown` listener that moves focus therefore sends the character to the new element.

Key events are trusted, bubble, can be cancelled and are composed. `view` is the window and `repeat` is false. `code`, `keyCode`, `which` and `location` come from the US keyboard key that produces `key`, as the UI Events legacy tables give them. A key that no US key produces, such as `é`, has an empty `code` and `keyCode` 0. Modifier keys report the left key.

Unless the page cancels `keydown`, the key runs these default actions:

| Key | Focused element | Default action |
|---|---|---|
| A character or Enter, without Ctrl, Alt or Meta | any | `keypress`, with the character code in `keyCode`, `charCode` and `which`. Cancelling it stops the actions below. |
| A character | text control | `beforeinput` and `input` with `inputType` `insertText` and the character as `data` |
| Enter | `textarea` | `insertLineBreak` |
| Enter | text `input` | `change` if the value changed, then implicit submission of its form |
| Enter | button, `summary`, or `input` of type `submit`, `reset`, `button` or `image` | `click` |
| Enter | link with `href` | `click` on `keydown`, without `keypress` |
| Space | button, `summary`, checkbox, radio, or `input` of type `submit`, `reset`, `button` or `image` | `click` on `keyup`, when neither the `keydown` nor the `keyup` was cancelled and focus stayed |
| Backspace, Delete | text control | `deleteContentBackward`, `deleteContentForward` |
| ArrowLeft, ArrowRight | text control | Move the caret one character. Shift extends the selection. A selection collapses to its start or end. |
| Home, End | text control | Move to the start or end of the line. `textarea` lines end at line breaks in the value, not at wrapped lines. Shift extends the selection. |
| Ctrl+A or Meta+A | text control | Select all |
| Tab, Shift+Tab | any | Sequential focus navigation |
| Escape | any | Close request for the top popover or modal dialog |
| Alt+Shift and a key | any | Focus, then a trusted `click`, for the first element with that access key |
| Editing keys | editing host | See [Edit `contenteditable` content](#edit-contenteditable-content) |

`beforeinput` is cancelable and `input` is not. Both are composed. An edit that changes nothing, such as Backspace at the start or typing at `maxlength`, fires `beforeinput` but not `input`. A `readonly` or disabled control gets key events and caret moves but no edits. Typed text is cut to fit `maxlength`, and a surrogate pair is never split. Implicit submission clicks the form's first submit button, and does nothing when that button is disabled. A form without a submit button submits itself when it has at most one text-like field. A click from Enter or Space is trusted, so a link or form it follows counts as user navigation.

Every focus change runs the HTML focus update steps: `FocusAsync`, clicks, Tab, access keys, script `focus()` and `blur()`, autofocus, dialogs and popovers. A text control that the user edited fires `change` before `blur` if its value now differs from the value at the last commit. Enter commits a text `input` the same way. Then the old element gets `blur` and `focusout`, and the new one gets `focus` and `focusin`. All four are composed and carry `relatedTarget`. While `blur` and `focusout` fire, `document.activeElement` is the body. When a listener moves focus, its choice stands. `FocusAsync` and clicks put a text control's caret at the end, Tab selects the whole value of an `input`, and script focus keeps the selection. Tab visits positive `tabindex` values first, then tree order, and wraps at the ends. Editing hosts are stops too. It skips disabled controls, hidden inputs and inert elements. A radio group is one stop: its checked button, or the first button reached when none is checked.

Script `focus()` does nothing for an element that is disconnected, inert or not focusable, or already has focus. It scrolls an element that is not fully in view to the center, unless `preventScroll` is true. Tab and access keys scroll the same way, and clicks never scroll. `blur()` moves focus to the viewport. When a page finishes parsing and nothing has focus, the first focusable element with `autofocus` takes focus. `document.hasFocus()` is true for the top-level document, and for a frame's document while its frame element has focus.

`:focus`, `:focus-within` and `:focus-visible` follow focus in selector queries, `getComputedStyle` and the next frame. `:focus-visible` matches keyboard focus and any focused text control. Script focus matches too, unless the user last used the pointer and the element losing focus did not match. A key press makes the focused element match. `focus({focusVisible})` overrides the heuristic.

With no text control or editing host taking input, the page still gets `keydown` and `keyup`, and `TypeTextAsync` then throws.

### Edit `contenteditable` content

An editing host is an element whose `contenteditable` is `true`, empty or `plaintext-only`, or the document element while `document.designMode` is `on`. A host takes key input when it, or the selection inside it, has focus. In design mode the whole document takes input. Hosts are focusable and are in the Tab order. A coordinate click focuses the host and puts the caret at the character under the pointer. Focus by Tab, `focus()` or a selector click puts the caret at the host's start, unless the selection is already inside the host.

Typed text and editing keys fire `keydown`, then `keypress` for characters and Enter, then a cancelable `beforeinput` at the host with `inputType`, `data` and `getTargetRanges()`. If the page does not cancel it, the DOM changes, the selection moves, and `input` fires. Then `keyup` fires. The input events are trusted and composed. Mutation observers see each change before `input`. Enter splits the block and wraps loose host text in a `<div>`. In a `plaintext-only` host, Enter inserts a line feed. The user agent style sheet gives such hosts `white-space: pre-wrap`, as Chrome does, so the line feed renders. Shift+Enter inserts `<br>`. Backspace and Delete remove one grapheme cluster, or merge blocks at a block edge. Typed spaces alternate with no-break spaces so that each stays visible.

Hosts have no platform, so both the Windows or Linux keys and the macOS keys work:

| Keys | Action |
|---|---|
| Left, Right | Character |
| Control or Alt with Left or Right | Word |
| Meta with Left or Right, Home, End | Line start or end |
| Up, Down | Line above or below |
| Control with Home or End, Meta with Up or Down | Host start or end |
| Shift with any of these | Extend the selection |
| Control or Alt with Backspace or Delete | Delete a word |
| Control or Meta with A | Select the host |
| Control or Meta with Z; with Shift+Z, or Control+Y | Undo; redo |
| Control or Meta with B, I or U | Bold, italic, underline |

`Selection.modify()` shares this caret movement. It supports `character`, `word`, `sentence`, `sentenceboundary`, `line`, `lineboundary`, `paragraph`, `paragraphboundary` and `documentboundary`. Sentences follow the UAX #29 sentence boundaries within a paragraph. A forward sentence move stops at the end of the next sentence, before its trailing spaces, and a backward one at the start of the previous sentence. `document.execCommand` supports `insertText`, `insertHTML`, `insertParagraph`, `insertLineBreak`, `delete`, `forwardDelete`, `selectAll`, `bold`, `italic`, `underline`, `undo` and `redo`. It returns false for other commands, and for a disabled command such as `undo` with no history. A command fires `input` but no `beforeinput`, as browsers do. Undo and redo use one history per document. Typing coalesces into one step.

The composition methods report an input method's text. Each update fires `keydown` with `key` `Process` and `keyCode` 229, then `compositionupdate`, then `beforeinput` and `input` with `insertCompositionText` and `isComposing` true, then `keyup`. This `beforeinput` cannot be cancelled. `UpdateCompositionAsync` starts a composition when none is in progress and fires `compositionstart` first. `CommitCompositionAsync` fires `compositionend` before `keyup`. `CancelCompositionAsync` removes the composed text and fires `compositionend` with empty data. Compositions work in text controls and editing hosts. A composition ends when its element leaves the document or the page navigates.

`ResizeAsync` and `SetDeviceScaleAsync` work before the first navigation. The first page then loads with that viewport and scale, and `GetStateAsync` and `GetFrameSizeAsync` report them at once.

There is no background frame loop. Call `AdvanceAsync()` from the host loop to use elapsed time, or pass an increasing millisecond timestamp for controlled tests. Time starts at zero after each navigation. Rendering does not advance time.

During loading, the engine drains script jobs and waits for pending `fetch`, XMLHttpRequest, and script-triggered iframe loads. A `fetch` response body holds the page only while a read of it is in flight. A page loaded from a `file:` URL has an opaque origin, so its `fetch` and XMLHttpRequest calls to `http:` or `https:` URLs are cross-origin. Such a response reaches script only when the server sends CORS headers, such as `Access-Control-Allow-Origin: *`. It also waits for a WebSocket opening or closing handshake, and for an `EventSource` request until its headers arrive. An open socket or event stream does not hold the page. Its messages arrive while the host keeps pumping. It settles immediately when no work remains, without a fixed idle delay. Repeating timers, timer chains and animation-frame loops never become idle. Load advances the simulated clock for them by at most two seconds, so short entrance timers and animations finish before capture, then `AdvanceAsync` runs them live. While a request is in flight, the clock follows real time. `performance.now()`, `Date.now()`, timers and frame timestamps share this clock. The clock starts at the navigation start, so it already counts the document fetch and parse when the first script runs. The navigation entry and `performance.timing` report the measured fetch, connection and response times, and the times of the document's readiness, `DOMContentLoaded` and `load`. The eight-second settling limit bounds pages that stay busy for other reasons. A pending `requestIdleCallback` counts as clock work and runs before the page settles. `document.readyState` is `loading` while parser-blocking scripts run, `interactive` from then until just before `load`, and `complete` after that. These rules also apply to headless snapshots.

Parser-inserted scripts run in the order of the HTML standard. The page, a headless snapshot and each frame document follow the same order:

1. Inline classic scripts and external classic scripts without `async` or `defer` run in document order. A failed fetch fires `error` at its place, and the scripts after it still run.
2. The external `defer` scripts and the modules without `async` run in document order, as one list.
3. `DOMContentLoaded` fires.
4. Each `async` script and `async` module runs once its fetch completes. They can run before or after `DOMContentLoaded`, and all run before `load`.

A page starts every script fetch when the document is parsed. A script's size never changes its place in this order. The first frame of a session load shows the DOM after step 1, before `DOMContentLoaded`. It waits for the parser-blocking scripts and the style sheets and fonts, not for images or for `defer`, `async` and module scripts. A script runs only when its `type` is empty, a JavaScript MIME type, `module` or `importmap`, or when it has no `type` and its `language` is empty or names JavaScript. A MIME type with parameters does not run. A classic script with `nomodule` does not run, and neither does one whose `event` and `for` attributes name anything but the window's `onload`. `async` and `defer` do nothing on an inline classic script. `document.currentScript` is the running classic script, and `null` while a module runs. Scripts that `innerHTML` or `DOMParser` create never run. A parser-inserted script runs once, even when an earlier script moves it. A script that page script inserts, or whose `src` page script sets while it is in the document, follows the same `type`, `nomodule` and `event` rules. An inline classic script that page script inserts runs at once, even with `async`.

Scripts that `document.write` adds from a parser-blocking script follow the parser's rules. An inline classic script runs during the write. An external classic script without `async` or `defer` runs after the writing script returns and before the page's next script. A `defer` script, or a module script without `async`, joins the list of step 2 at the writing script's place. An `async` script, or a module script with `async`, runs once its fetch completes. After `document.open()`, `document.close()` runs the written deferred scripts before `DOMContentLoaded`.

A page's parser-inserted and script-inserted classic scripts, and every module, parse and compile on a background thread as soon as their text arrives, while other fetches continue. When a script's turn comes, the page thread only runs it, or waits for its compile if that is still running. A script that does not parse reports the error and position that a parse on the page thread reports. Frame document scripts and worker scripts parse on their own thread, through the same cache. The engine keeps the syntax trees of the scripts it loaded in one cache, shared by its pages, reloads, frames and workers. `ParsedSourceCache.DefaultBudgetBytes` (256 MiB) bounds it unless the host passes its own `ParsedSourceCache` to `PageSession`, `BrowserSession` or `StarlingEngine`. A cancelled navigation drops the compiles that have not started. A compile that has started finishes, and its result is discarded. [The JavaScript engine page](javascript.md#parsed-source-cache) describes the cache.

A dedicated worker holds the page while it fetches and runs its script. It also holds the page while it handles each message the page sent. Replies that the worker posts during that work reach the page before the hold ends. Work the worker starts later does not hold the page. That includes its timers, its own `fetch` calls and replies sent from them. Its messages still arrive while the host keeps pumping. Worker timers follow real time, not the page's simulated clock.

### Workers

Each dedicated worker runs on its own thread with its own JavaScript runtime. A page can run at most 64 workers at once. The 65th `new Worker()` throws `QuotaExceededError`. Disposing or navigating away from the page terminates its workers and waits for their threads to end. That works even for a worker stuck in an endless loop, because the runtime stops script when its worker is terminated.

A worker script must be same-origin with the page, or be a `data:` URL or a same-origin `blob:` URL. The constructor resolves a `blob:` URL at once, so revoking it right after `new Worker()` is safe. An HTTP response must have a JavaScript MIME type. `importScripts()` and module imports always need one. Workers have timers, messaging, `fetch`, streams, `crypto`, `performance`, `console`, `URL` with blob URLs, text encoding, `Blob`, `File`, geometry types and `WebAssembly`. They do not have `XMLHttpRequest`, `WebSocket`, `EventSource`, `FileReader`, `indexedDB`, nested workers, `SharedWorker` or service workers. A worker's `console` lines go to the page console. Blob URLs that a worker creates are revoked when it ends.

## Origins and storage

Every same-origin decision compares origins as values, never their serialization. A page or worker gets its origin once, when its document or script loads.

| Document | Origin | Storage key |
|---|---|---|
| `http:` or `https:` URL | Scheme, host and port | The origin |
| `file:` URL | Opaque, its own | The file URL without query or fragment |
| `data:` URL, or a URL that does not parse | Opaque, its own | None |
| `about:blank` or `about:srcdoc` frame | The parent's | The parent's |
| `data:` worker | Opaque, its own | None |
| `blob:` worker | The blob URL's creator's | None, as workers have no storage |

- **Opaque origins equal only themselves.** Two `file:` pages are cross-origin, even for the same file. So are two `data:` pages or workers. One cannot fetch or resolve the other's `blob:` URLs, and their `BroadcastChannel`s never meet. A `fetch` from either one sends `Origin: null` and needs CORS. A response with `Access-Control-Allow-Origin: null` admits any opaque origin, as the Fetch Standard specifies. The CORS-preflight cache keeps no entries for an opaque or redirect-tainted origin.
- **Storage uses the storage key, not the origin.** A `file:` page keeps `localStorage`, `sessionStorage`, IndexedDB, `navigator.locks` and `navigator.storage` across reloads. Two different files do not share them. A page without a storage key gets a private `localStorage` and `sessionStorage` that end with the page. Its IndexedDB and `navigator.locks` throw or reject with `SecurityError`, and `navigator.storage` rejects with `TypeError`.
- **A `file:` page embeds `file:` URLs, but its script reads none of them.** Its images, style sheets, classic scripts, CSS fonts and frames load `file:` URLs as before. Script cannot read any `file:` URL, even a file next to the page:
  - `fetch` rejects with `TypeError` in every mode, and `XMLHttpRequest` fires `error`.
  - Module scripts and `import()` fail, and so do workers and `importScripts`.
  - `EventSource` fires `error`, and `FontFace` rejects with `NetworkError`.
  - None of these touches the file system, so a missing file gives the same result as an existing one. With local file access on, a file outside the page's folder still gives the same result whether or not it exists.
  - A `file:` style sheet applies, but reading its `cssRules` throws `SecurityError`. A `file:` image taints a canvas.
  - An element with a `crossorigin` attribute makes a CORS request, so it does not load a `file:` URL.
  - An error thrown by a `file:` script, or by any script another origin served without CORS, reaches `onerror` only as `Script error.`, with no source, line, column or error object.

  Each refused read logs one console error. It names the URL the page asked for and the reason, such as `Blocked loading file:///site/data.json: cross-origin requests to file: URLs are not allowed from origin 'null'.`

  A local page that loads its own data, such as `fetch('./data.json')`, must be served over HTTP, or opened with local file access:
  - Set `RenderOptions.LocalFiles` to `LocalFileAccess.PageDirectory`, or pass `--allow-local-files` to `starling render` or `starling browse`. The default is `LocalFileAccess.Strict`.
  - With it, a top-level `file:` page reads the regular files in its own directory and the folders below it. Every read above works: `fetch`, `XMLHttpRequest`, module scripts, `import()`, workers, `FontFace`, `crossorigin` elements and `cssRules`. A `crossorigin` image no longer taints a canvas, and a `crossorigin` script reports full errors.
  - Its `file:` frames get the same access, unless a `sandbox` gives them their own opaque origin.
  - The check runs on the real path, after every link and `..` is resolved. A link that leads out of the folder is refused. So are other folders, devices and pipes.
  - The page's origin stays opaque. Pages of other schemes, and `data:`, `blob:` and `about:` frames, still read no file.
  - **Risk:** a saved page that turns hostile can read every file in its folder and below. It can then send them out with any network request it may make. A page saved in your home folder can read all of it. Turn the option on only for pages you trust, in a folder that holds nothing else.

  Pages of other schemes cannot load `file:` URLs at all. A frame that a page of another scheme points at a `file:` URL is not fetched and runs no script. It shows an empty document with an opaque origin and fires `load`, whether or not the file exists. A frame document's external scripts follow the same rule. A redirect to a `file:` URL fails like any other network error. Painting shows every `file:` frame of a `file:` page. A `file:` page reads only regular files, after following links. A directory, device, pipe or socket fails without being read, and a pipe is never opened to read. Frame documents, style sheets, scripts, fonts and images read at most 64 MiB.
- **A frame of another origin is a cross-origin window.** Its `contentDocument` is null, and the frame's `frameElement` is null. Across origins, `contentWindow`, `parent`, `top` and `document.<frame name>` expose only `window`, `self`, `frames`, `closed`, `length`, `top`, `parent`, `opener` (always null), `postMessage`, `close`, `focus`, `blur` and `location`. Script may only set `location` or `location.href`, or call `location.replace`. A relative URL resolves against the caller's document, and the window then navigates under its own rules, so a `javascript:` URL does not run. Every other read, write, `in` test, definition and deletion throws `SecurityError`. The prototype is null, and no property is enumerable. A cross-origin `postMessage` reports the sender's origin and a `source` that is the sender's cross-origin window. `close`, `focus` and `blur` do nothing.
- **Some APIs need a secure context.** A page is secure when its URL is `https:`, `wss:`, `file:`, `about:blank` or `about:srcdoc`, or its host is `localhost`, a name ending in `.localhost`, or a `127.x.x.x` address. A top-level `data:` page is not secure. A frame is secure only when its own URL qualifies and its parent is secure. A worker is secure when the page that made it is. `isSecureContext` reports the answer. A page that is not secure lacks every interface and member that Web IDL marks `[SecureContext]`, such as `crypto.subtle`, `crypto.randomUUID`, `navigator.clipboard`, `navigator.locks` and `navigator.storage`. `crypto.getRandomValues` stays.
- Frames have no other cross-origin access paths. `window[i]` and `frames[i]` return a child frame's window, or its cross-origin window when the child has another origin. A `data:` frame does not load and stays `about:blank`.

## Timers and the event loop

The page runs on a simulated clock. `performance.now()`, `Date.now()`, timer due times and animation frame timestamps all read it. When the clock moves past a timer's due time, the timer runs with the clock set to that due time. Animation frame callbacks then get the frame's time, and all callbacks of one frame get the same time. `AdvanceAsync` moves the clock by the host's elapsed time, at most one second per call.

Timers follow the HTML nesting rule. Past five nested levels, a delay under 4 ms becomes 4 ms. So a zero-delay timer chain or `setInterval(f, 0)` moves the clock forward, and a clock step ends. One clock step runs at most 10,000 timers. The rest wait for the next step.

A timer that re-arms itself fires once per period of page time. An `AdvanceAsync` step that covers several periods runs it several times, so a 16 ms timer fires once per 16 ms step, but can fire twice in a 20 ms step.

A zero-delay chain therefore costs page time. Its first six hops run at once, then one hop runs per 4 ms. Load advances the clock by at most two seconds for such work, so about 506 hops of a chain run before `NavigateAsync` returns. Load still fires `load` and reports success, with `document.readyState` set to `complete`. The rest of the chain runs during later `AdvanceAsync` calls, at most 250 hops per call, because a call moves the clock by at most one second.

One microtask checkpoint runs at most 100,000 jobs. The jobs left over run first on the next pump, before any timer or frame. A promise chain that never ends therefore gets no timers or frames, but each `AdvanceAsync` still returns, and the eight-second limit ends its load. A synchronous script that never returns still blocks the call until the navigation is cancelled.

`AbortSignal.timeout` and the `XMLHttpRequest` `timeout` count page time, like timers. While a request is in flight, load moves the clock with real time, so a timeout does not fire before a response that arrives in time.

An idle callback's `timeRemaining()` counts real time, because the page clock stands still during an idle period. Worker timers use the same nesting rule on their real-time clock.

## Navigation requests and responses

Every top-level load of an `http:`, `https:` or `blob:` URL is a Fetch navigation request. That covers host calls, link clicks, form submissions, location changes, refreshes, reloads and traversals.

- **Request headers.** The request sends `Accept: text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8` and `Upgrade-Insecure-Requests: 1`. It also sends `Accept-Language`, built from `RenderOptions.Languages` (default `en-US`, `en`). `navigator.language` and `navigator.languages` report the same list. To a potentially trustworthy URL, such as `https:` or `127.0.0.1`, it also sends `Sec-Fetch-Dest: document`, `Sec-Fetch-Mode: navigate` and `Sec-Fetch-Site`. `Sec-Fetch-User: ?1` goes with host calls and with user-activated link clicks and form submissions.
- **Referrer.** A link click, form submission, location change or refresh sends the starting document's URL as `Referer`, cut down by the referrer policy. A host `NavigateAsync` sends none, and `Sec-Fetch-Site` is then `none`. `document.referrer` reports the `Referer` sent. A POST also sends `Origin`.
- **Reload and traversal.** Each history entry keeps the request that loaded its document: the initiating origin, the referrer URL, the referrer policy and, for a POST, the body. A reload or traversal sends that request again, from the host or from script. So `Referer`, `document.referrer`, `Origin` and `Sec-Fetch-Site` match the first load, and an entry the host loaded keeps `Sec-Fetch-Site: none`. `Sec-Fetch-User: ?1` goes with host `BackAsync`, `ForwardAsync` and `ReloadAsync`, and with script calls made during a user activation. Browsers ask before they post a form again. The session does not ask: reloading or returning to the result of a POST posts the same body again. A POST that a 301, 302 or 303 redirect turned into a GET is reloaded with GET.
- **Referrer policy.** A document takes its policy from its `Referrer-Policy` header and from `<meta name=referrer>`, including the legacy keywords. A meta element sets the policy when it is inserted into the document tree, in the head or the body, and again when its `name` or `content` changes while it is connected. Removing it, an invalid value, or a meta in a shadow tree changes nothing. The default is `strict-origin-when-cross-origin`. A `referrerpolicy` attribute on an `<a>`, `<area>`, `<img>`, `<script>`, `<link>` or `<iframe>` overrides it for that element's request, whether the parser or a script inserted the element. A module script's imports use its element's policy. `rel=noreferrer` on a link or form sends no referrer. `fetch` uses the `Request`'s `referrerPolicy` and `referrer` first. XMLHttpRequest, `EventSource` and `FontFace` use the document's policy.
- **Redirects.** A 301 or 302 after a POST, and any 303 except after HEAD, continue with GET and drop the body. A 307 or 308 sends the same method and body again. Redirects stop after 20 hops.
- **Status.** A response with a body shows whatever its status, so a 404 page renders. `PageState.HttpStatus` holds the status of the shown document, or null when it did not come over HTTP. A network, TLS or blocked failure still returns an error, and so does a body over 64 MiB.
- **What the response becomes.** The session computes the MIME type with the MIME Sniffing rules and honours `X-Content-Type-Options: nosniff`. HTML parses as HTML. An XML type, such as `application/xhtml+xml`, `image/svg+xml` or `text/xml`, parses as XML. `text/plain`, JSON, JavaScript, `text/css` and `text/vtt` show as text in a `<pre>`. An image type that the engine decodes shows as an image document.
- **Encoding.** HTML picks its encoding from the byte order mark, then the `Content-Type` charset, then a `<meta>` prescan. Text and XML documents use the byte order mark, then the charset, then UTF-8.
- **No content and downloads.** A 204 or 205 response keeps the current page and history. So does a download: a `Content-Disposition: attachment` response or any other type. `PageState.Navigation` reports what the call's last navigation did, as one of these cases:

  | Case | Meaning |
  |---|---|
  | `NavigationResult.Displayed` | The response became the shown page. |
  | `NavigationResult.NoContent(Status)` | 204 or 205; the page stayed. |
  | `NavigationResult.Download(Response)` | The page stayed. `Response` holds `Url`, `MimeType`, `SuggestedFilename` and the `Content` bytes. |

  `Navigation` is null when the call loaded no response. The session saves no file.

`file:` URLs still load as HTML without a request. `StarlingEngine.LayoutPageAsync` and `RenderAsync` return an error for a 204, a 205 or a download, and `LaidOutPage.HttpStatus` and `RenderOutcome.HttpStatus` report the status. `starling render` writes the picture of an error page, then prints the status and exits with code 1. `starling browse` shows the error page with `HTTP <status>` on its bottom line.

## Ownership and failures

- Calls serialize within a session. No UI dispatcher is needed. Separate sessions can run at the same time.
- Navigation commits the page and history only after loading settles. Failed or cancelled loads keep the previous page. `history.pushState` and `replaceState` update `PageState.Url` and `PageState.History`. Host back and forward dispatch `popstate` in the live page for same-document entries. They load the document again when crossing documents.
- Scripts see the whole top-level history length. Frames have separate histories; their entries do not contribute to the top-level history length.
- `window.navigation` reads the same history entries as `history`. The page fires `navigate` before location changes, link clicks, form submissions, `pushState`, `replaceState`, reloads and traversals. Host back and forward also fire it, and their event cannot be canceled. Host `NavigateAsync` to a URL that differs only by its fragment stays in the live page and fires a cancelable `navigate`. Host `NavigateAsync` to another document and `ReloadAsync` do not fire it. A listener can cancel the navigation or intercept it, which commits it in the live page. `hashchange` fires from a later task, after `navigatesuccess`.
- A navigation to another document that no listener intercepts loads that document. This covers link clicks, `location.href`, `assign`, `replace` and `reload()`, `navigation.navigate()`, `reload()`, `traverseTo()`, `back()` and `forward()`, `history.back()`, `forward()` and `go(n)`, form submissions and `<meta http-equiv=refresh>`. A refresh to a `javascript:` URL does nothing. The session loads it before the call that ran the script returns, through the same load path, redirect limit and error handling as `NavigateAsync`. Navigation API traversals and refreshes run from a timer or task, so `AdvanceAsync` loads them.
- Forms send GET entries as the query. POST sends `application/x-www-form-urlencoded`, `multipart/form-data` or `text/plain`, and `formaction`, `formmethod`, `formenctype` and `formtarget` override the form. Links and forms follow only an empty target, `_self`, or `_top` and `_parent` in the top-level page. Other targets do nothing.
- Before the page has finished its `load` event, a location change or form submission replaces the current entry. `location.reload()` and `history.go(0)` reload in place. A reload or traversal to the result of a POST posts it again, as [Reload and traversal](#navigation-requests-and-responses) describes.
- The outgoing page gets `beforeunload` when the load starts. It gets `pagehide` and `unload` when the new response arrives, before the new page runs script. It cannot start another navigation after `beforeunload`. Its timers, animation frames, observers, workers, fetches, sockets and event streams stop with it. When a load fails before its response arrives, the outgoing page stays live and fires `beforeunload` again on its next navigation. When a load fails or is cancelled after the response, the outgoing page stays on screen without script.
- One session call follows at most `PageSession.MaxPageNavigationsPerCall` (20) page navigations. A page that keeps navigating, such as one that calls `location.reload()` from an inline script, stays on the last page loaded and the console gets a warning. HTTP redirects stop after 20 hops.
- A document that navigation loads, including a frame's document, attaches declarative shadow roots: a `<template shadowrootmode>` becomes the shadow root of its parent, with `shadowrootdelegatesfocus`, `shadowrootclonable` and `shadowrootserializable`. Markup that `document.write` adds to such a document does the same. `DOMParser`, `innerHTML` and `createHTMLDocument` keep such templates as templates. Both HTML parser backends follow these rules.
- A page loads only `http`, `https`, `about` and `blob` URLs. A `file:` page may also load `file:` URLs. A page cannot load a `data:` URL as the top-level document, as in browsers. Frames may still use `data:` URLs.
- Set `RefusePageNavigations = true` when creating the session to refuse every page-started navigation to another document, including link clicks and form submissions. Host `NavigateAsync`, `BackAsync`, `ForwardAsync` and `ReloadAsync` still load.
- A refused or failed page navigation keeps the current page and logs a console warning. The page's `committed` and `finished` promises reject with `AbortError`. The promises of a page that is replaced never settle, as in the standard.
- A `javascript:` URL runs in its own document from a later task, keeps the URL and fires no `navigate`. It runs only when the document that started it has the same origin. A string result does not replace the document.
- File URLs have an opaque origin, so their pages get no navigation entries and no `navigate` events.
- Both `localStorage` and `sessionStorage` survive same-origin document loads in a `PageSession`. A separate `PageSession` gets separate stores. Frames use the host's stores for their own origin. Neither store persists to disk. A `localStorage` change fires `storage` as a task on every other window with the same storage key, on that window's own event loop. See [Origins and storage](#origins-and-storage) for `file:` and `data:` pages.
- Storage belongs to the engine instance; sharing a `CookieJar` between `BrowserSession` instances does not share storage. Direct `StarlingEngine` renders share local storage but start a new session store and history per render.
- `RenderOptions.Roz` sets budgets for one `StarlingEngine.RenderAsync` call. Each measures only that render, so other pages in the process and earlier renders never count against it. A render that goes over one returns a `RenderError` whose `LimitExceeded` names the limit, the stage, the measured value and the allowed value. Null turns a limit off.

  | Option | Measures | Default |
  |---|---|---|
  | `MaxRenderWallTimeMs` | Milliseconds since the render started | 30,000 |
  | `MaxAllocatedBytes` | Managed bytes the render allocated, garbage included | 8 GiB |
  | `MaxDomDepth` | Deepest node in the document | 4,096 |
  | `MaxDomNodes` | Nodes in the document | 2,000,000 |

  The render checks time and allocation after each stage, and the DOM after parsing and after scripts. Allocation counts the work that runs in the render's execution context on any thread, including fetches, decoding, script, layout and paint. Runtime I/O callbacks that run outside that context do not count. A parallel task counts once it awaits or ends. Decoded pixels have their own per-page budget, described under [Current limits](#current-limits). No option limits the whole process. A host that needs a process ceiling sets the .NET runtime's `System.GC.HeapHardLimit` setting, or the `DOTNET_GCHeapHardLimit` environment variable.
- Each `<iframe>` document runs as its own window on the page's event loop. It has its own realm, timers, animation frames and `DOMContentLoaded` and `load` events, and one microtask checkpoint serves every window. The iframe element's `load` fires after the frame's own `load`. Removing a frame ends its window, so its timers and callbacks stop, and releases its realm, layout and painted surface. A frame window's `innerWidth` and `innerHeight` are its content box when it loads. Frame windows have no `indexedDB`.
- A frame paints its live document inside its content box, laid out at that size with its own style sheets, fonts, images and nested frames. Frames of any origin paint. A frame with `display: none` or an empty content box does not.
- A frame does not load a URL that it or an ancestor already shows, and frames nest at most eight deep. A page holds at most 100 frame windows and frame loads in flight, at all depths. A frame past that cap waits on its initial `about:blank` and fires no `load` until another frame window ends. A response whose `X-Frame-Options` or enforced CSP `frame-ancestors` forbids the frame does not load.
- A frame's document fetch follows at most 20 redirects with the Fetch rules, and every hop must be `http:` or `https:`. The frame takes the URL and origin of the last response, and `X-Frame-Options` and the rule against framing an ancestor apply to that URL. Frame documents and the scripts they load refuse a body over 64 MiB, and their body must arrive within the HTTP client's request timeout.
- A frame that showed a document and is then refused a load shows an empty error document with an opaque origin. Its `contentDocument` is null. A frame document fetch that fails shows the same document and fires `load`. `about:`, `data:` and `javascript:` frame URLs are not fetched, so the frame keeps its document and fires `load`.
- Removing a frame, changing its `src`, navigating the page or disposing the session aborts the frame's document fetch, and the server sees the connection close. The page's event loop waits while a parser-inserted frame fetches its document, and while any frame fetches its document's external scripts. These waits end after 10 seconds per frame load.
- A frame's document fetch runs off the script thread. Its completion runs as a task on the page's event loop. `WaitForResourceFetchesAsync` waits for frame document fetches and for the style sheets, fonts and images of frame documents. The next `AdvanceAsync` runs the frame's scripts and fires its `load`.
- Input does not reach into frames: a click on a frame targets the iframe element. Frames ignore `srcdoc` and `loading="lazy"`. A frame obeys CSP as the [Content Security Policy](#content-security-policy) section describes. Images that frame script adds after the frame loads do not load or fire events.
- An iframe's `sandbox` attribute restricts the next document the frame loads. Changing it does not affect the document already shown. A nested frame keeps every restriction of the frames that contain it.
- Without `allow-scripts`, no script runs in the frame and its scripts are not fetched. That covers inline, external and module scripts, event handler attributes, `javascript:` URLs, string timers and `document.write` scripts, including those the parent adds. `<noscript>` content is parsed as markup. The frame still renders.
- Without `allow-same-origin`, the frame has a new opaque origin. It is cross-origin to its parent and to every other frame. `document.cookie` throws `SecurityError`, `document.domain` is empty, and requests send `Origin: null`. Its `localStorage` and `sessionStorage` are private areas that end with it.
- Any sandbox makes the `document.domain` setter throw `SecurityError`. Without `allow-forms`, forms do not submit and fire no `submit` event. Without `allow-top-navigation`, setting the top window's location throws `SecurityError`. Frames never have user activation, so `allow-top-navigation-by-user-activation` does not lift that. A same-origin frame with both `allow-scripts` and `allow-same-origin` can remove its own `sandbox` attribute, as the standard allows.
- `iframe.sandbox.supports()` is true for `allow-scripts`, `allow-same-origin`, `allow-forms`, `allow-top-navigation` and `allow-top-navigation-by-user-activation`. Starling has no popups, downloads, shown dialogs, pointer lock, orientation lock or presentation, so the other keywords change nothing.
- `BroadcastChannel` messages, `navigator.locks` queues and IndexedDB databases also belong to the engine instance. Pages with the same storage key share IndexedDB databases, and an open or upgrade in one page fires `versionchange` at the others. Channels reach every live page and frame of the same origin in that engine. Locks are shared by every page and frame with the same storage key. Disposing a page, removing a frame, or replacing a frame's document closes its channels, releases its locks and drops its pending lock requests. Each page's pump thread, and any thread that disposes a page, reads and changes this shared state. A lock guards all of it. A message, lock grant, `storage` event or IndexedDB event runs script only as a task queued on the receiving window's own event loop. At most 1,024 messages wait for any one channel, and later ones are dropped, so one page cannot keep another page's pump busy.
- `navigator.storage.persisted()` and `persist()` resolve false because no store persists. `estimate()` is absent because no store has a quota.
- `window.trustedTypes` and a worker's `self.trustedTypes` create policies and trusted values. A sink that accepts a trusted value uses the value's own data, even when script replaces its `toString`. [Content Security Policy](#content-security-policy) says when a sink requires one.
- Navigation errors return `Result<PageState, RenderError>`. Cancellation throws `OperationCanceledException`. Bad arguments and missing targets throw exceptions. A call that requires a page before one is loaded throws `NoPageLoadedException`. `TypeTextAsync` throws `NoTextControlFocusedException` when no text control or editing host takes input, after it has sent the key events. Both derive from `InvalidOperationException`. `CommitCompositionAsync` and `CancelCompositionAsync` throw `InvalidOperationException` when no composition is in progress.
- Cancellation stops waiting for a session and cancels network loading. Synchronous script, layout and paint work cannot be interrupted mid-call.
- When a navigation or the script budget cancels the page's script, the callback it stops, such as an event listener, timer or animation frame, reports no uncaught error.
- A navigation token no longer controls the live page once navigation returns.
- `DisposeAsync` waits for the active call, releases the page and rejects later calls. It does not cancel that active call.
- Queries, accessibility, state, logs and pixels are detached snapshots. No mutable DOM or box tree escapes the session.
- Cookies are shared within a session. Console and network snapshots retain the latest 512 entries each across navigation. A supplied logger factory remains owned by the host.

## Current limits

This API exposes the engine's current behavior, not full browser compatibility. Input supports mouse events with held buttons and modifier keys, focus, the keyboard default actions listed above, `contenteditable` editing and input-method composition. The mouse is pointer 1 of type `mouse`. Every event that reaches the document also reaches window listeners, in capture and bubble, except `load`. Each pointer event fires before its compatibility mouse event, and `click`, `auxclick` and `contextmenu` are `PointerEvent`s. Pointer capture retargets pointer and mouse events until the last button is released. Mouse moves carry no modifier keys. A primary button release over the pressed element fires `click`. Another button fires `auxclick`, and the secondary button fires `contextmenu` after `mousedown`. Boundary events do not follow a capture target, and drag text selection is not dispatched. A `click` runs the same activation behavior whether input or a script dispatched it. Checkboxes and radio buttons toggle, submit and reset buttons fire `submit` and `reset` on their form, labels click their control and a `summary` toggles its `details`. A fragment link changes the hash and fires `hashchange` without a reload. Reset restores text values only, and `details` does not fire `toggle`. Text controls have no vertical or word caret moves. Touch is not yet wired into the session, so `ontouchstart` and the other touch handlers are absent. The caret and selection in an editing host are not painted. The window fires `pageshow` after `load` and `pagehide` before `unload`. `persisted` is always false because the session keeps no back/forward cache. Images, style sheets, CSS images and scripts that a page adds or changes after load still load. Navigation waits for the style sheets and imports that exist before the `load` event fires, whether the parser or a script added them. A sheet that a `load` handler or later script adds loads in the background and applies on a later frame once it arrives, so a slow sheet never holds `AdvanceAsync` or `RenderAsync`. A one-shot `starling render` still waits for sheets that `load` handlers add. An `<img>` follows the HTML image request model, fires `load` or `error`, and repaints when it arrives. A `loading=lazy` image waits until it nears the viewport. Eager image loads in flight hold the `load` event. The page cancels its loads when it closes. `WaitForResourceFetchesAsync` completes when the fetches started so far have finished, so a host can advance without polling. The next `AdvanceAsync` fires their `load` and `error` events. The wait ends early when its token is cancelled. A fetch ends with an error when its headers or its body take longer than the HTTP client's request timeout, 30 seconds by default, so a server that never answers cannot hold the wait open. A page fetches at most 6 images at once and caches at most 512 MiB of decoded images. It releases the least recently used ones that no element or style uses when a new image needs room. A released image that an `ImageBitmap` or canvas pattern still holds stays charged until it is freed. To find freed images the page forces a garbage collection at most once per 16 MiB of decoded images, so a load can fail while freed images wait for that collection. Parsed and inserted scripts fire `error` when their fetch fails and `load` after they run. A script that page script inserts starts its fetch at the next `AdvanceAsync` or `WaitForResourceFetchesAsync`, after the inserting script has finished setting its attributes. The fetch finishes off the script thread, but the script runs only as a task on the page's event loop, during the session call that pumps it. An `async` script runs once it arrives. Scripts with `async = false` run in insertion order. `WaitForResourceFetchesAsync` waits for these fetches, and the next `AdvanceAsync` runs the scripts. Fetch, XHR, stream, WebSocket, EventSource, worker, font, frame, lock and `BroadcastChannel` completions reach script the same way: they queue a task, and the session call that pumps the page runs it. A thread that enters a page's script runtime while another thread runs script or pumps it throws `InvalidOperationException`. A module script fires `error` when any module in its graph cannot be fetched. A module graph loads without holding the page thread. Each finished module fetch queues a task, and timers, input and rendering run while the rest of the graph loads. The script runs, and an `import()` promise settles, in the task that takes up the graph's last fetch. Style sheets fetch their `@import` rules, which apply at the import under its media, `supports()` and `layer`. A `<link>` fires `load` after its imports settle, and a failed import does not fail it. A `<style>` fires `load` once for each new sheet, after its imports settle, or `error` when an import or a nested import failed to load. An import that is ignored, such as a cycle or one past a limit, does not fail it. A `<style>` in a shadow tree fires neither. Removing a `<style>` or `<link>`, or changing a link's `href`, aborts the sheet and imports it is still loading. A sheet's relative URLs resolve against its URL after redirects. Imports nest at most 16 deep, a document fetches at most 256 imported sheets, and an import that repeats a URL of its own chain is ignored. Script cannot read or edit the rules of a sheet from another origin that CORS did not allow. A page from the network never reads `file:` URLs, whatever the element. Each subresource fetch follows redirects with the Fetch rules for its request mode and refuses a body over 64 MiB. Images decode as PNG, JPEG, WebP, GIF, BMP, ICO, CUR, SVG and, where the platform codec has it, AVIF, identified by their content. [Development](development.md) lists the codec on each OS. An icon shows its largest entry. An image over 16,777,216 pixels, or wider or taller than 16,384 pixels, decodes at a reduced size and keeps its intrinsic size for layout. Animated GIFs show their first frame only.

Background layers follow CSS Backgrounds 3 for size, position, repeat, origin, clip and attachment. A `fixed` layer stays put against the viewport as the page scrolls, and a `local` layer scrolls with its container's content. The root or `<body>` background, images included, paints the whole canvas. An inline box's images run across its line fragments as one slice; `box-decoration-break: clone` is not supported. A tiled layer costs one fill, whatever its tile count. `image-set()` in a background or mask uses the lowest resolution at or above the device scale, else the highest, among options whose `type()` the host decodes. An SVG background is drawn afresh at each tile's device size. An SVG without both `width` and `height` is sized by the CSS Images 3 default sizing algorithm, so a `viewBox`-only SVG at `auto` size is contained in the area. Gradients follow CSS Images 3 and 4, including every radial size and position form and the degenerate radial cases. Conic hard stops and the seam are antialiased per device pixel. `background-clip: text` masks each text-clipped layer, of any image and tiling, by the glyphs of the box, inline boxes included. A mask image is sized, placed and tiled like a background layer.

Border images follow CSS Backgrounds 3 §6. The source can be a URL image, an SVG, any gradient or `image-set()`. A gradient takes the size of the border image area, which `border-image-outset` extends past the border box. The slices stretch, repeat, round or space into the nine regions, and `fill` paints the middle. `border-radius` does not clip the image. Once the image has loaded it replaces the border; until then, or if it fails, the border paints. A `border-style` of `none` makes the border width 0, so a number `border-image-width` paints nothing. `border-image-slice`, `-width` and `-outset` transition per side. A `display: inline` box paints its border, not its border image.

List markers follow CSS Lists 3 §3 and use Chrome's geometry. Any `display: list-item` box gets a marker, which sits outside the box's children, so it never takes part in block or inline flow. An `outside` marker hangs before the content edge on the first line's baseline and takes no inline space. An `inside` marker indents the first line by the marker's width. `disc`, `circle` and `square` paint as shapes sized from the font's ascent; other types render the `list-item` counter through the counter style, including `@counter-style` rules. A loaded `list-style-image` replaces the type: a URL at its natural size, a gradient as a 1em square. While the image is loading or after it fails, the type shows. `::marker` accepts color, font, white-space, direction, unicode-bidi and `content`; its other declarations are ignored. `content` on `::marker` replaces the marker, and `content: none` removes it. Counters follow CSS Lists 3 §4: `counter-reset`, `counter-increment` and `counter-set` apply in document order with sibling scoping, and `counter()` and `counters()` render in `content`. `<ol start>`, `<ol reversed>` and `<li value>` set the `list-item` counter. A DOM change whose rebuilt boxes read a counter rebuilds the whole box tree, because the rebuilt part cannot see the counters before it. A marker is not clipped by its item's `overflow`.

Root and nested scroll offsets affect paint and hit testing, not layout. A device scale change also needs only paint. `AdvanceAsync` still runs scroll listeners, intersection observers and animation callbacks. It rebuilds layout if they change layout inputs.

Script reads geometry in viewport coordinates. `getBoundingClientRect`, `getClientRects`, `Range` rects, `MouseEvent.offsetX` and `elementFromPoint` account for the document scroll and for the scroll containers around a box. A `position: fixed` box does not move when the document scrolls, and a stuck sticky box reports where it is stuck. Overflow does not clip client rects. A `display: inline` element has one rect per line, and a `display: none` element has none. A text range has one rect per line that covers only the selected characters, as tall as the font's content area. `offsetTop` and `offsetLeft` do not change with scrolling, and the offset, client and scroll sizes are whole pixels. Client rects are the bounding boxes of each fragment after the transforms of the box and its ancestors, including 3D transforms seen through a parent's `perspective`, and they follow running animations as paint shows them. `getBoxQuads` returns the transformed corners of each fragment's margin, border, padding or content box, relative to the viewport or to another node. `elementFromPoint`, `elementsFromPoint` and `MouseEvent.offsetX` map the point back through transforms. `scrollIntoView` scrolls a transformed box's bounding box into view, and `scrollWidth` and `scrollHeight` include transformed descendants. `offset*`, `client*` and `ResizeObserver` sizes ignore transforms. An absolutely positioned box ignores the scroll offset and clip of every ancestor between it and its containing block, and a `position: fixed` box anchored to the viewport ignores all of them. Paint, hit testing and script geometry apply the same rule. Paint cannot lift such a box out of an ancestor that paints as a group, such as one with `opacity`, a `filter`, a mask, a `clip-path` or blended content, so there it stays inside the clips around that ancestor.

Intersection observers run in the rendering step of each frame, for the page and its frames. The root is the viewport, an element or a document. An element root that clips its content uses its padding box. `rootMargin` takes one to four absolute lengths or percentages of the root size. Every ancestor that clips content between the target and the root clips the target, following the containing block chain, so an absolutely positioned target skips clipping ancestors that are not positioned. A target that only touches the root edge is intersecting. An observer notifies on `observe`, and again when the target crosses a threshold or starts or stops intersecting. Observers do no work in a frame where layout, scroll offsets and the viewport size are unchanged and no target is new. Targets map through the transforms of their ancestors. `scrollMargin` takes the same values as `rootMargin` and grows the clip of every scroll container between the target and the root. An invalid value throws a `SyntaxError`.

After a scroll, `AdvanceAsync` checks the last position supplied by `MoveAsync`. When a different element moves under the pointer, the session sends the pointer and mouse boundary events (`over`, `out`, `enter` and `leave`), without sending `pointermove` or `mousemove`. Scroll and pointer moves skip layout when no selector can distinguish the old and new hover states and event handlers leave layout inputs unchanged.

Entering or leaving a text-only inline link styled with `.menu a:hover { text-decoration: underline }` can repaint the underline using the existing layout. `NeedsRenderAsync` still marks the frame dirty. The session rebuilds layout if hover changes geometry, affects another element, or a handler changes layout inputs. More complex decoration rules can also trigger layout.

A primary-button press that the page does not cancel at `mousedown` focuses the nearest focusable element at or above the hit element. A press with no focusable element there blurs the focused element. A click on a label focuses its control, which then gets a trusted `click`. Removing the focused element, or an ancestor of it, moves focus to the body without `blur`. `AdvanceAsync` blurs a focused element that has become disabled, inert or unrendered, and fires `blur` and `focusout` for it.

Focus, mouse button and key input rebuild layout. The first advance after a load also rebuilds layout unless input already did so. The load's own layout samples no animation. The load records each element's style as the value transitions start from, so a style change before the first advance can transition.

## Content Security Policy

A page obeys the `Content-Security-Policy` and `Content-Security-Policy-Report-Only` headers of its response. A `<meta http-equiv>` policy in `<head>` applies to the content after it. It ignores `frame-ancestors`, `sandbox` and `report-uri`.

- Fetch directives and the `default-src` fallback apply to images, scripts, module imports, style sheets, fonts, preloads, frames, workers, `fetch`, XHR, `EventSource` and WebSockets. Each redirect is checked again. A host-source that names an IPv4 address, such as `http://127.0.0.1:8080`, matches that address only. A violation names the URL the page requested, not a redirect target.
- Inline scripts, event handler attributes, `javascript:` URLs, `<style>` elements and `style` attributes obey `script-src` and `style-src`. Nonces, hashes, `'strict-dynamic'` and `'unsafe-hashes'` work. A header policy hides `nonce` attributes.
- `eval`, `new Function`, string timers and WebAssembly compilation need `'unsafe-eval'`. WebAssembly also accepts `'wasm-unsafe-eval'`. While an enforced policy requires Trusted Types, `eval` and `new Function` also accept `'trusted-types-eval'`.
- `base-uri`, `form-action` and `frame-ancestors` apply. An enforced `frame-ancestors` overrides `X-Frame-Options`.
- A frame's `frame-ancestors` and `sandbox` come from its final response, after redirects. An enforced `sandbox` directive adds its sandboxing flags to the frame's. A frame that CSP blocks shows an error document and fires `load`.
- Each violation fires `securitypolicyviolation` at the element when it is connected, else at the document. The sample is filled only with `'report-sample'`, except that a Trusted Types violation always has one. A report-only policy reports and blocks nothing.
- An about:blank frame and data: and blob: workers copy their creator's policies. Every other frame and worker uses the policies of its own response.

### Trusted Types

`require-trusted-types-for 'script'` makes each injection sink refuse a plain string. A sink takes a value of its own trusted type, or a string that the `default` policy converts. Otherwise it throws `TypeError` and reports a violation. The sample is the sink name, `|` and the first 40 characters of the string.

| Sink | Required type |
|---|---|
| `innerHTML`, `outerHTML`, `insertAdjacentHTML`, `setHTMLUnsafe`, `document.write`, `writeln`, `DOMParser.parseFromString`, `Document.parseHTMLUnsafe`, `Range.createContextualFragment`, `iframe.srcdoc`, the value of `execCommand('insertHTML')` | `TrustedHTML` |
| `script` `text`, `textContent` and `innerText`, event handler attributes, `eval`, `new Function`, string timers, `javascript:` URLs | `TrustedScript` |
| `script.src`, SVG `script` `href`, `new Worker()`, `importScripts()` | `TrustedScriptURL` |

- A sink attribute is checked however script sets it: `setAttribute`, `setAttributeNS`, `setAttributeNode`, `attributes.setNamedItem`, or an `Attr`'s `value`, `nodeValue` or `textContent`. `trustedTypes.getAttributeType()` and `getPropertyType()` read the same table.
- `eval` and `new Function` throw `EvalError` instead of `TypeError`. So does a `default` policy that changes their code. String timers are checked when they start.
- The `default` policy may rewrite a `javascript:` URL. A refused one does not run.
- An inline `script` runs the text that the parser or a checked setter gave it. Text that script changed some other way, such as by adding a text node, passes the check again before it runs.
- While the `default` policy runs, a sink that its callback uses acts as if there were no `default` policy.
- `trusted-types` limits the names that `createPolicy` accepts. `*` allows any name and `'none'` allows none. A name used twice needs `'allow-duplicates'`, and a second `default` policy always throws `TypeError`.
- A dedicated worker enforces the Trusted Types directives of its own policies. It fires no violation events.

Starling does not send reports to `report-uri` or `report-to`. It ignores `sandbox` on a top-level page.

This is not a sandbox for hostile content. The embedding host must set its own content and network trust policy. An email client must not treat page rendering as HTML sanitization.

## Check the API

```bash
dotnet test tests/Starling.Engine.Tests --filter FullyQualifiedName~PageSessionTests
```

These tests use disposable files and loopback HTTP fixtures. For demo-site checks, use the [Aspire HTTP harness](development.md#run-a-demo-through-http). The Todo page can exercise text edits and captures. The Animations page can exercise frame advances and pause/resume clicks.
