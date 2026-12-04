# Uno Platform browser sample

A small Uno Platform browser shell over `PageSession`. It has back, forward, reload or stop, and an address bar. It targets `net11.0-desktop`, Uno's Skia desktop target. It has been run on macOS only.

## Run

The root [global.json](../../global.json) pins Uno.Sdk 7.0.22 under `msbuild-sdks`. No workload is needed. Run from this folder:

```bash
dotnet run -c Release
```

A Debug build adds the Uno Studio toolbar in the top left corner. It sits over the back and forward buttons. Drag it aside.

## Limits

- Pages render at one device pixel per CSS pixel.
- The host advances and paints the whole page on a timer. While frames stay the same, it slows to one frame a second.

## Agent tools

Uno Platform offers two Model Context Protocol (MCP) servers. The docs server searches the Uno docs. The app server drives a running Uno app. To add both to Claude Code:

```bash
claude mcp add --scope user --transport http uno https://mcp.platform.uno/v1
claude mcp add --scope user --transport stdio "uno-app" -- dotnet dnx -y uno.devserver --mcp-app
```

The app server needs you to sign in to an Uno Platform account. Point it at `UnoBrowser.slnx` in this folder as its solution.
