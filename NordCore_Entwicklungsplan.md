# NordCore – Entwicklungsplan

**Stand:** 27. Dezember 2026  
**Status:** Konzept und flexible Entwicklungsroadmap  
**Projektname:** NordCore (Arbeitstitel)  
**Zielplattform:** Skyrim Special Edition / Anniversary Edition auf Windows, weitere Varianten nach Bedarf

---

## 1. Projektidee und Vision

NordCore soll das Modding von Skyrim so zugänglich machen, wie es bei Minecraft durch Modloader, Launcher und Modpacks bereits in großen Teilen üblich ist. Ein Nutzer soll nicht erst lernen müssen, welche Dateien in welchen Ordner gehören, welche Frameworks installiert werden müssen, welche Ladereihenfolge richtig ist und welche zusätzlichen Programme er manuell starten muss.

Langfristig soll der Nutzer Skyrim installieren, NordCore einrichten, Mods auswählen und spielen können. Für fortgeschrittene Nutzer und Entwickler sollen alle wichtigen Entscheidungen trotzdem nachvollziehbar und veränderbar bleiben.

NordCore soll nicht nur ein weiterer Modmanager werden. Es soll sich schrittweise zu einer offenen Modding-Plattform entwickeln, die bestehende Skyrim-Mods unterstützt, neue Mods über eine einheitliche Schnittstelle ermöglicht und die Installation, Kompatibilität, Aktualisierung und gemeinsame Nutzung von Modpacks vereinfacht.

Der vorhandene Skyrim-Modding-Bestand ist dabei eine Stärke, kein Hindernis. Bestehende Mods sollen möglichst ohne Änderungen durch ihre Autoren nutzbar bleiben. Neue Funktionen sollen auf vorhandenen Technologien aufbauen, sofern diese geeignet sind. Es ist nicht das Ziel, Skyrim, SKSE oder alle bestehenden Werkzeuge neu zu entwickeln.

### Was NordCore ausmacht

Diese drei Punkte gehen bei jeder Entscheidung vor:

1. **Einfachheit:** Mods zu benutzen und selbst zu schreiben ist so leicht wie möglich. Dazu gehören eine Datei je Mod (`.skmod`), eine leicht zu lernende Skriptsprache und verständliche Fehlermeldungen.
2. **Kompatibilität:** NordCore-Mods laufen neben allen anderen Mods. Niemand muss vorhandene Mods umschreiben, und NordCore sperrt nichts aus, was Skyrim und SKSE können. Eigene Mods sollen möglichst alles tun können.
3. **Gute Dokumentation:** Was man wie machen kann, steht auf Deutsch mit fertigen Beispielen in der Anleitung. Eine Funktion ist erst fertig, wenn sie dort steht.

### Zielgruppen

- Einsteiger, die Skyrim modden möchten, ohne sich durch zahlreiche Anleitungen zu arbeiten.
- Erfahrene Spieler, die mehr Kontrolle, Übersicht und reproduzierbare Installationen wünschen.
- Modpack-Ersteller, die eine vollständige Konfiguration weitergeben können möchten.
- Modentwickler, die eine verständliche, dokumentierte und möglichst versionsstabile API nutzen möchten.

### Was ausdrücklich noch nicht festgelegt wird

Dieser Plan beschreibt Funktionen, Ziele, Entwicklungsreihenfolge und Erfolgskriterien. Er definiert bewusst keine endgültigen Ordnerpfade, Projektaufteilung, Klassenhierarchie, Dateispezifikation, API-Signaturen, Oberflächengestaltung oder verbindlichen Technologieentscheidungen.

Der Name NordCore und ein mögliches eigenes Paketformat sind Arbeitstitel. Entscheidungen werden getroffen, wenn die betreffende Funktion entwickelt wird und ausreichend praktische Erkenntnisse vorliegen. Meilensteine dürfen unterteilt, zusammengelegt oder umsortiert werden, solange ein funktionierender Zwischenstand erhalten bleibt.

---

## 2. Entwicklungsprinzip: sichtbarer Fortschritt statt monatelanger Grundlagenarbeit

Die Entwicklung soll motivierend bleiben und möglichst häufig ein sichtbares Ergebnis liefern. Statt zuerst die gesamte Architektur zu entwerfen und erst Monate später eine brauchbare Anwendung zu bekommen, beginnt NordCore mit einer eigenen Desktop-Oberfläche. Diese wird sofort mit kleinen, echten Funktionen verbunden und wächst anschließend als bereits benutzbare Anwendung weiter.

### Regeln für den Entwicklungsalltag

