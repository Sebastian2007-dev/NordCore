# NordCore

NordCore soll das Modding von Skyrim Special Edition / Anniversary Edition so zugänglich machen wie bei Minecraft: installieren, Mods auswählen, spielen.

**Status:** Phase 3, in Arbeit. NordCore findet Skyrim bei Steam und GOG oder über einen selbst gewählten Ordner und erkennt, ob es LE, SE oder AE ist. Es startet das Spiel, bietet die Grafikoptionen des Bethesda-Launchers und verwaltet Profile mit eigenen Einstellungen, Plugin-Listen und auf Wunsch eigenen Spielständen. Einfache Mods lassen sich als ZIP, 7z oder RAR importieren, je Profil an- und ausschalten und restlos entfernen. Auswahl-Installer (FOMOD) mit Bildern werden unterstützt, SKSE und die Address Library richtet NordCore nach dem Download selbst ein und erkennt SKSE-Mods, die nicht zur Spielversion passen. Mods lassen sich neu installieren, auch mit geänderter Auswahl oder einer neuen Version. Animationen baut NordCore im Hintergrund mit [Pandora](https://github.com/Monitor221hz/Pandora-Behaviour-Engine-Plus), Körper und Kleidung in der gewählten Form mit [BodySlide](https://github.com/ousnius/BodySlide-and-Outfit-Studio). Die Ladereihenfolge der Plugins sortiert es selbst nach den Regeln des [LOOT-Projekts](https://loot.github.io/) und nennt bekannte Probleme. Nach dem Spielen zeigt ein Bericht, was SKSE geladen hat, und sammelt bei Abstürzen Hinweise. Vor dem Start mit geänderten Mods sichert NordCore die Spielstände. Mit einem Nexus-Konto nimmt NordCore Downloads direkt von der Webseite an und sucht nach Updates. Mod-Listen lassen sich als Datei mit anderen teilen. ENB richtet es nach dem Download von der offiziellen Seite ein. Die Oberfläche gibt es bisher nur auf Deutsch, Englisch ist geplant. GOG ist bisher nicht mit einer echten GOG-Installation getestet.

## Bauen und starten

Voraussetzungen: Windows und das [.NET 10 SDK](https://dotnet.microsoft.com/download).

Am einfachsten per Doppelklick auf `dev.bat`. Oder in der Konsole:

```
dev.bat          bauen und starten
dev.bat test     nur die Tests
```

## Aufbau

| Ordner | Inhalt |
|---|---|
| `src/NordCore.App` | Desktop-Oberfläche (WPF) |
| `src/NordCore.Core` | Logik ohne Oberfläche |
| `tests/NordCore.Core.Tests` | Automatisierte Tests |
| `docs` | Entscheidungen und Entwicklungslog |

## Dokumente

- [Entwicklungsplan](NordCore_Entwicklungsplan.md)
- [Entscheidungen](docs/entscheidungen.md)
- [Mod-Werkzeuge](docs/werkzeuge.md)
- [Entwicklungslog](docs/entwicklungslog.md)

## Lizenz

Noch nicht festgelegt. Sie wird bestimmt, sobald die Abhängigkeiten bewertet sind (siehe Entwicklungsplan, Abschnitt 6).
