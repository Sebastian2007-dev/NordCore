# Mod-Werkzeuge: wie sie funktionieren und wie NordCore sie einbindet

**Stand:** 28. Dezember 2026. Grundlage sind die Archive in `Beispielmods`, die Anleitungen darin und die unten verlinkten Quellen. Noch kein Werkzeug wurde mit NordCore zusammen ausgeführt.

**Ziel:** Wer NordCore benutzt, soll keines dieser Werkzeuge selbst öffnen müssen.

## Kurzfassung

| Werkzeug | Wozu | Plan für NordCore |
|---|---|---|
| **SKSE** | Erweitert Skyrim. Viele Mods laufen nur damit. | Passende Version prüfen, einrichten und darüber starten |
| **FNIS, Nemesis, Pandora** | Melden neue Animationen beim Spiel an | Nicht nötig: Mods für alle drei baut NordCore selbst ein |
| **CBBE** | Ersetzt das Körpermodell | Normale Mod mit Auswahlfragen (FOMOD) |
| **BodySlide** | Passt Körper und Kleidung an dieselbe Figur an | Im Hintergrund ausführen; der Nutzer wählt nur die Figur |

Ganz ohne Zutun geht es nicht immer: SKSE und viele Mods dürfen nicht mit NordCore ausgeliefert werden, und Nexus erlaubt automatische Downloads offenbar nur mit Premium-Konto.

## Wie eine Skyrim-Mod aufgebaut ist

Mods sind Dateien, die in den Ordner `Data` gehören:

- **Plugins** (`.esp`, `.esm`, `.esl`): neue oder geänderte Spieldaten. Sie müssen in `Plugins.txt` aktiviert sein und in der richtigen Reihenfolge laden.
- **Ressourcen** (`meshes`, `textures`, `sound`, gepackt als `.bsa`): Bei gleichen Dateien gewinnt eine Mod. Lose Dateien haben Vorrang vor gepackten.
- **Skripte** (`scripts/*.pex`): Spiellogik.
- **SKSE-Plugins** (`SKSE/Plugins/*.dll`): Programmcode, der zur Spielversion passen muss.

Manche Mods liefern zusätzlich nur **Zutaten**. Ein Werkzeug muss daraus erst fertige Dateien bauen, und zwar neu, sobald sich die Modauswahl ändert. Genau das vergessen Nutzer leicht.

## Die Werkzeuge

### SKSE

- Liegt neben `SkyrimSE.exe`, nicht in `Data`. Das Spiel muss über `skse64_loader.exe` starten.
- Jede Version passt nur zu bestimmten Spielversionen. Für Skyrim **1.7.104** (Steam) ist es SKSE **2.3.1**. Für GOG nennt die SKSE-Seite Version 2.2.6 für 1.6.1179.
- Viele SKSE-Plugins brauchen zusätzlich die **Address Library**, für 1.7.104 ab Version 13. Ältere Plugins können trotzdem inkompatibel sein.
- **Eingebunden und geprüft (2026-12-27):** NordCore liest aus jeder SKSE-Erweiterung, für welche Spielversionen sie gemacht ist und ob sie die Address Library braucht. Das Format der Address Library hat sich mit 1.7.99 geändert: Erweiterungen, die vor dem 26.05.2025 gebaut wurden, lädt SKSE in 1.7.104 meist nicht.
- **Weitergabe verboten:** Erlaubt ist nur ein Link. Die aktuelle Steam-Version verlinkt die SKSE-Seite auf Nexus.

### FNIS, Nemesis und Pandora

Skyrim kennt nur Animationen, die in seinen Verhaltensdateien (`.hkx`) stehen. Diese Werkzeuge lesen die Animationsmods und erzeugen neue Verhaltensdateien. Fehlt der Schritt, stehen Figuren steif mit abgespreizten Armen da.

| | FNIS 7.6 | Nemesis 0.84 | Pandora 5.0 |
|---|---|---|---|
| Erkennt | `FNIS_*_List.txt` | `Nemesis_Engine/mod/*` | beide Formate |
| Ohne Bedienung | `InstantExecute=1` | keine Option gefunden | `--auto_run --auto_close` |
| Eigener Ausgabeordner | `RedirectFiles=…` | keine Option gefunden | `--output` |
| Lizenz | Weitergabe verboten | GPL-3.0 | GPL-3.0 |
| Entwicklung | letzte Version von 2020 | wird neu geschrieben | aktiv, Version vom 1. Oktober 2026 (Beta) |