1. **Oberfläche und Funktion gemeinsam entwickeln.** Ein neuer Bereich darf zunächst als Entwurf existieren, erhält aber möglichst zeitnah mindestens eine echte Funktion. Nicht funktionierende Aktionen werden klar als solche gekennzeichnet.
2. **Vertikale Entwicklung.** Eine Funktion wird von der Benutzerinteraktion bis zum tatsächlichen Ergebnis in einem kleinen Umfang umgesetzt, bevor die nächste große Funktion begonnen wird.
3. **Kleine Erfolgserlebnisse.** Eine Aufgabe soll möglichst innerhalb einer Sitzung ein überprüfbares Ergebnis liefern. Größere technische Probleme werden in einzelne Experimente zerlegt.
4. **Regelmäßig im echten Spiel testen.** Sobald Modding-Funktionen existieren, müssen sie nicht nur in Unit-Tests, sondern auch mit Skyrim überprüft werden.
5. **Zwischenstände behalten.** Jede abgeschlossene Funktion wird gesichert, idealerweise als Git-Commit. Meilensteine bekommen nachvollziehbare Versionen oder interne Releases.
6. **Sidequests zulassen.** Wer gerade keine Lust auf den Dependency Resolver hat, kann beispielsweise die Modübersicht, Fehleranzeige oder eine kleine Beispielmod verbessern.
7. **Keine Fortschrittsillusion.** Eine fertige Schaltfläche zählt nicht als fertige Funktion, wenn sie noch nichts ausführt. Mock-Daten und Platzhalter werden als solche behandelt.
8. **Kein unnötiges Overengineering.** Nur die Architekturentscheidungen treffen, die für die aktuelle Aufgabe und absehbare Erweiterungen erforderlich sind.
9. **Wiedereinstieg erleichtern.** Nach einer Sitzung wird kurz notiert, was funktioniert, was offen ist und mit welcher kleinen Aufgabe man beim nächsten Mal starten kann.

### Questgrößen als Orientierung

| Questtyp | Zielgröße | Beispiel |
|---|---|---|
| Miniquest | 5–15 Minuten | Spielversion anzeigen |
| Normale Quest | 15–45 Minuten | Installationsauswahl speichern |
| Große Quest | 1–2 Stunden | Startstatus und Fehlerbehandlung |
| Bossquest | Mehrere Sitzungen | Eigene Runtime in Skyrim integrieren |
| Sidequest | Frei wählbar | Design verbessern, Beispielmod schreiben |

Die Zeiten sind keine Vorgabe und kein Maßstab für Leistung. Komplexe technische Probleme dürfen mehr Zeit benötigen. Wenn sich eine Aufgabe festfährt, wird sie in Diagnose, Experiment und Umsetzung geteilt.

---

## 3. Geplante Funktionsbereiche

Die folgenden Bereiche beschreiben Verantwortlichkeiten, keine verbindliche Softwarestruktur.

| Bereich | Verantwortung |
|---|---|
| Desktop-Anwendung | Oberfläche, Navigation, Konfiguration, Status und Bedienung |
| Spielintegration | Skyrim finden, Installation und Version prüfen, Spiel starten |
| Instanzverwaltung | Unabhängige Modprofile, Einstellungen und reproduzierbare Spielumgebungen |
| Paketverwaltung | Mods erkennen, importieren, installieren, aktualisieren und entfernen |
| Legacy Converter | Bestehende Modarchive und Installationsregeln in einen einheitlichen Standard überführen |
| Kompatibilitätsanalyse | Abhängigkeiten, Ladereihenfolge, Dateikonflikte, Datensatzkonflikte und Versionsprobleme |
| Runtime | Eigene Mods innerhalb des Spiels laden und gemeinsame Dienste bereitstellen |
| Modding API und SDK | Zugängliche Schnittstellen, Beispiele und Entwicklungswerkzeuge |
| Modpacks | Vollständige Konfigurationen exportieren und reproduzierbar installieren |
| Diagnose | Logs, Startprobleme, Installationsberichte und mögliche Ursachen von Abstürzen |

Diese Bereiche können anfangs in wenigen Komponenten umgesetzt und erst bei tatsächlichem Bedarf getrennt werden.

---

# 4. Entwicklungsroadmap

## Phase 1 – The Foundation: eigene Oberfläche und erster funktionierender Launcher

**Ziel:** Von Beginn an eine echte Desktop-Anwendung besitzen, die aussieht und sich bedient, wie der Entwickler es sich vorstellt, und Skyrim bereits starten kann.

Oberfläche und Spielintegration werden bewusst parallel entwickelt. Eine endgültige Gestaltung muss nicht vor Beginn aller technischen Arbeiten abgeschlossen sein.

### 1A – Oberfläche

- [x] Eigene visuelle Richtung und Bedienkonzept ausprobieren.
- [ ] Hauptfenster mit Navigation und Startseite entwickeln.
- [x] Spielstatus und aktive Instanz sichtbar machen.
- [ ] Bereiche für Mods, Instanzen, Einstellungen und später benötigte Funktionen vorbereiten.
- [ ] Einheitliche Komponenten für Buttons, Listen, Dialoge und Statusmeldungen entwickeln, sobald Wiederverwendung sinnvoll wird.
- [ ] Persönliche Einstellungen speichern und beim Neustart wiederherstellen.
- [ ] Dark und Light Mode, wenn dies früh zur gewünschten Nutzererfahrung gehört.

### 1B – Skyrim-Erkennung und Spielstart

- [x] Eine vorhandene Skyrim-Installation automatisch finden.
- [ ] Store-spezifische Installationen berücksichtigen; Steam zuerst, GOG und weitere Varianten nach Bedarf.
- [x] Manuelle Auswahl als zuverlässigen Fallback ermöglichen.
- [ ] Installationsdateien und Spielversion zuverlässig prüfen.
- [x] Erkannte Installation und Version in der Oberfläche anzeigen.
- [x] Skyrim über einen für die Installation geeigneten Startweg ausführen.
- [x] Grafikoptionen des Bethesda-Launchers in NordCore anbieten, da der Direktstart ihn umgeht.
- [x] Startfehler verständlich anzeigen und protokollieren.
- [x] Laufenden Spielprozess und dessen Beendigung erkennen.

### Sichtbares Ergebnis

