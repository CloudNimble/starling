# Starling × Blazor Interactive Server — prototype report

Result: FAIL

## Circuit probe (server)

- Opened: 1 (335UTyD2pzxBEMr3ghy3FhmS9VIukpiN0Kvp5hFuMcg)
- Closed: 0
- Inbound activities: 7

## Driver log

```
SSR GET http://127.0.0.1:65234
SSR length=3953 has-typeahead=True has-blazor-script=True
GET _framework/blazor.web.js status=200 bytes=246229
CIRCUITS before Starling opened=0 inbound=0
STARLING NavigateAsync
NAVIGATED url=http://127.0.0.1:65234/ title=Circuit prototype
pump 1 circuits=0 inbound=0 console=2
  CONSOLE PageConsoleEntry { Timestamp = 12/5/2026 11:16:47 PM +00:00, Level = Information, Message = [Info] [2026-12-05T23:16:46.726Z] Information: Normalizing '_blazor' to 'http://127.0.0.1:65234/_blazor'. }
  CONSOLE PageConsoleEntry { Timestamp = 12/5/2026 11:16:47 PM +00:00, Level = Information, Message = [Info] [2026-12-05T23:16:46.726Z] Information: WebSocket connected to ws://127.0.0.1:65234/_blazor?id=UwBNWbGwitkFhs0pAbxbKw. }
CIRCUIT after 2 pumps opened=1 inbound=2
DUMP after-load console=2 network=1
  CONSOLE PageConsoleEntry { Timestamp = 12/5/2026 11:16:47 PM +00:00, Level = Information, Message = [Info] [2026-12-05T23:16:46.726Z] Information: Normalizing '_blazor' to 'http://127.0.0.1:65234/_blazor'. }
  CONSOLE PageConsoleEntry { Timestamp = 12/5/2026 11:16:47 PM +00:00, Level = Information, Message = [Info] [2026-12-05T23:16:46.726Z] Information: WebSocket connected to ws://127.0.0.1:65234/_blazor?id=UwBNWbGwitkFhs0pAbxbKw. }
  NET PageNetworkEntry { Url = http://127.0.0.1:65234/, Method = GET, StatusCode = 200, Duration = 00:00:00.0117699, Error =  }
INPUTS 1
  <input id=> value= text=
CLICK input then FOCUS then TYPE ap
INPUT after type value= inbound 2->7
OPTIONS after type 0
DUMP after-type console=2 network=1
  CONSOLE PageConsoleEntry { Timestamp = 12/5/2026 11:16:47 PM +00:00, Level = Information, Message = [Info] [2026-12-05T23:16:46.726Z] Information: Normalizing '_blazor' to 'http://127.0.0.1:65234/_blazor'. }
  CONSOLE PageConsoleEntry { Timestamp = 12/5/2026 11:16:47 PM +00:00, Level = Information, Message = [Info] [2026-12-05T23:16:46.726Z] Information: WebSocket connected to ws://127.0.0.1:65234/_blazor?id=UwBNWbGwitkFhs0pAbxbKw. }
  NET PageNetworkEntry { Url = http://127.0.0.1:65234/, Method = GET, StatusCode = 200, Duration = 00:00:00.0117699, Error =  }
NO OPTIONS after typing. Circuit may be open but input did not reach the component.
```

## What this means for a Starling PR

A circuit opened, but typing/clicking did not update the typeahead DOM.
Likely Starling gaps to PR:
- `input` / `beforeinput` events vs Blazor `@oninput`
- Click targeting (`ClickAsync` sends events at 0,0 of the first match)
- DOM patches from Blazor's render batch not applied
