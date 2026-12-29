# Entwicklungslog

Nach jeder Sitzung kurz notieren: Was funktioniert, was ist offen, womit geht es weiter?

## 2026-12-27: Grundgerüst

- **Funktioniert:** Solution baut, Test läuft, leeres Hauptfenster mit Versionsanzeige.
- **Offen:** Alle Funktionen aus Phase 1.
- **Nächste Quest:** Skyrim-Ordner manuell auswählen, prüfen und die Spielversion anzeigen.

## 2026-12-27: Skyrim-Erkennung

- **Funktioniert:** Automatischer Scan (Steam mit echter Installation getestet), manuelle Ordnerwahl, Versionsanzeige, gespeicherte Auswahl.
- **Offen:** GOG mit echter Installation testen. Spiel starten.
- **Nächste Quest:** Play-Button mit verständlicher Fehlermeldung.

## 2026-12-27: Play-Button

- **Funktioniert:** Skyrim starten, Status „wird gestartet“ / „läuft“ / beendet, Meldungen und Log.
- **Offen:** Start bei geschlossenem Steam und GOG in der Praxis testen.
- **Nächste Quest:** Oberfläche gestalten (Phase 1A) oder erste Profile (Phase 2).

## 2026-12-27: Grafikoptionen

- **Funktioniert:** Gesamtqualität, Auflösung, Anzeigemodus, Kantenglättung und Einzeloptionen. Fenstermodus mit 1280 × 720 im echten Spiel geprüft.
- **Offen:** Auswahl der Grafikkarte; erster Start ganz ohne INI-Dateien ist nicht praktisch getestet.
- **Nächste Quest:** Oberfläche gestalten (Phase 1A) oder erste Profile (Phase 2).

## 2026-12-27: Nordisches Design

- **Funktioniert:** Einheitliches dunkles Theme in allen Fenstern, Skyrim-Titelbild aus dem Steam-Zwischenspeicher. Menü wie im Skyrim-Hauptmenü, Grafikoptionen in vier Kategorien statt einer langen Liste.
- **Offen:** Eigenes Programmsymbol, Navigation.
- **Nächste Quest:** Erste Profile (Phase 2), dabei die Navigation einführen.

## 2026-12-27: Profile

- **Funktioniert:** Profile anlegen, umbenennen, aktivieren und löschen. Wechsel und Rückwechsel mit den echten Dateien geprüft, danach alles identisch. Start für Entwickler über `dev.bat`.
- **Offen:** Im Spiel prüfen, dass eigene Spielstände im neuen Ordner landen. Spielstände vor riskanten Änderungen sichern.
- **Nächste Quest:** Ein einfaches Modarchiv importieren (Phase 3A).

## 2026-12-27: Recherche zu Mod-Werkzeugen

- **Ergebnis:** SKSE, FNIS, Nemesis, Pandora, CBBE und BodySlide untersucht, siehe [werkzeuge.md](werkzeuge.md). Pandora soll FNIS und Nemesis ersetzen.
- **Offen:** Praxistest von Pandora und BodySlide ohne sichtbares Fenster.
- **Nächste Quest:** Ein einfaches Modarchiv importieren (Phase 3A).

## 2026-12-27: Mod-Import

- **Funktioniert:** Archiv hineinziehen oder auswählen, Vorschau, importieren, je Profil an- und ausschalten, Reihenfolge, Konfliktanzeige, restlos entfernen. Mit allen fünf Beispielarchiven in einem nachgebauten Spielordner geprüft.
- **Offen:** Im echten Spiel prüfen. Hineinziehen aus dem Explorer von Hand testen.
- **Nächste Quest:** FOMOD-Installer (CBBE) oder SKSE einrichten; danach ENB und Pandora.

## 2026-12-27: SKSE

- **Funktioniert:** SKSE über die offizielle Seite holen, im Download-Ordner erkennen, einsetzen, entfernen und Version prüfen. Mit den offiziellen Archiven für 1.5.97, 1.6.1170 und 1.6.1179 (GOG) in einem nachgebauten Spielordner geprüft. Eigenes Programmsymbol, besser sichtbare Fensterknöpfe.
- **Offen:** SKSE 2.3.1 für 1.7.104 gibt es nur auf Nexus, deshalb war der echte Spielstart zunächst offen. Am selben Abend vom Nutzer geprüft: Skyrim startet normal, `skse64.log` meldet Version 2.3.1.
- **Nächste Quest:** FOMOD-Installer (CBBE), danach Address Library und Pandora.