**NordCore baut die Mods für alle drei selbst ein.** Importiert jemand eines der Programme, erklärt NordCore, dass es nicht gebraucht wird. Übernommen ist nur Wissen über die Dateiformate, kein Code.

| Was die Mod mitbringt | Stand |
|---|---|
| FNIS: Bewegungen, Folgen, Möbel, Stühle (`ch`), Armhaltungen, Tiere, Variablen | eingebaut, mit der Test-Mod unten geprüft |
| FNIS: Bewegungen zu zweit und Todesstöße für Menschen (`pa`, `km`) | eingebaut, mit der Test-Mod unten geprüft |
| FNIS: dasselbe für Tiere und Monster | fehlt, wird gemeldet |
| FNIS: wechselnder Ersatz für Skyrims Bewegungen (`AAset`), samt den Skripten `FNIS` und `FNIS_aa` | eingebaut |
| FNIS: Strecken (`MD`, `RD`) | eingebaut, mit der Test-Mod unten geprüft |
| Nemesis: Patches, Bewegungsdaten und Bewegungssätze | eingebaut, mit 16 echten Mods geprüft |
| Pandora: Patches, Bewegungsdaten und Bewegungssätze | eingebaut, mit der Test-Mod unten geprüft |
| Pandora: Mods mit eigenem Programmcode (`native`) | nicht möglich, wird gemeldet |