Die Anwendung erkennt Skyrim, zeigt die Spielinformationen und startet es über einen funktionierenden Play-Button. Wird Skyrim beendet, aktualisiert sich der Status. Bei Problemen erhält der Nutzer eine verständliche Meldung.

**Erstes internes Release:** Ein eigener, tatsächlich benutzbarer Skyrim-Launcher. Eine aufwendige Modding-Runtime ist dafür noch nicht notwendig.

**Abnahme:** Nach einem Neustart der Anwendung bleiben die Einstellungen erhalten. Ein gültiges Skyrim lässt sich starten; ein ungültiger Installationspfad führt nicht zu einem unerklärlichen Absturz.

---

## Phase 2 – Instances & Profiles: Spielumgebungen verwalten

**Ziel:** Zwischen verschiedenen Skyrim-Konfigurationen wechseln können, ähnlich wie bei Minecraft-Instanzen.

### Funktionen

- [x] Instanzen oder Profile erstellen, benennen, auswählen und löschen.
- [ ] Eine Vanilla-Konfiguration und mindestens eine getrennte Mod-Konfiguration verwalten.
- [ ] Spielbezogene Konfigurationen, aktivierte Mods und weitere profilabhängige Einstellungen unterscheiden.
- [ ] Speicherstände auf Wunsch getrennt behandeln und vor riskanten Änderungen sichern.
- [x] Profilwechsel und Start über die Oberfläche ermöglichen.
- [x] Änderungen möglichst reversibel anwenden und ursprüngliche Dateien schützen.
- [x] Ein gewähltes Profil nach Neustart wiederherstellen.

### Technische Untersuchung

Es ist zu prüfen, ob eine verwaltete Deployment-Strategie, Verknüpfungen, ein virtuelles Dateisystem oder eine Kombination sinnvoll ist. Der erste Prototyp darf einen einfachen, kontrollierten Ansatz verwenden, sofern er keine fremden Dateien unbemerkt überschreibt.

Zu berücksichtigen sind insbesondere Spielversion, Startparameter, Konfiguration, Speicherstände sowie Dateien, die außerhalb des üblichen Mod-Datenbereichs installiert werden müssen. Eine Instanz muss nicht zwingend eine vollständige Kopie des Spiels sein.

### Sichtbares Ergebnis

Zwei unterschiedliche Profile sind auswählbar und starten mit der vorgesehenen Konfiguration. Die ursprüngliche Installation bleibt nachvollziehbar und wiederherstellbar.

**Abnahme:** Ein Wechsel zurück zum Vanilla-Profil stellt den vorherigen verwalteten Zustand wieder her. Fremde Dateien werden nicht unbemerkt entfernt.

---

## Phase 3 – Legacy Awakening: erste Mods importieren und konvertieren

**Ziel:** Frühe praktische Unterstützung des existierenden Skyrim-Modding-Ökosystems, ohne auf eine eigene Runtime oder eine Beteiligung der ursprünglichen Modautoren warten zu müssen.

### 3A – Erste Modinstallation

- [x] Ein einfaches vorhandenes Modarchiv importieren.
- [x] Dateitypen und Verzeichnisvarianten erkennen.
- [x] Die Mod in der Oberfläche mit Name, Version und Status anzeigen, soweit bekannt.
- [x] Installationsvorschau anbieten.
- [ ] Eine einfache Ressourcen- oder Plugin-Mod installieren, aktivieren und im Spiel prüfen.
- [x] Mod deaktivieren und verwaltete Änderungen sauber zurücknehmen.
- [x] Installationsfehler protokollieren.

### 3B – Einheitliche Paketbeschreibung

Ein eigenes, offenes Paketformat beziehungsweise eine standardisierte Paketbeschreibung soll festlegen, wie NordCore Mods versteht. Ob dafür ein eigenes Archiv, ein Manifest neben Originaldateien oder eine andere Darstellung genutzt wird, bleibt zunächst offen.

Mögliche Inhalte:

- Eindeutige Paketidentität, Anzeigename und Version.
- Herkunft und Originalautor, soweit verlässlich bekannt.
- Unterstützte Spielversionen und Editionen.
- Harte, optionale oder inkompatible Abhängigkeiten.
- Installationsregeln und Benutzeroptionen.
- Ressourcen, native Plugins, Engine-Plugins und Runtime-Einstiegspunkte.
- Hinweise zu Lizenz und Weiterverbreitung, Quellarchive und Prüfsummen.
- Konvertierungsversion, Warnungen und offene Entscheidungen.

Eine unbekannte Angabe darf nicht durch eine erfundene Version, einen geratenen Autor oder eine unbelegte Kompatibilitätsbehauptung ersetzt werden.

### 3C – Legacy Converter

NordCore soll reguläre Skyrim-Mods analysieren und in die eigene Paketdarstellung überführen können. Originaldateien werden dabei erhalten. Der Converter darf nicht ungefragt Modlogik verändern.

| Konvertierungsstufe | Beschreibung |
|---|---|
| 1: Wrapping | Originaldateien unverändert übernehmen, strukturierte Metadaten und Installationsregeln ergänzen |
| 2: Semantische Konvertierung | Unterstützte Datensatzänderungen erkennen und in überprüfbare, kombinierbare Patch-Operationen übertragen |
| 3: Native Portierung | Vorhandene Modlogik auf die neue API portieren, sofern Quellcode, Berechtigungen und technische Möglichkeiten vorliegen |