## 2026-12-27: Auswahl-Installer und Spielton

- **Funktioniert:** FOMOD-Installer mit Bildern und Großansicht, geprüft mit CBBE in einem nachgebauten Spielordner. Skyrim lässt sich in NordCore stumm schalten.
- **Offen:** CBBE und den Tonschalter im echten Spiel prüfen. Auswahl nachträglich ändern.
- **Nächste Quest:** Pandora für Animationen, danach BodySlide.

## 2026-12-27: Pandora und Neuinstallation

- **Funktioniert:** Pandora laden, prüfen und unsichtbar ausführen; Ergebnis einsetzen und restlos entfernen. Mit der echten Pama-Mod in einem nachgebauten Spielordner geprüft. Mods neu installieren, geprüft mit Pama und CBBE samt vorgegebener Auswahl.
- **Offen:** Im echten Spiel prüfen, ob Pamas Animationen laufen. Eine echte Nemesis-Mod testen.
- **Nächste Quest:** BodySlide für Körper und Kleidung.

## 2026-12-27: BodySlide

- **Funktioniert:** Körperform je Profil wählen, Körper und Kleidung werden vor dem Start unsichtbar und stumm gebaut. Im Testordner mit CBBE, Devious Devices NG und Pandora zusammen geprüft: alle Vorlagen mit Quelldatei gebaut, danach alles rückstandsfrei entfernt.
- **Offen:** Im echten Spiel ansehen. Devious Devices NG lief nur mit leeren Platzhaltern für `SexLab.esm` und `SexLabAroused.esm`. Der Schalter „Mit Physik“ ist nur in Tests geprüft.
- **Nächste Quest:** ENB über die offizielle Seite einrichten oder die Address Library erkennen.

## 2026-12-27: ENB und fehlender Grundkörper

- **Funktioniert:** ENB über die offizielle Seite einrichten, Presets importieren, beides rückstandsfrei abschalten. Fehlt zu einer Körper-Mod wie 3BA der Grundkörper CBBE, führt BodySlide dorthin.
- **Offen:** ENB ist nur mit nachgebauten Archiven geprüft, nicht mit dem echten und nicht im Spiel mit 1.7.104. Presets mit Auswahl-Installer landen noch im falschen Ordner. Im Spiel gespeicherte ENB-Einstellungen gelten nach dem Abschalten nicht automatisch weiter. ENB legt im Spiel selbst Ordner wie `enbcache` an, die NordCore nicht entfernt.
- **Nächste Quest:** Echtes ENB-Archiv prüfen, Address Library erkennen.

## 2026-12-27: Ladereihenfolge

- **Funktioniert:** NordCore sortiert Plugins bei jeder Änderung und vor dem Start, zeigt die Reihenfolge und meldet fehlende oder unverträgliche Mods. Mit echtem LOOT verglichen.
- **Offen:** Im echten Spiel ansehen. Eigene Regeln („diese Mod nach jener“) gibt es noch nicht. Überschneidungen von BSA-Archiven sind nicht mit LOOT verglichen.
- **Nächste Quest:** Fehlende Mods direkt über ihren Link öffnen, Address Library erkennen.

## 2026-12-27: Address Library

- **Funktioniert:** Address Library einrichten, je Profil schalten und vermissen, wenn eine aktive Mod sie braucht. SKSE-Erweiterungen, die nicht zur Spielversion passen, werden genannt. Mit den echten DLLs von RaceMenu, Open RaceMenu, CBPC und 40 weiteren gelesen, die Address Library 13 in einem nachgebauten Spielordner eingesetzt.
- **Erkenntnis:** Open RaceMenu ist kein Ersatz für RaceMenu, sondern eine neue Oberfläche dafür und braucht RaceMenu 0.5.0.0.
- **Offen:** Im echten Spiel ansehen und mit `skse64.log` vergleichen. Braucht eine Mod eine andere ohne Plugin-Eintrag, wie Open RaceMenu, erkennt NordCore das nicht.
- **Nächste Quest:** Ergebnis aus `skse64.log` nach dem Spiel auswerten, fehlende Mods direkt über ihren Link öffnen.

