# NordCore

NordCore soll das Modding von Skyrim Special Edition / Anniversary Edition so zugänglich machen wie bei Minecraft: installieren, Mods auswählen, spielen.

**Status:** Phase 1, in Arbeit. NordCore findet Skyrim bei Steam und GOG oder über einen selbst gewählten Ordner und zeigt die Spielversion an, startet das Spiel und bietet die Grafikoptionen des Bethesda-Launchers. GOG ist bisher nicht mit einer echten GOG-Installation getestet.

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