Stufe 1 ist das frühe Hauptziel. Stufe 2 ist eine spätere Erweiterung. Eine universelle automatische Übersetzung beliebiger nativer DLLs oder kompilierter Skripte in C# ist kein realistisches Versprechen.

#### Erste Konvertierungsfunktionen

- [x] ZIP-Archive unterstützen; 7z und RAR je nach Bedarf ergänzen.
- [ ] Verschachtelte Archive und Varianten der Ordneranordnung erkennen.
- [ ] ESP-, ESM-, ESL-, BSA-, Ressourcen-, Skript- und SKSE-Dateien klassifizieren.
- [ ] Metadaten, bekannte Abhängigkeiten und benötigte Master-Plugins soweit möglich ermitteln.
- [ ] Konvertierungsbericht erzeugen: erkannt, übernommen, ungeklärt, nicht unterstützt.
- [ ] Unbekannte oder mehrdeutige Installationen zur Benutzerentscheidung vorlegen.
- [ ] Originaldateien und Prüfsummen nachvollziehbar erhalten.
- [ ] Konvertierte Mods im Spiel mit der herkömmlich installierten Variante vergleichen.

#### FOMOD-Unterstützung

FOMOD-Installer enthalten häufig XML-basierte Auswahl- und Installationsregeln. NordCore soll diese auswerten, dem Nutzer Optionen verständlich präsentieren, gewählte Einstellungen speichern und die dazugehörigen Dateien reproduzierbar installieren. Erforderliche Dateien, bedingte Regeln, Prioritäten und Abhängigkeiten müssen berücksichtigt werden.

Komplexe oder nicht unterstützte Varianten dürfen nicht stillschweigend falsch ausgeführt werden. Eine manuelle Auswahl oder ein vorhandener kompatibler Installer ist ein sinnvoller Fallback.

### Sichtbares Ergebnis

Der Nutzer zieht ein übliches Skyrim-Modarchiv in die Anwendung, erhält einen verständlichen Konvertierungsbericht, aktiviert die Mod und sieht die Wirkung im Spiel.

**Abnahme:** Mindestens eine Ressourcenmod und eine einfache Plugin-Mod funktionieren. Eine fehlerhafte oder unbekannte Mod wird sicher abgelehnt oder erfordert eine Entscheidung. Installieren und Deaktivieren verändern keine unbeteiligten Dateien.

---

## Phase 4 – The Runtime: vom Modmanager zum echten Modloader

**Ziel:** Eigene Mods innerhalb von Skyrim ausführen, ohne das bestehende native Modding-System ersetzen zu müssen.

### Technische Untersuchungen

- SKSE als bestehenden Einstiegspunkt in die Engine betrachten.
- CommonLibSSE-NG und gegebenenfalls SkyrimForge als Kandidaten für Engine-Anbindung und C#-Integration untersuchen.
- Feststellen, welche Schnittstellen bereits vorhanden sind und welche NordCore selbst bereitstellen muss.
- Versionskompatibilität von Spiel, SKSE, Runtime und nativen DLLs prüfen.
- Lizenzbedingungen vor einer verbindlichen Übernahme fremder Komponenten klären.

### Runtime-Prototyp

- [x] SKSE und erforderliche Komponenten erkennen und passend zur Spielversion einrichten.
- [x] Einen überprüfbaren Spielstart über SKSE ermöglichen.
- [ ] Eigenen Runtime-Code im Spiel initialisieren.
- [ ] Eine Debug-Meldung oder Benachrichtigung im Spiel anzeigen.
- [ ] Ein erstes externes NordCore-Modpaket erkennen und laden.
- [ ] Einen kleinen Mod-Lebenszyklus definieren und praktisch testen.
- [ ] Einen tatsächlichen Spiel-Event an eine externe Mod weiterreichen.
- [x] Runtime-Status und Fehler der Mods in der Desktop-Anwendung anzeigen (im Spielbericht).

Die offenen Punkte sind gebaut und ohne Spiel getestet. Abgehakt werden sie erst nach dem ersten Lauf im echten Spiel.

### Erste Testmod: Bounty Hunter

Die Mod reagiert auf einen geeigneten Spiel-Event und gibt dem Spieler beispielsweise Gold für einen besiegten Gegner. Die Höhe der Belohnung kann später konfigurierbar werden.

Das Beispiel soll zeigen, dass NordCore nicht nur Dateien installiert, sondern tatsächlich externe Modlogik mit dem Spiel verbindet.

### Sicherheits- und Stabilitätsprinzipien

Native Plugins und C#-Mods können Code mit den Rechten des Spielprozesses ausführen. NordCore prüft Herkunft, Integrität und deklarierte Kompatibilität, verspricht aber keine vollständige Sandbox oder Unbedenklichkeit beliebigen Modcodes.

Managed Exceptions sollen möglichst nachvollziehbar behandelt werden. Ein nativer Speicherfehler kann trotzdem den gesamten Spielprozess abstürzen. Fehlerdiagnose muss diese Grenze offen kommunizieren.

### Sichtbares Ergebnis

Eine eigens entwickelte Mod wird vom NordCore-Loader erkannt, reagiert auf ein echtes Spielereignis und zeigt eine Wirkung im Spiel. Alte Mods können parallel aktiv bleiben.

**Abnahme:** Start, Initialisierung und mindestens ein Spielereignis funktionieren mit einer bewusst gewählten, unterstützten Skyrim-Version. Fehlende Voraussetzungen werden vor oder beim Start verständlich gemeldet.