## 2026-12-28: Mod-Manager abgerundet

- **Funktioniert:** Spielbericht mit Absturzhinweisen, automatische Sicherung der Spielstände mit Zurückholen, eigene Regeln für die Ladereihenfolge, Wege zu fehlenden Mods, ENB-Presets mit Auswahl-Installer. Auswertung mit einem echten `skse64.log` und einem echten Bericht von Crash Logger geprüft.
- **Offen:** Im echten Spiel prüfen, vor allem ein echter Absturz über das Ereignisprotokoll von Windows. Die Adresse der Nexus-Suche ließ sich nicht automatisch prüfen. ENB-Presets sind nur mit nachgebauten Archiven getestet.
- **Nächste Quest:** Paket 2: Nexus-Regeln klären, Downloads annehmen, Updates erkennen, Modlisten teilen.

## 2026-12-28: Nexus und übersichtlichere Mod-Liste

- **Funktioniert:** Nexus-Links annehmen, laden, importieren oder die ältere Fassung ersetzen; Updates suchen; Mod-Listen speichern und daraus ein Profil anlegen. Ein gemeinsames Fenster „Optionen“. Geprüft mit nachgebauten Antworten von Nexus und einem echten, unsichtbaren Programmstart.
- **Offen:** Anmeldung und Download mit einem echten Nexus-Konto. Die Adressen der Schlüssel-Seite und der Mod-Seiten ließen sich nicht automatisch prüfen. Nexus-Sammlungen werden abgelehnt.
- **Nächste Quest:** Paket 3: eigene Erweiterung im Spiel. Vor einer Veröffentlichung NordCore bei Nexus registrieren.

## 2026-12-28: .skmod und Skripte im Spiel

- **Funktioniert:** `.skmod` importieren, per Doppelklick öffnen und aus vorhandenen Mods erzeugen. NordCores Teil im Spiel führt Lua-Skripte aus, reagiert auf vier Ereignisse und meldet Fehler im Spielbericht. „Bounty Hunter“ ist die erste echte `.skmod`.
- **Offen:** **Noch nie im echten Spiel gelaufen**, nur gegen eine nachgebaute VM. Skripte können nichts über Spielstände hinweg speichern. Einstellungen einer Mod lassen sich noch nicht in NordCore ändern.
- **Nächste Quest:** Bounty Hunter im Spiel prüfen. Danach Werte speichern, Einstellungen in der Oberfläche und weitere Ereignisse.

## 2026-12-28: Alte Mods umwandeln, Start mit geschlossenem Steam

- **Funktioniert:** Modelle und Texturen für LE beim Import umwandeln. Geprüft mit einer Rüstungs-Mod (33 Modelle) und 39 weiteren alten Modellen: Punkte, Normalen und Gewichte wie bei NiflySharp, Aufbau und Tangenten wie bei Skyrims eigenen Modellen. NordCore startet Steam jetzt selbst und wartet darauf.
- **Offen:** Beides im echten Spiel ansehen. Animationen, BSA-Archive, Gesichter, Frisuren und Partikel für LE fehlen noch.
- **Nächste Quest:** alte BSA-Archive auspacken, danach Animationen.

## 2026-12-28: Große Mods schneller und mit sichtbarem Fortschritt

