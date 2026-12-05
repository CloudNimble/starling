# Starling PR plot: Blazor Interactive Server circuits

Repro: `dotnet run --project prototypes/BlazorStarlingCircuit/CircuitPrototype.csproj -c Debug`

Host: Kestrel on loopback, Blazor Web App, global Interactive Server, typeahead with `@oninput` / `@onclick`.
Driver: `Starling.Engine` 0.5.0 `PageSession` (not Playwright, not `Microsoft.AspNetCore.Components.Testing`).
Proof of circuit: `CircuitHandler.OnCircuitOpenedAsync` on the server.

## What already works

1. SSR HTML includes the typeahead and `<script src="_framework/blazor.web.js">`.
2. Starling fetches `blazor.web.js` (~246 KB).
3. SignalR negotiate: `POST /_blazor/negotiate?negotiateVersion=1` → 200.
4. WebSocket: Starling console logs `WebSocket connected to ws://127.0.0.1:.../_blazor?id=...`.
5. Server: `Created circuit …`, `Circuit initialization succeeded`, `CIRCUIT OPENED`.
6. Render batches 2–4 send to the client; `OnRenderCompleted` and `EndInvokeJSFromDotNet` succeed (`attachWebRendererInterop`, page title, navigation interception).

So `blazor.web.js` runs, the circuit exists, and JS interop **from .NET to JS** works.

## What fails

After `FocusAsync("input")` + `TypeTextAsync("ap")` (does not throw):

- Input `value` is still empty.
- No `[data-option]` nodes.
- Inbound `CircuitHandler` count goes 2 → 7 from **server-initiated** JS interop, not from `DispatchEvent`.
- No hub invocation targeting Blazor's event dispatcher (no click/input from the page).

Typing never becomes a Blazor UI event. The typeahead debounce never runs.

## Proposed Starling work

Blazor's `EventDelegator` listens on the document for `input`, `click`, `change`, etc., and stores handlers as `_blazorEvents_*` expandos. `PageSession.TypeTextAsync` / `ClickAsync` must dispatch **DOM events those listeners see**, on the focused/hit element, bubbling to `document`.

Concrete checks in Starling:

1. After `TypeTextAsync`, `input.value` is `"ap"` **and** an `input` event fires on that element with `target` = the combobox.
2. `document` listeners registered by `blazor.web.js` run (then SignalR will show `DispatchEvent` / similar on the hub).
3. `ClickAsync(selector)` uses the element's box, not `(0,0)` of the first match without scrolling (documented limitation in `page-session.md`).
4. Keep pumping WebSocket frames after `NavigateAsync` returns; the circuit handshake is not part of document load. (`AdvanceAsync` + real I/O is enough on 0.5.0 if you yield wall-clock time.)

## Non-goals for that PR

- Chromium / Playwright / CDP (Starling's own roadmap already lists CDP later).
- A scriptable `starling` CLI for clicks (`render`/`browse`/`tokenize` only; `parse`/`style`/`layout`/`js` are stubs). `PageSession` is the right API.

## Harness

This prototype is the acceptance test: circuit opens (already green) and `[data-selected]` becomes `Apple` after type + click (still red).