---

## Phase 5 – Intelligent Modding: Abhängigkeiten und Konflikte

**Ziel:** NordCore hilft nicht nur bei der Installation, sondern versteht zunehmend, welche Mods miteinander funktionieren können.

### Abhängigkeitsverwaltung

- [ ] Erforderliche und optionale Abhängigkeiten unterscheiden.
- [ ] Versionen und Versionsbereiche vergleichen.
- [ ] Fehlende Master-Plugins sowie bekannte Framework-Abhängigkeiten melden.
- [ ] Inkompatibilitäten und zyklische Abhängigkeiten erkennen.
- [ ] Geeignete Versionen vorschlagen und Downloadquellen anzeigen.
- [ ] Installation benötigter Komponenten automatisieren, soweit Plattformrechte und Downloadbedingungen dies erlauben.
- [ ] Entscheidungen eines Profils nachvollziehbar speichern.

Einfache Abhängigkeits- und Kompatibilitätsprüfungen beginnen bereits in den früheren Phasen. Der vollständige Resolver wird erst hier ausgebaut.

### Unterschiedliche Konfliktarten

| Konflikt | Behandlung |
|---|---|
| Fehlende Abhängigkeit | Start verhindern oder gezielt auflösen |
| Dateikonflikt | Überschreibungspriorität anzeigen und auswählbar machen |
| Plugin-Ladereihenfolge | Master-Abhängigkeiten und bewährte Sortierregeln beachten |
| Datensatzkonflikt | Veränderte Felder vergleichen und mögliche Kombination erklären |
| Native Hooks | Bekannte Inkompatibilitäten melden; nicht blind zusammenführen |
| Skripte und Quests | Bekannte Risiken erkennen, manuelle Entscheidung ermöglichen |
| Savegame-Kompatibilität | Änderungen und bekannte Risiken beim Entfernen von Mods erklären |

Die Priorität von Ressourcendateien und die Ladefolge von Engine-Plugins sind verschiedene Probleme. Eine automatische Sortierung löst nicht automatisch alle inhaltlichen Konflikte.

### Semantischer Legacy Converter

Bei geeigneten ESP-/ESM-/ESL-Datensätzen soll NordCore vorhandene Änderungen analysieren und in eine nachvollziehbare Patch-Darstellung überführen.

Beispiel: Eine Waffenmod ändert den Schaden, eine zweite das Gewicht derselben Waffe. Anstatt den gesamten später geladenen Datensatz ungeprüft gewinnen zu lassen, könnte NordCore die unabhängigen Änderungen zusammenführen.

Mögliche Operationen sind Setzen, Addieren, Multiplizieren, Anhängen, Entfernen oder Ersetzen. Jede Operation benötigt definierte Prioritäts- und Konfliktregeln. Die Semantik des ursprünglichen Mods darf nicht aus einem bloßen Zahlenunterschied geraten werden.

- [ ] Erstes Datensatzformat auswählen, beispielsweise Waffen oder einfache Rezepte.
- [ ] Ausgangszustand und Änderungen mit stabilen Datensatzreferenzen vergleichen.
- [ ] Unterstützte Felder und nicht unterstützte Bereiche unterscheiden.
- [ ] Vorschläge mit Herkunft und erwarteter Wirkung anzeigen.
- [ ] Kompatibilitätspatch erzeugen oder einen geeigneten Runtime-Patch nutzen.
- [ ] Patches mit Originalen vergleichen und im Spiel testen.
- [ ] Jeden Eingriff deaktivierbar und reproduzierbar machen.

Bei unbekannter Absicht, fehlenden Master-Dateien oder komplexen Datensätzen bleibt die Mod im unveränderten Legacy-Modus. Eine automatische Zusammenführung darf keine Quests, Skripte oder Savegame-Referenzen unbemerkt beschädigen.

### Sichtbares Ergebnis

Zwei Testmods werden importiert. NordCore zeigt ihren Konflikt verständlich an und kann bei einem sicher unterstützten Fall einen überprüfbaren Kompatibilitätspatch erzeugen. Ein nicht automatisch lösbarer Konflikt wird ausdrücklich gemeldet.

---

## Phase 6 – The Modding API: eigene Mods entwickeln

**Ziel:** Neue Mods sollen über eine verständliche, möglichst stabile Schnittstelle erstellt werden können. Die API wächst anhand echter Testmods statt anhand einer vorab vollständig festgelegten Klassenhierarchie.

### Mögliche API-Bereiche

- Modinitialisierung, Lebenszyklus und Logging.
- Events für Spielstart, Speicherstände, Spieleraktionen und NPCs.
- Zugriff auf Spieler, Inventar, Waffen, Rüstungen, NPCs und andere Engine-Objekte.
- Konfiguration, Standardwerte und UI-basierte Mod-Einstellungen.
- Persistente Moddaten mit Savegame-Integration und Versionsmigration.
- Kommunikation zwischen Mods und optionale gemeinsame Dienste.
- Registries und deklarative Änderungen dort, wo die Engine dies sinnvoll unterstützt.
- Erweiterungspunkte für weitere Frameworks und Kompatibilitätsregeln.

Eine neue API kann nicht jede Einschränkung der Creation Engine beseitigen. Insbesondere das dynamische Anlegen neuer Engine-Datensätze, das Speichern von IDs und die Lebensdauer von Engine-Objekten benötigen eigene technische Nachweise. Engine-Zugriffe müssen auf die vorgesehenen Threads und Lebenszyklusphasen begrenzt werden.