- **Funktioniert:** 7z-Archive entpackt jetzt der mitgelieferte 7-Zip-Kern, blockweise auf mehreren Kernen. Import und Aktivieren zeigen, wie weit sie sind. Geprüft mit einer echten Mod (7 GB, 23.909 Dateien, entpackt 33 GB): 11:40 statt rund 25 Minuten, beides bei stark ausgelastetem PC. Namen und 1500 verglichene Dateien stimmen mit dem alten Weg überein. Abbrechen räumt in wenigen Sekunden auf.
- **Alte Animationen:** NordCore wandelt sie jetzt selbst um. Geprüft an einer Mod, die es für beide Spiele gibt: 1855 von 1855 Animationen und Skeletten sind Byte für Byte gleich mit der fertigen Fassung für die Special Edition.
- **Offen:** Umgewandelte Animationen im echten Spiel ansehen. 11 Verhaltensdateien derselben Mod fehlen noch. Das Aktivieren derselben Mod dauerte in einem Probe-Ordner rund eine Minute, das Herausnehmen eine halbe. 113 von 6550 alten Modellen derselben Mod ließen sich nicht umwandeln, fast alle wegen Partikeln.
- **Nächste Quest:** alte BSA-Archive auspacken.

## 2026-12-28: Göttermodus und ein Fehler, der alle Skripte lahmlegte

- **Behoben:** Im echten Spiel wurde NordCores Teil geladen, aber kein Skript lief an. Skyrim meldet „Daten geladen“ in einem anderen Thread als „neues Spiel“, und die Mods waren nur im ersten bekannt. Jetzt kommen Meldungen in eine Warteschlange, die der Hauptthread abarbeitet.
- **Neu:** [Göttermodus](../examples/GodMode), die erste `.skmod` mit Skript und eigenem Plugin. Unendlich Leben, Ausdauer und Magicka sowie der Zauber „Todesblitz“. `tools/build-god-mode.py` baut Plugin und Archiv ohne Creation Kit.
- **Offen:** Beides ist noch nicht im echten Spiel bestätigt. Unsterbliche Figuren gehen beim Todesblitz nur in die Knie, so schützt Skyrim wichtige Quests.
- **Nächste Quest:** Göttermodus und Bounty Hunter im Spiel prüfen.

## 2026-12-28: Kein SKSE-Fenster mehr bei zu alten Erweiterungen

- **Anlass:** „Unlimited Fast Travel“ 1.4.1 von 2023 passt trotz „1.6.629 and newer“ nicht zu 1.7.104. SKSE hielt den Start mit einem Windows-Fenster an.
- **Funktioniert:** NordCore warnt schon beim Import und lässt solche DLLs beim Einsetzen weg. Geprüft mit Tests und dem echten Archiv in einem Probe-Ordner.
- **Offen:** Noch nicht mit einem echten Spielstart bestätigt.

## 2026-12-28: Todesblitz als Dauerzauber

- **Geändert:** Der Todesblitz im [Göttermodus](../examples/GodMode) (1.1) muss nicht mehr aufgeladen werden. Er wirkt wie Skyrims „Funken“, solange man die Taste hält. Aufbau, Geschoss und Klang sind mit der echten `Skyrim.esm` abgeglichen.
- **Offen:** Noch nicht im echten Spiel ausprobiert.

## 2026-12-28: API: merken und Tasten

- **Neu:** `saved` und `on_key`, beschrieben in der [Anleitung](skmod.md). Bounty Hunter 1.1 zählt damit die Summe und zeigt sie mit K.
- **Geprüft:** ohne Spiel, mit nachgestelltem SKSE. Laden, Speichern, neues Spiel, verschobene Plugins und Fehler sind abgedeckt.
- **Offen:** Noch nicht im echten Spiel ausprobiert.
- **Nächste Quest:** Einstellungen einer Mod in NordCore ändern.

## 2026-12-28: Mappings, Namen und mehr Ereignisse

- **Im echten Spiel bestätigt:** Das Protokoll von 13:35 zeigt den Spielteil geladen, Bounty Hunter 1.0 und Göttermodus 1.1 liefen ohne Fehler. Ob ihre Wirkung zu sehen war, steht dort nicht.
- **Neu:** `form("IronSword")` mit Tippfehler-Vorschlag und Suche, 18 statt 4 Ereignisse, `send` für Nachrichten zwischen Mods, Mappings mit Prüfung für neuere Spielversionen. Dazu die Mod [API-Prüfung](../examples/ApiCheck).
- **Geprüft:** Adressen, Prüfwerte und Namen gegen das installierte Spiel, ohne es zu starten (`NORDCORE_GAME` auf den Spielordner setzen, dann `runtime\cargo.cmd test`). Rund 90.000 Namen, gelesen in unter einer Sekunde.
- **Offen:** Die neuen Ereignisse, `send`, Namen, `saved` und `on_key` sind noch nicht im Spiel gelaufen. Eine neuere Skyrim-Version als 1.7.104 ist nur nachgebaut getestet.
- **Nächste Quest:** API-Prüfung im Spiel laufen lassen, danach Einstellungen einer Mod in NordCore ändern.

