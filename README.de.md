# HalfScreen

**Ein Ultrawide-Monitor wie zwei oder drei – ohne ihn in virtuelle Bildschirme zu teilen.**

HalfScreen ist ein kleines Tray-Programm für Windows 11. Ein Klick auf *Maximieren* füllt nur die Hälfte (oder Zone), in der das Fenster liegt. Spiele im Fenstermodus kommen randlos in ihre Zone, und die Taskleiste verschwindet, solange du spielst.

🇬🇧 [English description](README.md)

![Einstellungen](docs/settings-de.png)

## Funktionen

- **Maximieren = Zone.** Der normale Maximieren-Knopf füllt die Zone, in der das Fenster liegt. „Wiederherstellen“ bringt die alte Größe zurück.
- **Spiele.** Spiele im Fenstermodus werden automatisch erkannt (Steam, Epic, Riot, EA, Ubisoft, GOG, Xbox …), verlieren den Rahmen und füllen ihre Zone. Eigene Regeln pro Spiel sind möglich.
- **Gaming-Modus.** Versteckt die Taskleiste komplett, solange das Spiel im Vordergrund ist, und stellt sie danach wieder her, auch nach einem Absturz.
- **Cursor-Lock.** Hält die Maus im Spiel. Alt+Tab gibt sie frei.
- **Startmenü folgt der Maus** (optional, braucht [Open-Shell](https://github.com/Open-Shell/Open-Shell-Menu)). Das eingebaute Startmenü von Windows 11 lässt sich nicht verschieben.
- **Freie Zonen und Tastenkürzel.** Hälften, Drittel, große Mitte oder eigene Breiten.
- Oberfläche auf Deutsch und Englisch.

| Kürzel (Standard) | Aktion |
|---|---|
| Strg+Alt+1 / 2 / 3 | Aktives Fenster in Zone 1 / 2 / 3 |
| Strg+Alt+← / → | Eine Zone nach links / rechts |
| Strg+Alt+B | Randlos an/aus |
| Strg+Alt+L | Cursor-Lock an/aus |
| Strg+Alt+G | Gaming-Modus an/aus |

Einrasten beim Ziehen macht HalfScreen nicht. Das kann [PowerToys FancyZones](https://learn.microsoft.com/windows/powertoys/fancyzones) gut, und beide laufen problemlos nebeneinander.

## Installation

1. [.NET 8 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0) installieren.
2. `HalfScreen.exe` von der Seite *Releases* laden oder selbst bauen (siehe unten).
3. Starten. Ein Doppelklick auf das Tray-Symbol öffnet die Einstellungen, dort gibt es auch *Mit Windows starten*.

Das Programm ist nicht signiert, deshalb kann Windows SmartScreen warnen.

Die Einstellungen liegen in `%APPDATA%\HalfScreen\config.json`. Zum Entfernen *Mit Windows starten* ausschalten, HalfScreen beenden und die EXE sowie diesen Ordner löschen.

**Programme mit Administratorrechten** lassen sich nur verschieben, wenn auch HalfScreen als Administrator läuft. Wer das braucht, legt eine geplante Aufgabe namens `HalfScreen` an (bei Anmeldung, höchste Rechte) und speichert die EXE in einem Ordner, in den nur Administratoren schreiben dürfen, z. B. `C:\Program Files\HalfScreen`.

## Bekannte Grenzen

- **FreeSync / G-Sync funktioniert in einem halb breiten Fenster nicht.** Das kann HalfScreen nicht beheben: Windows setzt so ein Fenster mit dem Desktop zusammen, statt es direkt anzuzeigen. Gemessen mit 5120×1440 und einer Radeon RX 7900 XTX bei 120 und 240 Hz, mit und ohne HDR. Fenster über den ganzen Monitor waren nicht betroffen. Messungen mit anderer Hardware sind sehr willkommen.
- Spiele müssen im **Fenstermodus** laufen. Echtes Vollbild und randlose Fenster über den ganzen Monitor bleiben unberührt.
- Bei Programmen auf Chromium-Basis (Chrome, Discord, Steam …) bringt erneutes Maximieren die alte Größe zurück, weil sie Größenänderungen im maximierten Zustand ignorieren.
- Bisher nur auf **einem einzigen PC** getestet: Windows 11, 5120×1440, 125 % Skalierung, ein Monitor. Woanders kann es Fehler geben, bitte melden.

## Greift es in Spiele ein?

HalfScreen schleust keinen Code ein, installiert keine Treiber und liest keinen Spielspeicher. Es nutzt normale Windows-Funktionen von außen: `SetWinEventHook` (out of context), `SetWindowPos`, `SetWindowLongPtr` (Rahmen entfernen), `RegisterHotKey` und `ClipCursor`. Die Spielerkennung liest nur Programmpfade aus der Prozessliste des Systems.

Mit League of Legends und Teamfight Tactics (Riot Vanguard) lief es bisher ohne Probleme. Das ist **keine Garantie**: Anti-Cheat-Regeln können sich ändern, und das Projekt steht in keiner Verbindung zu Spiele- oder Anti-Cheat-Herstellern. Nutzung auf eigenes Risiko.

## Selbst bauen

Nötig ist nur das [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
dotnet publish src/HalfScreen.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o app
```

## Mitmachen

Fehlermeldungen, Testergebnisse von anderen Monitoren und Pull Requests sind willkommen, siehe [CONTRIBUTING.md](CONTRIBUTING.md).

## Lizenz

[MIT](LICENSE)