### Testmods als Entwicklungsquests

| Testmod | Sichtbare Funktion | Erprobte API |
|---|---|---|
| Bounty Hunter | Goldbelohnung für besiegte Gegner | Events und Spielerzugriff |
| Dynamic Weapons | Waffenwerte ändern sich durch Verwendung | Datensätze, Persistenz und Events |
| Survival Core | Zusätzliche Ausdauer- oder Temperaturmechaniken | Updates, Spielerzustand und UI |
| Dynamic Economy | Händlerpreise reagieren auf Ereignisse | NPCs und Wirtschaftssystem |
| Waypoints | Eigene Reiseziele verwalten | Weltzugriff, Benutzeroberfläche und Savegame |

Diese Mods sind freiwillige Entwicklungsprojekte, keine Pflicht für ein erstes Release. Der jeweils kleinste funktionsfähige Umfang genügt als API-Nachweis.

### Entwicklerfreundlichkeit

- Kleine Beispiele mit nachvollziehbarem Einstieg.
- Dokumentierte, versionierte API statt unkommentierter Engine-Zugriffe.
- Modvorlagen und SDK, sobald die ersten Schnittstellen praktisch erprobt sind.
- Kompatibilitätskriterien und klare Fehlermeldungen für nicht unterstützte Spielversionen.
- Möglichst wenig Zwang, bereits existierende Mods auf NordCore umzuschreiben.

**Sichtbares Ergebnis:** Ein Entwickler kann mit einer dokumentierten minimalen API selbst eine neue NordCore-Mod schreiben, installieren und in Skyrim testen.

---

## Phase 7 – The Modpack Era: reproduzierbare Modpacks und Downloads

**Ziel:** Ein eingerichtetes Skyrim-Profil lässt sich zuverlässig mit anderen teilen und später wiederherstellen.

### Funktionen

- [ ] Aktive Mods, Herkunft, Versionen und Prüfsummen exportieren.
- [ ] Gewählte Installer-Optionen, Prioritäten und Kompatibilitätspatches speichern.
- [ ] Spielversion und erforderliche Frameworks dokumentieren.
- [ ] Einen eindeutigen, reproduzierbaren Installationsplan erzeugen.
- [ ] Modpack in einem frischen Profil importieren.
- [ ] Fehlende oder nicht mehr verfügbare Dateien verständlich anzeigen.
- [ ] Updates zunächst als nachvollziehbare Änderungen vorschlagen.
- [ ] Vor größeren Updates den bisherigen Zustand sichern und Rückkehr ermöglichen.

Downloadintegration, etwa für Nexus Mods, soll die offiziell verfügbaren Schnittstellen und deren Einschränkungen respektieren. Ein vollständiger automatischer Download ohne erforderlichen Account, Klicks oder Berechtigungen darf nicht versprochen werden.

Modpacks sollen primär Referenzen, Versionen, Konfigurationen und eigene zulässige Patches teilen, nicht ungefragt fremde Originaldateien bündeln.

**Sichtbares Ergebnis:** Ein in NordCore erstelltes Modpack lässt sich auf einer frischen kompatiblen Installation nachvollziehbar wieder einrichten. Nicht verfügbare Inhalte werden offen ausgewiesen.

---

## Phase 8 – Community, Diagnose und öffentliche Version

**Ziel:** NordCore wird als eigenständige, dokumentierte Plattform auch für andere Nutzer und Entwickler brauchbar.

### Mögliche Erweiterungen

- Gemeinschaftlich gepflegte Kompatibilitäts- und Konvertierungsregeln, eindeutig an Versionen oder Prüfsummen gekoppelt.
- Modsuche, Updateinformationen und verwaltete Downloadquellen.
- Import bestehender Modmanager-Profile, sofern deren Datenformate und Rechte dies erlauben.
- Automatisierte externe Werkzeuge und Patchgeneratoren.
- Start- und Installationsdiagnose mit konkreten Handlungsvorschlägen.
- Crashreport-Auswertung einschließlich möglicher, aber nicht garantiert eindeutiger Ursachen.
- Eine sichere Möglichkeit zum Erstellen von Diagnosepaketen ohne sensible Pfade, Schlüssel oder Zugangsdaten.
- **Fest geplant:** Oberfläche auf Deutsch und Englisch, spätestens zur öffentlichen Version.
- Öffentliche Dokumentation, Fehlerberichte und Entwicklerbeispiele.
- Weitere Skyrim-Versionen, VR oder andere Plattformen nur nach praktischer Validierung.

Die Kompatibilitätsdatenbank soll im ersten Schritt überprüfbare Regeln bereitstellen, nicht automatisch unbekannten Code ausführen. Regeln benötigen Herkunft, Gültigkeitsbereich, Versionierung und eine Möglichkeit zur Rücknahme.

**Sichtbares Ergebnis:** Andere Nutzer können die Anwendung anhand einer Anleitung installieren, erste Mods verwenden und verständliche Fehlerberichte liefern, ohne dass der Entwickler jede Installation persönlich betreuen muss.

---

## 5. Technische Optionen – bewusst noch nicht endgültig

Die folgenden Technologien sind Recherche- und Entscheidungskandidaten. Sie werden nicht allein deshalb eingebunden, weil sie existieren.