## 2026-12-28: Eigene Gegenstände

- **Neu:** `items.json` in der `.skmod` mit Waffen, Rüstungen, Pfeilen, Tränken, Büchern und Verschiedenem samt Rezepten. Dazu die Beispiel-Mod [Frostschmiede](../examples/FrostForge).
- **Geprüft:** Das Plugin der Frostschmiede wurde mit der echten `Skyrim.esm` gebaut und mit einem zweiten, unabhängigen Programm gelesen. Zutaten, Werkbänke und Werte stimmen.
- **Offen:** Noch nicht im echten Spiel geladen.
- **Nächste Quest:** Einstellungen einer Mod in NordCore ändern.

## 2026-12-28: Einstellungen einer Mod

- **Neu:** Der Knopf „Einstellungen“ im Fenster „Mods“ zeigt, was eine `.skmod` unter `settings` anbietet: Schalter, Zahlen, Texte, Auswahl und Tasten, je Profil eigens. Bounty Hunter 1.2 und API-Prüfung 1.1 nutzen das.
- **Geprüft:** Speichern, Profilwechsel, Update der Mod und unpassende Werte in App und Spielteil, das Fenster unsichtbar gerendert.
- **Offen:** Noch nicht im echten Spiel ausprobiert. Geteilte Mod-Listen enthalten die Einstellungen noch nicht.
- **Nächste Quest:** API-Prüfung, Frostschmiede und geänderte Einstellungen im Spiel ausprobieren.

## 2026-12-28: Eigenes Aussehen, Objekte und Bewegungen

- **Neu:** Texturen und Modelle für eigene Gegenstände, Objekte für die Welt, eigene Bewegungen mit `play` und `stop`. Dazu die Beispiel-Mod [Kristallwerkstatt](../examples/CrystalWorkshop).
- **Geprüft:** Alle Tests, auch mit den echten Spieldateien. Die geänderten Verhaltensdateien hat ein zweites, unabhängiges Programm gelesen: Nur die neuen Einträge kamen dazu. Haltungen und Modelle wurden als Bild gezeichnet.
- **Offen:** Nichts davon ist bisher im echten Spiel gelaufen.
- **Nächste Quest:** Kristallwerkstatt im Spiel ausprobieren. Danach fremde FNIS-Mods ohne Pandora einbauen.

## 2026-12-28: FNIS-Mods ohne Pandora

- **Neu:** NordCore baut Mods für FNIS selbst ein, auch Möbel, Armhaltungen und Tiere.
- **Geprüft:** Alle 361 Tests, auch mit den echten Spieldateien. Vier echte Mods in einem Probeordner: zusammen unter 2 Sekunden, ohne Änderung unter 0,1. Ein unabhängiges Programm liest alle 39 erzeugten Dateien. Es fand dabei ein fehlendes Kennzeichen an leeren Listen, das ist behoben.
- **Offen:** Noch nicht im echten Spiel gelaufen. Bewegungen zu zweit und wechselnder Ersatz für Skyrims Bewegungen fehlen, Nemesis- und Pandora-Mods brauchen weiterhin Pandora.
- **Nächste Quest:** Pamas Möbel im Spiel ausprobieren.

## 2026-12-28: Animationen ganz ohne Pandora

