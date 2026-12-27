# Entscheidungen

Kurz festhalten, was entschieden wurde und warum. Alles hier darf später geändert werden.

## 2026-12-27: C# mit WPF und .NET 10

Erster Kandidat aus dem Entwicklungsplan (Abschnitt 5). Gute Windows-Integration, und Mutagen lässt sich später direkt aus C# nutzen. **Vorläufig**, bis sich das Oberflächenkonzept in der Praxis bewährt hat.

## 2026-12-27: Zwei Projekte, App und Core

Logik liegt in `NordCore.Core`, damit sie ohne Oberfläche testbar ist. Weitere Projekte entstehen erst bei tatsächlichem Bedarf.

## 2026-12-27: Spielerkennung mit höchstens einer Frage

NordCore scannt beim ersten Start Steam und GOG. Nur wenn beide gefunden werden, fragt es einmal „Steam oder GOG?“. Die Auswahl wird in `%APPDATA%\NordCore\settings.json` gespeichert. Ist der gespeicherte Ordner später ungültig, erscheint eine Meldung, statt still zu einer anderen Installation zu wechseln.

## 2026-12-27: Direktstart statt Bethesda-Launcher

Läuft Steam bereits, startet NordCore `SkyrimSE.exe` direkt. Läuft Steam nicht, startet es das Spiel über Steam; dann erscheint der Bethesda-Launcher. GOG wird immer direkt gestartet. Den Status leitet NordCore aus dem laufenden Prozess ab, Ereignisse stehen in `%APPDATA%\NordCore\nordcore.log`.

## 2026-12-27: Grafikoptionen über SkyrimPrefs.ini

Weil der Direktstart den Bethesda-Launcher umgeht, bietet NordCore dessen Grafikoptionen selbst an. Die Qualitätsstufen kommen aus `Low.ini`, `Medium.ini`, `High.ini` und `Ultra.ini` im Spielordner. Geändert werden nur die gewählten Einträge. Vor dem ersten Speichern entsteht `SkyrimPrefs.ini.nordcore-backup`. Fehlen die INI-Dateien des Spiels, startet NordCore einmal den Bethesda-Launcher, der sie anlegt.

Nicht enthalten: die Auswahl der Grafikkarte (`iAdapter`).

## 2026-12-27: Düster-nordisches Design

Dunkle Steintöne, Silber und Eisblau, Serifenschrift für Titel. Alle Farben und Vorlagen stehen in `src/NordCore.App/Theme.xaml`. Das Titelbild gehört Bethesda und liegt deshalb **nicht** im Repo: NordCore lädt es zur Laufzeit aus dem Steam-Zwischenspeicher des Nutzers. Fehlt es, etwa bei GOG ohne Steam, erscheint ein dunkler Verlauf. Auch Screenshots mit dem Bild gehören nicht ins Repo.

## Offen

Die offenen Fragen stehen im [Entwicklungsplan](../NordCore_Entwicklungsplan.md), Abschnitt 9.