| Bereich | Kandidaten | Entscheidungsgrundlage |
|---|---|---|
| Desktop-UI | C# mit WPF / .NET, ggf. Alternativen | Gewünschtes Design, Entwicklungsgefühl, Windows-Integration |
| Einstellungen und Metadaten | Dateibasierte Speicherung, SQLite | Umfang, Abfragen, Migrationen, Robustheit |
| Archivverarbeitung | .NET-Bibliotheken oder geeignete Archivwerkzeuge | Formatunterstützung, Sicherheit, Lizenz |
| Engine-Anbindung | SKSE, CommonLibSSE-NG | Unterstützte Runtime-Versionen, vorhandene Schnittstellen |
| Managed Runtime | SkyrimForge oder eine eigene kleine Host-Lösung | Machbarkeit, Wartung, Interoperabilität, Lizenz |
| Plugin-Analyse | Mutagen | Datensatzunterstützung und referenzsicheres Lesen/Schreiben |
| Patchgenerierung | Mutagen, Synthesis, SkyPatcher | Offline- oder Runtime-Patches, passende Semantik |
| Ladereihenfolge | Regelliste des LOOT-Projekts, eigene Sortierung (entschieden, siehe `docs/entscheidungen.md`) | Vergleich mit LOOT, eigene ergänzende Regeln |
| Installation | Verwaltetes Deployment, Links, virtuelles Dateisystem wie USVFS | Rücknahme, Kompatibilität, Dateisperren, Komplexität |

Insbesondere SkyrimForge ist laut Projektbeschreibung eine .NET-Integration innerhalb von Skyrim und nutzt SKSE sowie weitere Voraussetzungen. Seine GPL-Lizenzbedingungen sind vor Verwendung, Weitergabe oder einer eigenen darauf aufbauenden API gesondert zu prüfen. Das Projekt ist ein Kandidat, kein bereits getesteter oder beschlossener Bestandteil.

### Umgang mit bestehenden Technologien

Vor einer Integrationsentscheidung wird ein kleines Experiment durchgeführt. Dabei wird geklärt:

- Funktioniert die Technologie mit der ausgewählten Skyrim-Version tatsächlich?
- Lässt sie sich aus NordCore heraus sinnvoll bedienen?
- Welche Wartungs- und Lizenzfolgen entstehen?
- Können wir sie bei Bedarf austauschen?
- Ist die Integration einfacher und zuverlässiger als eine kleine eigene Lösung?

---

## 6. Qualitäts- und Sicherheitsgrundsätze

Ein Modloader greift in eine vorhandene Spielumgebung ein. Schutz vor unbeabsichtigtem Datenverlust gehört daher von Anfang an zum Produkt.

- **Originale schützen:** Nie unbekannte Dateien ohne Warnung überschreiben oder löschen. Konvertierung soll das Originalarchiv erhalten.
- **Transaktionen:** Installation, Aktualisierung und Entfernung möglichst in überprüfbare Schritte mit Wiederherstellung aufteilen.
- **Sichere Archive:** Eingaben auf ungültige Pfade, Traversal, unzulässige Links, übergroße Entpackmengen und Dateinamenskollisionen prüfen.
- **Savegames:** Backups und Hinweise bei Modentfernung anbieten. Ein Rollback der Dateien allein garantiert keine Wiederherstellung eines bereits veränderten Spielstands.
- **Integrität:** Prüfsummen, Herkunft, Versionen und erwartete Installationsziele festhalten. Prüfsummen beweisen keine Vertrauenswürdigkeit.
- **Fehlerbehandlung:** Keine stillen Fallbacks, die ein anderes oder beschädigtes Modsetup starten. Stattdessen gezielte Meldungen und eine Rückkehrmöglichkeit.
- **Keine Blackbox:** Bei automatischer Konfliktauflösung erklären, welche Mods, Dateien oder Datensätze betroffen sind und warum eine Regel angewandt wurde.
- **Tests:** Parser, Resolver, Konverter und Deployment mit eigenen Testdaten prüfen. Automatisierte Tests durch reale Skyrim-Tests ergänzen.
- **Rechte:** Originalautor und Herkunft respektieren. Konvertierte Fremdmods nicht ohne passende Erlaubnis weiterveröffentlichen.
- **Lizenzen:** Eigene Open-Source-Lizenz erst verbindlich festlegen, sobald die einzubindenden Abhängigkeiten bewertet wurden.

---

## 7. Release- und Teststrategie

Jeder Meilenstein soll unabhängig vom Endziel bereits einen Nutzen liefern. Versionsnummern und konkrete Termine bleiben flexibel.

| Zwischenstand | Benutzbarer Funktionsumfang |
|---|---|
| Launcher | Skyrim erkennen, anzeigen und starten |
| Profiles | Zwischen kontrollierten Spielprofilen wechseln |
| Legacy | Erste vorhandene Mods sicher importieren und installieren |
| Runtime | Eigene externe Mod reagiert im Spiel |
| Compatibility | Abhängigkeiten und ausgewählte Konflikte sinnvoll behandeln |
| API | Eine neue NordCore-Mod anhand dokumentierter Beispiele entwickeln |
| Modpacks | Vollständige Profile exportieren und wiederherstellen |
| Public Beta | Andere Nutzer können ohne persönliche Anleitung starten |

Für jedes Release werden bekannte Einschränkungen, unterstützte Skyrim-Versionen, getestete Modarten und Rückkehrmöglichkeiten dokumentiert. Ein nicht im echten Spiel getesteter Stand wird auch als solcher gekennzeichnet.

