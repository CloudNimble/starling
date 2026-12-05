# Agent: plot the Blazor Interactive Server input-event fix

You are in **CloudNimble's fork** of Starling (`D:\GitHub\starling`, origin `CloudNimble/starling`, upstream `voltern-org/starling`).

Do **not** start from Playwright or `Microsoft.AspNetCore.Components.Testing`. The host is Kestrel + Blazor Interactive Server. The client is `Starling.Engine` `PageSession`.

## Goal

Make `PageSession.TypeTextAsync` / `ClickAsync` produce DOM events that **Blazor's `blazor.web.js` EventDelegator** sees, so a live circuit gets `DispatchEvent` over SignalR.

Acceptance is the harness in `repros/blazor-interactive-server`:

```bash
dotnet run --project repros/blazor-interactive-server/CircuitPrototype.csproj -c Debug
```

Exit 0 when:

1. Server logs `CIRCUIT OPENED` (already green on Starling.Engine 0.5.0).
2. After `TypeTextAsync("ap")`, `QueryAsync("input")` has `Value == "ap"`.
3. Hub shows an inbound UI event (not only `OnRenderCompleted` / `EndInvokeJSFromDotNet`).
4. `QueryAsync("[data-option]")` includes Apple and Apricot.
5. `ClickAsync("[data-option='Apple']")` then `[data-selected]` contains `Apple`.

## What is already proven (do not re-diagnose hosting)

- `blazor.web.js` loads (246 KB) if static web assets are on (`Development` / `UseStaticWebAssets`).
- `POST /_blazor/negotiate` → 200.
- WebSocket `101`; Starling console: `WebSocket connected to ws://…/_blazor?id=…`.
- `CircuitHandler.OnCircuitOpenedAsync` fires. Render batches 2–4 complete. JS interop **.NET → JS** works (`attachWebRendererInterop`, page title, navigation interception).
- `NavigateAsync` returns **before** the circuit handshake finishes. Pump `AdvanceAsync` **and** `Task.Delay` (wall clock). Circuit opened on pump 2.
- `TypeTextAsync("ap")` does **not** throw, but input `value` stays empty. No `DispatchEvent` on the hub. Inbound 2→7 is server-initiated JS interop.

## Where to look in this repo

Start with `PageSession` input (partials next to `src/Starling.Engine/PageSession.cs`): `TypeTextAsync`, `FocusAsync`, `ClickAsync`, `beforeinput` / `input` / `keydown` / `keyup`, click at (0,0).

Then how script sees those events: document-level listeners, `event.target`, bubbling, trusted flag. Blazor stores handlers as `_blazorEvents_*` and listens on `document`.

`docs/page-session.md` already says selector clicks send mouse events at (0,0) without scrolling into view — that is part of the miss.

WebSocket message pumping after navigate is **good enough** on 0.5.0 if you yield real time. Do not spend the plot on “open the circuit”; it opens. Spend it on **DOM events → Blazor EventDelegator**.

## How to work

```bash
git fetch upstream
git checkout -b fix/blazor-input-events upstream/main
```

Keep `repros/blazor-interactive-server` as the acceptance harness (or run the copy at `D:\GitHub\Breakdance\prototypes\BlazorStarlingCircuit`).

Do not add Playwright. Do not add Chromium.

Issue on upstream (fill in number after create): see `voltern-org/starling` issues titled around Blazor Interactive Server / TypeTextAsync.

## Deliverable from this agent

A written plot: files to change, event sequence Blazor needs, failing unit test in Starling if one exists or should be added, and a patch sketch. Then implement if the plot is solid.