**Prüfstein:** [Patching Tool Test Status](https://github.com/SARDONYX-sard/patching_tool_test_status) enthält alle diese Fälle und zeigt im Spiel für jeden an, ob er klappt. NordCore baut sie ohne Fehlermeldung ein, bis auf FNIS-Paare für Tiere. Im Spiel klappt alles, was aus FNIS-Listen kommt. Paare aus Nemesis-Patches laufen ebenfalls, die Test-Mod wertet sie aber als fehlgeschlagen: Ihre eigene Meldung über das Ende trägt keine Vorsilbe (siehe unten), und Patches übernimmt NordCore unverändert.

**Was Skyrim verlangt,** damit es Bewegungen annimmt (im Spiel gemessen):
- **Paare** geben ein Ereignis nur weiter, wenn `NPC` (wer beginnt) oder `2_` (Gegenüber) davor steht. Skripte bekommen es ohne die Vorsilbe. Nennt eine FNIS-Liste ein Ereignis ohne, ergänzt NordCore es mit `NPC`.
- **Möbel** brauchen einen eigenen Bewegungssatz und einen Eintrag in den Bewegungsdaten, auch wenn die Figur stehen bleibt. Fehlt eins davon, startet die Bewegung nur per Skript, aber nicht beim Benutzen.

**So funktionieren Patches:** Sie nennen Objekte einer Verhaltensdatei nach Nummern wie `#0085`. Das Programm hkxcmd vergibt sie beim Umwandeln in Text, in den Dateien selbst stehen sie nicht. NordCore zählt deshalb genauso wie hkxcmd. Ändern mehrere Mods dieselbe Liste, bleiben alle Einträge erhalten. Eine Mod, die nicht passt, bleibt ganz weg.

### CBBE

- Eine normale Mod mit **FOMOD-Installer**: 3 Schritte, 10 Fragegruppen, 25 Optionen. Manche Schritte und Dateien hängen von früheren Antworten ab.
- Die Ordner heißen `00 Required (Slim)`, `06 Outfits Slim` und so weiter. Einfaches Entpacken nach `Data` wäre falsch.
- Damit ist CBBE ein guter Prüfstein für die FOMOD-Unterstützung.

### BodySlide und Outfit Studio

- Baut aus Vorlagen (`CalienteTools/BodySlide`) die Modelle für Körper und Kleidung. Benutzt die Kleidung eine andere Figur als der Körper, entstehen Lücken.
- Version 6.2 kann alles ohne Fenster:

  ```
  BodySlide.exe --groupbuild "CBBE" --preset "CBBE Curvy" --targetdir "<Ausgabe>" --trimorphs --quiet
  ```

- **Eingebunden und geprüft (2026-12-27):** BodySlide 6.2.0 baut CBBE in etwa 2 Sekunden, ohne sichtbares Fenster und ohne Ton, auf einem unsichtbaren Windows-Desktop. Spiel und Datenordner müssen vorher in `Config.xml` stehen, sonst fragt es nach.
- Erzeugen mehrere Vorlagen dieselbe Datei, nimmt `--quiet` still die erste. NordCore lässt den Nutzer wählen.
- `--groupbuild` übergeht Vorlagen ohne Gruppe. NordCore übergibt deshalb eine eigene Gruppe mit allem, was gebraucht wird.
- Vorlagen können ins Leere zeigen: Bei *Devious Devices NG* fehlt zu 140 von 275 die Quelldatei schon im Archiv. NordCore überspringt sie. Die übrigen Modelle liegen großteils nicht fertig bei und müssen gebaut werden.
- Gruppennamen müssen exakt stimmen. Sie stehen in `SliderGroups/*.xml`, die Figuren in `SliderPresets/*.xml`. NordCore kann beides auslesen und als Auswahl anbieten.
- Mit `--quiet` stehen Fehler nur im Log. NordCore muss es auswerten.
- **Outfit Studio** ist ein Editor für Modautoren und wird zum Spielen nicht gebraucht.
- Lizenz GPL-3.0. Die beiden neuesten Versionen auf GitHub haben keine fertigen Downloads, das Programm kommt also von Nexus.

## So soll es in NordCore ablaufen

1. **Importieren:** Archiv hineinziehen. NordCore erkennt normale Mod, FOMOD-Mod oder bekanntes Werkzeug.
2. **Fragen:** nur, wenn der Installer eine Auswahl verlangt.
3. **Mods bereitstellen:** Dateien der aktiven Mods in fester Reihenfolge, Konflikte sichtbar.
4. **BodySlide ausführen**, falls Vorlagen vorhanden sind.
5. **Animationen einbauen:** zuerst Patches für Nemesis und Pandora, dann FNIS-Mods, zuletzt eigene Bewegungen.
6. **Starten** über SKSE, wenn es eingerichtet ist.

Regeln dafür:

- Erzeugte Dateien liegen getrennt von den Mods in einem eigenen Ordner je Profil und lassen sich jederzeit neu bauen.
- NordCore merkt sich, aus welchen Mods und Einstellungen sie entstanden sind, und baut nur bei Änderungen neu.
- Schlägt ein Werkzeug fehl, startet das Spiel nicht einfach trotzdem. Der Nutzer sieht den Grund.
- Werkzeuge schreiben nie direkt in den Spielordner.

## Reihenfolge für die Umsetzung

1. Einfache Archive importieren und wieder sauber entfernen
2. FOMOD-Installer, Prüfstein CBBE
3. SKSE erkennen, Version prüfen, darüber starten
4. Animationen einbauen, Prüfstein Pamas Deadly Furniture
5. BodySlide einbinden, Prüfstein CBBE
6. Downloads über Nexus vereinfachen

## Noch zu klären

- **Archive:** Windows' eigenes `tar` meldete bei FNIS und Nemesis unlesbare Dateinamen. NordCore braucht eine Bibliothek, die 7z und RAR mit Sonderzeichen sicher liest.
- **GPL:** Welche Pflichten entstehen, wenn NordCore BodySlide mitliefert, statt es nur zu starten?
- **Nexus:** Genaue Bedingungen für die Anmeldung einer eigenen Anwendung. Bisher liegen dazu nur Quellen aus zweiter Hand vor.

## Quellen

- [SKSE: Downloads](https://skse.silverlock.org/), [Liesmich mit Weitergaberegeln](https://github.com/ianpatt/skse64/blob/master/skse64_readme.txt), [Änderungen](https://github.com/ianpatt/skse64/blob/master/skse64_whatsnew.txt)
- [Address Library](https://www.nexusmods.com/skyrimspecialedition/mods/32444) und [Hinweis zu Version 13](https://www.nexusmods.com/skyrimspecialedition/mods/191335)
- [Pandora](https://github.com/Monitor221hz/Pandora-Behaviour-Engine-Plus)
- [Nemesis](https://github.com/ShikyoKira/Project-New-Reign---Nemesis-Main)
- [BodySlide](https://github.com/ousnius/BodySlide-and-Outfit-Studio) und [Befehlszeile](https://github.com/ousnius/BodySlide-and-Outfit-Studio/wiki/Command%E2%80%90line-arguments)
- FNIS: `FNIS_Readme_7.6 SE.txt` und `FNIS.ini0` im Archiv
- [Nexus-API: Client-Bibliothek mit Premium-Hinweis](https://docs.rs/modde-sources/0.2.1/src/modde_sources/nexus/mod.rs.html)