### Definition of Done für einzelne Quests

Eine Aufgabe gilt als abgeschlossen, wenn:

- das vereinbarte kleine Ziel erreicht ist,
- die Funktion tatsächlich ausprobiert wurde,
- ein offensichtlicher Fehlerfall berücksichtigt wurde,
- relevante automatisierte Tests vorhanden sind, wenn sie sinnvoll und möglich sind,
- der aktuelle Stand gesichert ist,
- der nächste mögliche Schritt erkennbar ist.

---

## 8. Konkreter Start: die erste Entwicklungssitzung

Die erste Sitzung beginnt nicht mit einem riesigen Repository, einem vollwertigen Paketformat oder der vollständigen Runtime.

1. Eigenes Desktop-Fenster erstellen und ein visuelles Grundkonzept ausprobieren.
2. Einen Bereich für das erkannte Spiel und einen Play-Button einbauen.
3. Zunächst eine manuell gewählte Skyrim-Installation validieren.
4. Die erste echte Spielinformation, etwa Installationsstatus oder Version, anzeigen.
5. Skyrim aus der Anwendung starten und einen Startfehler verständlich behandeln.
6. Den erreichten Stand sichern.
7. Als nächste kleine Quest automatische Erkennung, gespeicherte Einstellungen oder Prozessstatus auswählen.

**Erstes persönliches Erfolgserlebnis:** Skyrim aus einer von dir selbst gestalteten Anwendung starten.

### Optionale Sidequests für zwischendurch

- Logo, Name oder Farbschema ausprobieren.
- Modkarten und Instanzübersicht mit gekennzeichneten Testdaten gestalten.
- Einen kleinen Archiv-Analyzer als Experiment bauen.
- Eine Testmod in bestehendem Skyrim-Modding entwickeln, um die Engine besser kennenzulernen.
- Einen Konfliktsimulator mit künstlichen Datensätzen implementieren.
- Eine Diagnoseansicht oder ein Live-Log-Panel bauen.

Sidequests sollen die Motivation stützen, nicht zusätzliche Verpflichtungen schaffen. Nach Abschluss kann ohne großen Wiederanlauf zur Hauptquest zurückgekehrt werden.

---

## 9. Offene Entscheidungen

- Welche Skyrim-Version und welcher Store werden als erstes tatsächlich unterstützt?
- Wie soll die eigene Oberfläche aussehen und welche Bedienphilosophie hat sie?
- Welche Form der Instanztrennung funktioniert praktisch und reversibel?
- Wie sieht die erste minimale Paketbeschreibung aus?
- Wann wird aus einem Legacy-Paket ein semantischer Patch, und wann bleibt es unverändert?
- Welche vorhandene Runtime-Integration ist technisch und lizenzseitig geeignet?
- Welche API-Funktionen werden durch die erste echte Beispielmod benötigt?
- Welche Konflikttypen sind zuverlässig automatisierbar?
- Wie werden Modquellen, Downloadberechtigungen und Updates langfristig behandelt?

Keine dieser Entscheidungen muss vollständig vor dem Projektstart getroffen sein. Sie werden anhand der jeweiligen Entwicklungsphase und praktischer Tests dokumentiert.

---

## 10. Recherche- und Referenzpunkte

Als Ausgangspunkte für spätere technische Evaluation, nicht als verbindliche Abhängigkeiten:

- [SKSE – Skyrim Script Extender](https://skse.silverlock.org/)
- [SKSE Plugin API](https://github.com/ianpatt/skse64/blob/master/skse64/PluginAPI.h)
- [CommonLibSSE-NG – Dokumentation](https://ng.commonlib.dev/)
- [SkyrimForge – C#-Integration](https://github.com/SkyrimForge/SkyrimForge)
- [Mutagen – Dokumentation](https://mutagen-modding.github.io/Mutagen/)
- [Synthesis – Dokumentation](https://mutagen-modding.github.io/Synthesis/)
- [LOOT – Ladereihenfolge](https://loot.github.io/)
- [USVFS – virtuelles Dateisystem](https://github.com/ModOrganizer2/usvfs)
- [SkyPatcher – Runtime-Patching](https://www.nexusmods.com/skyrimspecialedition/mods/106659)
- [FOMOD ModuleConfig XML – Referenz](https://stepmodifications.org/wiki/Guide:FOMOD/ModuleConfigXML)
- [Nexus Mods – Richtlinien für Collections](https://help.nexusmods.com/article/115-guidelines-for-collections)
- [Nexus Mods App – Download von Collections](https://nexus-mods.github.io/NexusMods.App/users/gettingstarted/DownloadACollection/)

---

## 11. Leitgedanke

NordCore soll in jeder Entwicklungsphase bereits ein benutzbares Produkt sein. Zunächst ist es ein Launcher, danach ein Modmanager mit einem Legacy Converter, später ein echter Modloader und schließlich eine offene Modding-Plattform.

Der langfristige Anspruch ist groß, aber er wird nicht als Voraussetzung für den ersten Erfolg behandelt. Auch wenn ein Teil der späteren Vision nie umgesetzt wird, soll der bisherige Stand einen eigenständigen Nutzen besitzen.

**Erst etwas entwickeln, das man gerne benutzt. Dann jede Woche oder jede Entwicklungssitzung, wenn möglich, etwas Neues freischalten.**