- **Neu:** NordCore baut Mods für Nemesis und Pandora selbst ein. Bei FNIS-Mods kommen wechselnder Ersatz, Bewegungen zu zweit und Todesstöße dazu. Pandora ist entfernt.
- **Geprüft:** Alle 358 Tests, auch mit den echten Spieldateien. 16 echte Nemesis-Mods einzeln und zusammen, vier davon im Vergleich mit dem echten Pandora. Vier echte FNIS-Mods, auch gemeinsam mit den Nemesis-Mods. Ein zweites, unabhängiges Programm liest die Ergebnisse und findet außer den gewollten Änderungen keine.
- **Dauer:** Mit allen 20 Mods zusammen 15 bis 25 Sekunden, ohne Änderung unter einer. Nur mit FNIS-Mods etwa 2 Sekunden.
- **Offen:** Nichts davon ist bisher im echten Spiel gelaufen. Paare sind nur mit einer selbst geschriebenen Liste geprüft, Pandoras eigenes Format nur mit Probe-Mods. Strecken in FNIS-Listen (`MD`, `RD`) fehlen und werden gemeldet.
- **Nächste Quest:** Pamas Möbel und eine Nemesis-Mod im Spiel ausprobieren.

## 2026-12-28: Geprüft mit einer fremden Test-Mod

