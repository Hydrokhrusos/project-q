# Project Q

An oldschool arena shooter prototype built as a Godot 4.6 .NET project with a small dependency-free Node signaling, relay, and server-browser service.

## Requirements

- Godot 4.6.2 .NET
- .NET SDK compatible with Godot 4.6 .NET
- Node.js 20+
- Godot WebRTC native extension for desktop WebRTC support

This workspace currently includes the source project and Node relay/browser service. Godot and the .NET SDK must be installed locally to run the game from the editor.

## Run The Relay And Browser Service

```powershell
cd server
npm test
npm start
```

The default relay URL used by the game is `ws://127.0.0.1:7777`.

## Run The Game

Open `game/project.godot` in Godot 4.6.2 .NET and run the project.

Or use the built Windows artifact:

```powershell
.\build\ProjectQ.exe
```

The packaged build is available at `dist/ProjectQ-windows-debug.zip`.

To rebuild from source after the toolchain has been installed:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\build-windows.ps1
```

Main menu actions:

- `Quick Offline`: starts a local match with bots.
- `Host Server`: registers a public or listed-private server and starts a host-authoritative match.
- `Refresh`: loads server browser entries from the relay service.
- `Join Code`: joins by server code.
- `Quit`: exits the game.
- Resolution, fullscreen, and mouse sensitivity can be changed before starting or joining a match.
- Press `Escape` in-game to open a live settings menu. Offline matches pause; multiplayer matches keep the room alive while your player idles.
- Settings are saved to Godot's `user://settings.cfg` and restored on launch.

Private servers are listed as locked entries in the browser but require the server code to join.

## Gameplay

- Rocket launcher only.
- 25 frag default.
- 8 minute default time limit.
- Quake-style acceleration, air control, bunnyhop-friendly jump timing, rocket jumping, and a horizontal speed cap to keep traversal readable.
- Bots submit the same movement and fire commands as human players.
- HUD includes local HP, movement speed, leaders, hold-tab scoreboard, enemy HP counters, hitmarkers, damage flash, a first-person rocket launcher viewmodel, and overlapping CC0 rocket/hit/explosion/death sounds.
- Visible players use distinct palette colors, and self splash damage is reduced so rocket jumps are less punishing.
- Raised arena boundaries and automatic out-of-bounds recovery keep rocket jumps inside the playable space.
- Matches show a win screen when the frag or time limit is reached.

## Audio Credits

Rocket, explosion, hitmarker, and death sounds are selected from **50 CC0 Sci-Fi SFX** by rubberduck on OpenGameArt.

Source: https://opengameart.org/content/50-cc0-sci-fi-sfx

License: CC0

## Notes

The relay service is intentionally dependency-free so it can be run immediately with Node. WebRTC is attempted first by the client transport when the Godot WebRTC classes are available; WebSocket relay is used as the compatibility fallback so players do not need manual port forwarding.
