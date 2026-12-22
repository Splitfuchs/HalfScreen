# HalfScreen

**Use one ultrawide monitor like two or three – without splitting it into virtual displays.**

HalfScreen is a small Windows 11 tray app. Click *Maximize* and the window fills only its half (or zone) of the screen. Games in windowed mode are moved borderless into their zone, and the taskbar gets out of the way while you play.

🇩🇪 [Deutsche Beschreibung](README.de.md)

![Settings window](docs/settings-en.png)

## Features

- **Maximize = zone.** The normal maximize button fills the zone the window is in. "Restore" brings back the old size.
- **Games.** Windowed games are detected automatically (Steam, Epic, Riot, EA, Ubisoft, GOG, Xbox …), lose their frame and fill their zone. Per-game rules are available.
- **Gaming mode.** Hides the taskbar completely while the game is in the foreground and restores it afterwards, even after a crash.
- **Cursor lock.** Keeps the mouse inside the game. Alt+Tab releases it.
- **Start menu follows the mouse** (optional, requires [Open-Shell](https://github.com/Open-Shell/Open-Shell-Menu)). The built-in Windows 11 start menu cannot be moved.
- **Free zones and hotkeys.** Halves, thirds, large center, or your own widths.
- English and German user interface.

| Default hotkey | Action |
|---|---|
| Ctrl+Alt+1 / 2 / 3 | Move the active window to zone 1 / 2 / 3 |
| Ctrl+Alt+← / → | Move it one zone left / right |
| Ctrl+Alt+B | Toggle borderless |
| Ctrl+Alt+L | Toggle cursor lock |
| Ctrl+Alt+G | Toggle gaming mode |

HalfScreen does not snap windows while dragging. [PowerToys FancyZones](https://learn.microsoft.com/windows/powertoys/fancyzones) does that well, and the two work side by side.

## Installation

1. Install the [.NET 8 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0).
2. Download `HalfScreen.exe` from the *Releases* page, or build it yourself (see below).
3. Start it. Double-click the tray icon to open the settings, where you can also turn on *Start with Windows*.

The program is not code-signed, so Windows SmartScreen may show a warning.

Settings are stored in `%APPDATA%\HalfScreen\config.json`. To uninstall, turn off *Start with Windows*, exit HalfScreen and delete the EXE and that folder.

**Programs running as administrator** can only be moved if HalfScreen runs as administrator too. If you need that, create a scheduled task named `HalfScreen` that runs at logon with highest privileges, and keep the EXE in a folder only administrators can write to, such as `C:\Program Files\HalfScreen`.

## Known limits

- **FreeSync / G-Sync does not work in a half-width window.** This is not something HalfScreen can fix: Windows composes such a window together with the desktop instead of showing it directly. Measured on a 5120×1440 monitor with a Radeon RX 7900 XTX, at 120 and 240 Hz, with and without HDR. Windows covering the whole monitor were not affected. Results from other hardware are very welcome.
- Games must run in **windowed mode**. Exclusive fullscreen and full-monitor borderless windows are left alone.
- For apps based on Chromium (Chrome, Discord, Steam …), maximizing again brings back the old size, because these apps ignore size changes while maximized.
- So far it has been tested on **one PC only**: Windows 11, 5120×1440, 125 % scaling, single monitor. Other setups may have bugs. Please report them.

## Does it touch my games?

HalfScreen does not inject code, install drivers or read game memory. It uses regular Windows functions from outside: `SetWinEventHook` (out of context), `SetWindowPos`, `SetWindowLongPtr` (to remove the frame), `RegisterHotKey` and `ClipCursor`. Game detection only reads program paths from the system's process list.

It has been used with League of Legends and Teamfight Tactics (Riot Vanguard) without problems. That is **no guarantee**: anti-cheat rules can change and this project is not affiliated with any game or anti-cheat vendor. Use it at your own risk.

## Building

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). There are no other dependencies.

```powershell
dotnet publish src/HalfScreen.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o app
```

## Contributing

Bug reports, test results from other monitors, and pull requests are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE)