- **Gefunden:** [Patching Tool Test Status](https://github.com/SARDONYX-sard/patching_tool_test_status) deckt FNIS, Nemesis und Pandora ab, auch alles, wofür bisher keine echte Mod da war.
- **Behoben:** Skyrim enthält drei Verhaltensdateien doppelt, NordCore nahm die unbenutzte. Mods, die das Skelett der Draugr ändern, fielen deshalb ganz weg. Eigene Auslöser (`T`) an Möbeln und Armhaltungen gingen still verloren.
- **Neu:** Strecken aus FNIS-Listen (`MD`, `RD`). Bewegungen auf Stühlen (`ch`) fehlten ohne Hinweis, jetzt stehen sie im Fenster „Mods“.
- **Im echten Spiel:** Die Test-Mod lief automatisch und stumm. Alle einzelnen Bewegungen und Folgen von FNIS, Nemesis und Pandora klappen bei Menschen und elf Tieren und Monstern, dazu Strecken nach vorn und zurück, wechselnder Ersatz und eigene Variablen. Möbel spielen ihre Bewegungen, die Figur setzt sich aber nicht von selbst.
- **Lua behoben:** Aufrufe wie `Activate(player, false)` lehnte Skyrim ab, wenn die Funktion eine allgemeinere Art von Form erwartet. Das betraf jede solche Funktion und fiel erst im Spiel auf.
- **Paare:** Sie laufen im Spiel sichtbar ab, mit Listen von FNIS und Nemesis, auch als Todesstoß. Skyrims eigene Umarmung verhält sich im selben Test genauso: Beide Figuren sind nur kurz verbunden. Jedes Ereignis eines Paars hat jetzt wie bei Skyrim einen eigenen Bewegungssatz.
- **Offen:** Die Test-Mod wertet Paare trotzdem als fehlgeschlagen, weil die Meldung über das Ende ausbleibt. Ob das am Einbau oder am Testaufbau liegt, ist noch unklar. Beim Draugr-Paar aus Nemesis blieb der Partner danach verbunden. Drehungen (`RD`) sind im Spiel nicht nachgemessen. Es fehlen weiter Stühle und Bewegungen zu zweit für Tiere aus FNIS-Listen.
- **Für Tests im Spiel:** Skyrim spielt Bewegungen nur ab, wenn die Kamera hinschaut. „Alternate Start“ holt die Figur zurück, bis eine Wahl getroffen ist, und wird dafür durch eine leere Datei gleichen Namens ersetzt. Schaltet man es nur ab, fragt Skyrim beim Laden nach.
- **Nächste Quest:** Klären, warum Paare kein Ende melden, danach Bewegungen auf Stühlen.

## 2026-12-29: Paare, Möbel und Stühle laufen im Spiel

- **Paare:** Die fehlende Meldung über das Ende ist geklärt. Skyrim gibt Ereignisse aus Paaren nur mit der Vorsilbe `NPC` oder `2_` weiter. NordCore ergänzt sie bei FNIS-Listen, `pa` und `km` melden jetzt „OK“.
- **Möbel:** Niemand konnte sie wirklich benutzen, Bewegungen kamen nur per Skript. Es fehlten der eigene Bewegungssatz und der Eintrag in den Bewegungsdaten. Jetzt setzen sich Spieler und Figuren selbst hin.
- **Stühle (`ch`):** neu, nach dem Vorbild vom Essen am Tisch. Nach der ersten Bewegung wechselt Skyrim zufällig zwischen den übrigen, „IdleStop“ beendet sie. Reden während des Sitzens ist eingebaut, aber im Spiel nicht geprüft.
- **Drehungen (`RD`):** im Spiel nachgemessen, 90 Grad hin und zurück wie in der Liste.
- **Verworfen:** Möbel-Ereignisse zusätzlich in `0_master` einzutragen. Im Spiel änderte das nichts.
- **Offen:** Paare für Tiere aus FNIS-Listen, das kennt sonst nur d-merge. Nach dem Draugr-Paar aus dem Nemesis-Patch bleibt der Partner verbunden. - **Pamas Möbel:** im Spiel ausprobiert. Auf Wayrest und Richtblock setzt sich der Spieler, an Guillotinentisch und Garotte beginnt die Bewegung. Bis zum Ende gewartet hat der Test dort nicht. Geprüft sind nur die Zustände, nicht das Aussehen. Möbel mit „Zaz“-Bewegungen brauchen eine weitere Mod, die nicht installiert ist.

## 2026-12-29: Skyrim startet mit Skripten, aber ohne SKSE

- **Neu:** NordCore bringt seinen Spielteil selbst ins Spiel. Die Beispiel-Mods brauchen kein SKSE mehr.
- **Im echten Spiel geprüft (1.7.104, Steam):** drei stumme Läufe. Ohne SKSE geladen, gespielt, gespeichert und neu geladen; Ereignisse, Tasten, Papyrus und gemerkte Werte samt Formen stimmten. Dasselbe mit SKSE. Dazu ein ganz neues Spiel ohne SKSE.
- **Abgesichert:** Die acht Stellen sind mit dem installierten Programm verglichen. Ein nachgebautes Update mit verschobenen Stellen wird gefunden, eine geänderte Stelle abgelehnt.
- **Offen:** GOG und andere Versionen sind nicht im Spiel geprüft. Das Löschen von Spielständen ist nur außerhalb des Spiels getestet. Virenschutzprogramme könnten den eigenen Start beanstanden, wie sie es bei SKSE manchmal tun.
- **Nächste Quest:** Eigene Bildeffekte aus `.skmod`-Mods, der erste Schritt zum änderbaren Renderer. Danach eigene Karten.

## 2026-12-29: Platz für fremde Renderer

- **Neu:** Der Ordner `renderer` in einer `.skmod`, beschrieben in [skmod.md](skmod.md#einen-anderen-renderer-mitbringen).
- **Im echten Spiel geprüft:** Skyrim zeichnete mit DXVK 2.6.2 über Vulkan, zugleich liefen Skripte, Speichern und Laden. DXVK 3.2.1 fand auf dieser Grafikkarte keinen passenden Treiber, und Skyrim beendete sich sofort. Den Hinweis dazu im Spielbericht prüft ein Test.
- **Offen:** Ob Vulkan schneller ist, wurde nicht gemessen.

## 2026-12-29: Bildeffekte aus Mods

- **Neu:** Der Ordner `effects`, beschrieben in [skmod.md](skmod.md#eigene-bildeffekte), und die Beispiel-Mod [Comic Sight](../examples/ComicSight).
- **Geprüft:** Bild, Reihenfolge, Abstand und unveränderte Einstellungen auf einer von Windows nur berechneten Grafikkarte. Jeder Effekt der Anleitung wird bei den Tests übersetzt.
- **Im echten Spiel geprüft:** Comic-Look und eine Anzeige der Abstände in Flusswald, ein- und ausgeschaltet aus Lua, ohne und mit SKSE. Menüs blieben unverändert.
- **Offen:** Nicht erprobt sind ENB, andere Grafikkarten und wie viel Bildrate Effekte kosten.
- **Nächste Quest:** Eigene Karten: aus einem Höhenbild wird eine begehbare Welt.

## 2026-12-29: Eigene Welten

- **Neu:** `worlds.json`, beschrieben in [skmod.md](skmod.md#eigene-welten), der Befehl `travel` und die Beispiel-Mod [Mist Isle](../examples/MistIsle).
- **Im echten Spiel geprüft:** Hinreise und Rückreise, Boden unter den Füßen, Bäume, Weg, Strand, Schnee, Wasser. Von See aus ist die ganze Insel zu sehen, vom Berg aus das Meer bis zum Horizont.
- **Tiere und Wege:** `creatures` verteilt Figuren, NordCore legt dafür Laufwege über das ganze Land. Im Spiel kamen 16 von 24 Wölfen binnen sieben Sekunden beim Spieler an, auch aus anderen Zellen, fast alle übrigen liefen auf ihn zu. Hirsche und Hasen laufen umher.
- **Falle beim Testen:** Lange schien kein Gras zu wachsen, und alle Figuren standen still. Schuld war Skyrims Frage nach dem Überlebensmodus, die das Spiel anhielt. Ohne sie ist beides da.
- **Verworfen:** Welten in ein Plugin mit Master-Kennzeichen zu legen. Skyrim fragt dann bei jedem alten Spielstand nach der Ladereihenfolge, und die Wege gehen auch so.
- **Ferne Wälder:** Kiefern und Espen sind von weitem zu sehen und gehen beim Näherkommen in die echten über. Die Bilder kommen aus dem Skyrim des Spielers.
- **Fehler gefunden:** NordCore las die Archive mit Texturen nicht, ferner Boden war deshalb überall grau. Ein Test prüft jetzt die Farben.
- **Offen:** Sehr große Karten sind nicht im Spiel geprüft.

## 2026-12-29: Mehr Bilder pro Sekunde

- **Neu:** Der Ordner `shaders`, beschrieben in [skmod.md](skmod.md#shader-von-skyrim-ersetzen), und die Mod [Swift Skyrim](../examples/SwiftSkyrim) mit drei schnelleren Shadern: Spiegelungen, Tiefenunschärfe, Kantenglättung.
- **Im Spiel gemessen** (integrierte Radeon-Grafik, 1920 × 1200, Bilder pro Sekunde, je Ort 7 Sekunden, ohne die Mod drei Läufe, mit ihr zwei):

  | Ort | ohne | mit | mehr |
  |---|---|---|---|
  | Flusswald | 30,1 | 31,7 | 5 % |
  | Flusswald, Blick zum Fluss (ohne: ein Lauf) | 26,1 | 27,4 | 5 % |
  | Wald bei Falkenring | 29,5 | 32,1 | 9 % |
  | Drachenfeste | 40,7 | 44,9 | 10 % |

- **Gleiches Bild:** In vier Szenen nachgerechnet. Die Spiegelungen sind auf den Bildpunkt gleich, bei den anderen beiden weichen höchstens 135 von 2,3 Millionen Bildpunkten um eine von 255 Stufen ab.
- **Zum Vergleich SPS 1.0.79** (Skyrim Performance Solution, Grundeinstellung, ein Lauf an denselben Orten): 29,9 / 25,8 / 29,9 / 39,0. Draußen kein messbarer Unterschied zum Spiel ohne Mod, in der Drachenfeste etwas langsamer. SPS spart Objekte, Schatten und Grafikspeicher, vor allem für stark gemoddete Spiele. In der Drachenfeste zeichnete es 31 % weniger, aber daran liegt es hier nicht. Beide zusammen sind nicht gemessen.
- **Offen:** Nur auf dieser einen Grafikkarte gemessen. Bremst der Prozessor statt der Grafikkarte, hilft die Mod nicht. ENB und Community Shaders sind nicht erprobt.

## 2026-12-29: Eigene Welten, zwei offene Punkte erledigt

- **Gebäude in der Fernsicht:** Turm, Gasthaus, Hof und Ruine waren im Spiel vom Berggipfel aus zu sehen und stehen dort, wo sie von nahem auch stehen. Mist Isle hat jetzt einen Wachturm.
- **Laufwege nach Speichern und Laden:** Acht Wölfe liefen dem Spieler vor dem Speichern und nach dem Laden gleich gut nach, jeweils 7 und 8 von 8 waren nach neun Sekunden da oder fast da.
