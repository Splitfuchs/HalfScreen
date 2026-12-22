# Contributing

Issues and pull requests are welcome in English or German.

## Reporting a bug

Turn on *Write a log file* in the settings, reproduce the problem and attach the relevant lines of `halfscreen.log` (next to `config.json`). The log contains program names and may contain your Windows user name, so check it before posting.

## Ground rules

- No code injection, no global hooks that load a DLL into other processes, no drivers, no access to game memory.
- No telemetry and no network access.
- Everything HalfScreen changes in Windows (taskbar, cursor, window frames) must be undone on exit.
- Test maximizing with a normal app **and** a Chromium app such as Discord or Chrome. They take different code paths.

## Code overview

Code comments and log messages are currently in German. Translating them is a welcome contribution. New comments may be in English.

| File | Purpose |
|---|---|
| `Program.cs` | Entry point, tray icon, wiring |
| `WindowManager.cs` | Window events, maximize to zone, game placement |
| `Zones.cs` | Zone geometry |
| `GameDetector.cs` | Detects games by folder and the Windows game list |
| `GamingMode.cs` | Hides and restores the taskbar |
| `CursorLock.cs` | Keeps the mouse inside a window |
| `StartMenuMover.cs` | Opens Open-Shell's menu in the zone with the mouse |
| `HotkeyManager.cs` | Global hotkeys |
| `SettingsForm.cs`, `Config.cs` | Settings window and `config.json` |
| `Autostart.cs`, `L.cs`, `Native.cs` | Start with Windows, translations, Windows API |

User-visible text goes through `L.T("Deutsch", "English")`.
