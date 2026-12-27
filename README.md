# NordCore

NordCore soll das Modding von Skyrim Special Edition / Anniversary Edition so zugänglich machen wie bei Minecraft: installieren, Mods auswählen, spielen.

**Status:** Grundgerüst. Das Fenster öffnet sich, Skyrim wird aber noch nicht erkannt oder gestartet. Als Nächstes kommt Phase 1, der Launcher.

## Bauen und starten

Voraussetzungen: Windows und das [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet build
dotnet test
dotnet run --project src/NordCore.App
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
- [Entwicklungslog](docs/entwicklungslog.md)

## Lizenz

Noch nicht festgelegt. Sie wird bestimmt, sobald die Abhängigkeiten bewertet sind (siehe Entwicklungsplan, Abschnitt 6).
