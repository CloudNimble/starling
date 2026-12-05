# Blazor Interactive Server × Starling prototype

Kestrel hosts a Blazor Web App with **Interactive Server** typeahead.
`Starling.Engine` `PageSession` loads that loopback URL, pumps time, types, clicks, and
the host's `CircuitHandler` reports whether a SignalR circuit actually opened.

This is the missing layer above `BlazorWebAppBreakdanceTestBase` + `TestServer`:
real TCP, real `blazor.web.js`, real circuit.

```bash
dotnet run --project prototypes/BlazorStarlingCircuit/CircuitPrototype.csproj -c Debug
```

Exit 0 = circuit opened **and** typeahead selected Apple.
Exit 1 = see `GAPS.md` / `STARLING-PR.md` and `artifacts/`.

**Current result (Starling.Engine 0.5.0):** the SignalR circuit **opens**. `TypeTextAsync` / `ClickAsync` do not produce Blazor `DispatchEvent`s, so the typeahead never filters. That is a Starling DOM-event gap, not a Breakdance hosting gap.

`--keep-alive` leaves Kestrel running after the driver finishes.

No Playwright. No `Microsoft.AspNetCore.Components.Testing`.
