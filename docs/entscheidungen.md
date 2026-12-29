# Entscheidungen

Kurz festhalten, was entschieden wurde und warum. Alles hier darf später geändert werden.

## 2026-12-27: C# mit WPF und .NET 10

Erster Kandidat aus dem Entwicklungsplan (Abschnitt 5). Gute Windows-Integration, und Mutagen lässt sich später direkt aus C# nutzen. **Vorläufig**, bis sich das Oberflächenkonzept in der Praxis bewährt hat.

## 2026-12-27: Zwei Projekte, App und Core

Logik liegt in `NordCore.Core`, damit sie ohne Oberfläche testbar ist. Weitere Projekte entstehen erst bei tatsächlichem Bedarf.

## 2026-12-27: Spielerkennung mit höchstens einer Frage

NordCore scannt beim ersten Start Steam und GOG. Nur wenn beide gefunden werden, fragt es einmal „Steam oder GOG?“. Die Auswahl wird in `%APPDATA%\NordCore\settings.json` gespeichert. Ist der gespeicherte Ordner später ungültig, erscheint eine Meldung, statt still zu einer anderen Installation zu wechseln.

## 2026-12-27: Direktstart statt Bethesda-Launcher

Läuft Steam bereits, startet NordCore `SkyrimSE.exe` direkt. Läuft Steam nicht, startet NordCore zuerst Steam und wartet bis zu drei Minuten, bis es angemeldet ist (geändert am 2026-12-28: Vorher öffnete Steam dann den Bethesda-Launcher, ohne SKSE und Mods). GOG wird immer direkt gestartet. Den Status leitet NordCore aus dem laufenden Prozess ab, Ereignisse stehen in `%APPDATA%\NordCore\nordcore.log`.

## 2026-12-27: Grafikoptionen über SkyrimPrefs.ini

Weil der Direktstart den Bethesda-Launcher umgeht, bietet NordCore dessen Grafikoptionen selbst an. Die Qualitätsstufen kommen aus `Low.ini`, `Medium.ini`, `High.ini` und `Ultra.ini` im Spielordner. Geändert werden nur die gewählten Einträge. Vor dem ersten Speichern entsteht `SkyrimPrefs.ini.nordcore-backup`. Fehlen die INI-Dateien des Spiels, startet NordCore einmal den Bethesda-Launcher, der sie anlegt.

Nicht enthalten: die Auswahl der Grafikkarte (`iAdapter`).

## 2026-12-27: Düster-nordisches Design

Dunkle Steintöne, Silber und Eisblau, Serifenschrift für Titel. Alle Farben und Vorlagen stehen in `src/NordCore.App/Theme.xaml`. Das Titelbild gehört Bethesda und liegt deshalb **nicht** im Repo: NordCore lädt es zur Laufzeit aus dem Steam-Zwischenspeicher des Nutzers. Fehlt es, etwa bei GOG ohne Steam, erscheint ein dunkler Verlauf. Auch Screenshots mit dem Bild gehören nicht ins Repo.

## 2026-12-27: Profile als gesicherte Einstellungsdateien

Die Dateien im Skyrim-Ordner gehören immer dem aktiven Profil. Beim Wechsel sichert NordCore sie und setzt die des neuen Profils ein: `Skyrim.ini`, `SkyrimPrefs.ini`, `SkyrimCustom.ini`, `Plugins.txt` und `loadorder.txt`. Der Spielordner selbst bleibt unberührt; Mod-Dateien je Profil kommen mit Phase 3.

- **Ablage:** `%APPDATA%\NordCore\profiles`, getrennt nach Steam und GOG.
- **Erster Start:** Der vorhandene Stand wird unverändert zum Profil „Vanilla“.
- **Eigene Spielstände:** Über `SLocalSavePath` in `Skyrim.ini`. Spielstände werden nie verschoben oder gelöscht.
- **Abbruchsicher:** Ein begonnener Wechsel wird vorgemerkt und beim nächsten Öffnen abgeschlossen.
- **Beschädigte Profilliste:** wird gemeldet, nicht überschrieben.

Rückfragen laufen über `ConfirmDialog` statt `MessageBox`, weil diese einen Windows-Ton abspielt.

## 2026-12-27: Mod-Import

- **Archive:** SharpCompress (MIT) liest ZIP, 7z und RAR. Pfade, Größen und Prüfsummen werden geprüft; unsichere Archive werden ganz abgelehnt.
- **Ablage:** `%LOCALAPPDATA%\NordCore\mods`, für alle Profile gemeinsam. Das ursprüngliche Archiv bleibt unberührt.
- **Einsetzen:** Große Spieldateien werden als Hardlink in `Data` gelegt und belegen keinen Platz doppelt. Alles andere wird kopiert, damit Änderungen im Spielordner die Ablage nicht treffen.
- **Fremde Dateien** werden nie überschrieben; das Aktivieren bricht dann mit einer Meldung ab. Ein Verzeichnis unter `deployed` hält fest, was von NordCore stammt, auch nach einem Absturz.
- **Veränderte Mod-Dateien**, etwa angepasste INIs, landen beim Entfernen unter `replaced`, statt gelöscht zu werden.
- **Reihenfolge:** Bei gleichen Dateien gewinnt die weiter unten stehende Mod. Fehlende Master-Plugins verhindern das Aktivieren.
- **Abgleich:** nach jeder Änderung, nach einem Profilwechsel und vor jedem Start. Schlägt er fehl, startet Skyrim nicht.
- **Nicht geraten wird:** Version (nur aus `info.xml` oder dem Nexus-Dateinamen) und die Wahl zwischen mehreren Varianten.
- **Abgelehnt**, mit Erklärung: FNIS, Nemesis und Pandora (ihre Aufgabe übernimmt NordCore). BodySlide nimmt NordCore als Werkzeug an, siehe unten.

## 2026-12-27: ENB nur über die offizielle Seite

Die [ENB-Lizenz](http://enbdev.com/license_en.htm) (Stand 6. August 2026, Punkt 5) verbietet die Verbreitung über Download-Manager Dritter. NordCore darf ENB nach dieser Lesart weder mitliefern noch selbst herunterladen. Direkte Abrufe des Archivs lenkt der Server außerdem absichtlich auf eine Sperrseite. Mehr ginge nur mit Erlaubnis des Autors Boris Vorontsov.

- **Ablauf:** NordCore öffnet die Übersichtsseite im Browser, erkennt das Archiv im Download-Ordner und behandelt ENB danach wie eine Mod, je Profil schaltbar.
- **Dateien:** nur die Wrapper-Ausgabe, unverändert, neben `SkyrimSE.exe`. Der Injector ist ein eigenes Programm und bleibt weg.
- **Presets** ohne Auswahl-Installer werden an `enbseries.ini` erkannt. In den Spielordner kommen nur Dateitypen, die zu ENB gehören, der Inhalt eines beiliegenden `Data` nach `Data`.
- **Einstellungen** in ENB-Dateien liest und ändert NordCore nicht. Wer im Spiel speichert, ändert die Kopie im Spielordner; beim Abschalten sichert NordCore sie unter `replaced`.

## 2026-12-27: Alle Fenster wie Skyrims Menüs

Keine Windows-Titelleiste, keine Kastenknöpfe, keine Standardschrift. Dialoge benutzen den Stil `NordDialog` mit Ornamentrahmen und Titel zwischen zwei Linien, Knöpfe sind Text zwischen zwei Rauten. Schrift ist Tw Cen MT Condensed, sonst Bahnschrift; beide werden nur benutzt, wenn sie installiert sind, und nicht mitgeliefert.

## 2026-12-27: LE, SE und AE

Entscheidend ist die Programmversion, denn von ihr hängen SKSE und viele Mods ab: `TESV.exe` ist die Legendary Edition (LE), `SkyrimSE.exe` unter 1.6 die Special Edition (SE), ab 1.6 die Anniversary Edition (AE). Das gekaufte Anniversary-Upgrade ist davon unabhängig und wird nicht geprüft. LE wird erkannt, aber mit einer Erklärung abgelehnt.

Die Startseite zeigt nur Ausgabe, Startknopf und Profilauswahl. Versionen, Store und Spielordner stehen im Protokoll.

## 2026-12-27: SKSE einrichten

- **Herkunft:** SKSE darf nicht weiterverbreitet werden. NordCore öffnet die offizielle Seite und erkennt das geladene Archiv im Download-Ordner von selbst. Vor dem Import bestätigt der Nutzer.
- **Einrichtung:** SKSE ist eine besondere Mod und gilt je Profil. Nur bei ihr dürfen Dateien neben `SkyrimSE.exe` landen, intern unter `@game/`.
- **Passende Version:** Der DLL-Name nennt die Spielversion, etwa `skse64_1_7_104.dll`. Passt sie nicht, wird SKSE nicht aktiviert. Nach einem Spielupdate blockiert NordCore den Start mit einer Erklärung, statt Skyrim abstürzen zu lassen.
- **Start:** Mit aktivem SKSE über `skse64_loader.exe`. Ob SKSE geladen wurde, zeigt dessen Protokoll `skse64.log`; fehlt es, meldet NordCore das nach dem Spiel.

## 2026-12-27: Auswahl-Installer (FOMOD)

- **Selbst umgesetzt:** Seiten, Gruppenregeln, Bilder, Empfehlungen, Merker, Abhängigkeiten von anderen Mods und Prioritäten aus `fomod/ModuleConfig.xml`. Alte Installer mit C#-Skript werden nicht unterstützt, NordCore führt keinen Code aus Mods aus.
- **Einmal ganz entpacken:** Bei CBBE liegen Fragen und Bilder am Ende eines 1,9 GB großen Blocks. NordCore entpackt deshalb zuerst alles in einen Zwischenordner und übernimmt danach nur die gewählten Dateien.
- **Gleiche Schutzregeln** wie bei einfachen Mods: Programme und Pfade außerhalb von `Data` werden nie übernommen.
- Die Auswahl steht bei der Mod. Ändern geht vorerst nur durch Entfernen und erneutes Importieren.

## 2026-12-27: Spielton

Der Schalter auf der Startseite schaltet nur Skyrim stumm, über dieselbe Windows-Funktion wie der Lautstärkemixer. Anderer Ton läuft weiter, und der Schalter wirkt auch während des Spiels.

## Offen

Die offenen Fragen stehen im [Entwicklungsplan](../NordCore_Entwicklungsplan.md), Abschnitt 9.

## 2026-12-27: Pandora baut Animationen vor dem Start ein

- **Download statt Mitliefern:** Nach Zustimmung lädt NordCore genau eine geprüfte Ausgabe (5.0.0-beta) von GitHub und vergleicht die SHA-256-Summe. Eine neue Ausgabe kommt erst nach eigenem Test. Gewählt ist die kleine Fassung, sie braucht die .NET-Laufzeit, die NordCore ebenfalls benötigt. Wird NordCore einmal eigenständig ausgeliefert, muss das geprüft werden.
- **Unsichtbar:** Pandora läuft auf einem eigenen Windows-Desktop und endet spätestens mit NordCore.
- **Nie im Spielordner:** Es sieht nur einen nachgebauten Ordner mit den Animationsdateien der aktiven Mods. Das Ergebnis liegt je Profil unter `%LOCALAPPDATA%\NordCore\generated` und wird wie eine Mod eingesetzt, mit Vorrang vor allen anderen.
- **Zeitpunkt:** beim Klick auf Spielen und nur, wenn sich Animationen geändert haben. So bleibt das Umschalten von Mods schnell.
- **Fehler:** Ohne Pandora oder nach einem Fehlschlag startet Skyrim nicht. Einzelne ausgelassene Animationen nennt das Fenster „Mods“.
- **Abgelöst am 2026-12-28:** Pandora wird gar nicht mehr gebraucht, siehe „Nemesis- und Pandora-Mods ohne Pandora“.

## 2026-12-27: Mods neu installieren

NordCore merkt sich den Ort des Archivs, sucht es sonst im Download-Ordner und fragt erst dann danach. Die Mod behält Platz und Schalter in allen Profilen. Bei Auswahl-Installern sind die früheren Antworten vorgegeben. Über „Anderes Archiv“ lässt sich so auch eine neue Version einspielen. Die alte Fassung wird erst gelöscht, wenn die neue eingesetzt ist.

## 2026-12-27: BodySlide baut Körper und Kleidung

- **Herkunft:** Fertige Programme gibt es nur auf Nexus. NordCore öffnet die Seite und übernimmt das Archiv aus dem Download-Ordner, wie bei SKSE. Nötig ist mindestens Version 6.2, ältere fragen in Fenstern nach.
- **Auswahl:** Unter „Werkzeuge“ wählt man je Profil eine Körperform. Ohne Wahl gelten die Dateien der Mods.
- **Ablauf:** unsichtbar, vor dem Start, nur bei Änderungen, in einem eigenen Ordner. Danach folgen die Animationen.
- **Umfang:** alle Vorlagen aus den Gruppen der gewählten Form. Vorlagen ohne Gruppe kommen dazu, wenn das Modell sonst ganz fehlen würde. Vorlagen, deren Quelldatei fehlt, werden übersprungen.
- **Mehrere Vorlagen für dieselbe Datei:** vorgegeben ist die der Mod, die weiter unten steht. Grundkörper wie CBBE ordnet der Import deshalb vor Aufsätzen wie 3BA ein.
- **Physik:** ein Schalter statt vieler Einzelfragen, anfangs aus, weil Physik weitere Mods braucht. Nur was danach noch mehrdeutig ist, wird gefragt.
- **Fehler:** Scheitern einzelne Stücke, startet das Spiel trotzdem, und das Fenster „Werkzeuge“ nennt sie. Scheitert alles, startet es nicht.

## 2026-12-27: Deutsch und Englisch

Zur öffentlichen Version soll die Oberfläche auch auf Englisch verfügbar sein. Bis dahin entstehen neue Texte auf Deutsch; umgestellt wird in einem eigenen Schritt, wenn sich die Oberfläche nicht mehr ständig ändert.

## 2026-12-27: Ladereihenfolge mit LOOTs Regeln, aber eigener Sortierung

- **Regeln:** die [Liste des LOOT-Projekts](https://github.com/loot/skyrimse) (CC0), höchstens einmal täglich von GitHub geladen. Ohne Verbindung gilt der letzte Stand, ganz ohne Regeln die einfache Reihenfolge (Master zuerst). Benutzt wird der Zweig `v0.29`, weil neue Formate dort eigene Zweige bekommen.
- **Warum nicht LOOT selbst:** Es lässt sich unsichtbar starten, bleibt aber offen stehen, sobald es einen Fehlerhinweis anzeigen will, und gibt die Hinweise nicht heraus. libloot (GPL-3.0) hat keine Schnittstelle für C#.
- **Verfahren:** nach LOOTs öffentlicher Beschreibung neu geschrieben: Master, Regeln, Gruppen, Überschneidungen von Einträgen und BSA-Archiven. Was offen bleibt, folgt der Reihenfolge der Mods.
- **Vergleich mit LOOT 0.29.2:** vier Zufallssätze mit je rund 150 Plugins. In drei Sätzen erfüllte LOOTs Ergebnis alle Regeln von NordCore, Unterschiede gab es nur bei Gleichständen. Im vierten wichen 0,6 % der Paare ab, weil sich weiche Regeln widersprachen. Bei widersprüchlichen festen Regeln bricht LOOT ab, NordCore übergeht die spätere und vermerkt das im Log.
- **Hinweise:** Fehler und Warnungen erscheinen auf Deutsch bei der Mod und unter „Werkzeuge“ bei „Ladereihenfolge“. Allgemeine Tipps der Liste („say“) bleiben weg, sie würden die wichtigen zudecken.
- **YAML:** YamlDotNet (MIT) liest die Liste.

## 2026-12-27: Werkzeuge getrennt von Mods

SKSE, Ladereihenfolge, BodySlide und ENB stehen im eigenen Fenster „Werkzeuge“, erreichbar aus dem Hauptmenü und aus „Mods“. Die Mod-Liste zeigt nur Inhalte für Skyrim, dazu zählen auch ENB-Presets und CBBE. Intern bleiben SKSE und ENB Mods, damit Profile, Einsetzen und Entfernen gleich funktionieren.

## 2026-12-27: Address Library und passende SKSE-Erweiterungen

- **Werkzeug statt Mod:** Die Address Library steht unter „Werkzeuge“ und kommt wie SKSE von der offiziellen Seite. Nur eine Ausgabe ist je Profil aktiv.
- **Prüfung ohne Ausführen:** NordCore liest die Angaben direkt aus der DLL (`SKSEPlugin_Version`) und wertet sie nach denselben Regeln aus wie SKSE 2.3.1 (`PluginManager.cpp`). Eine höhere Mindestversion von SKSE prüft es nicht.
- **Hinweis statt Sperre:** Eine unpassende Erweiterung lädt SKSE einfach nicht, der Rest läuft weiter. NordCore nennt sie bei der Mod, verhindert den Start aber nicht.

## 2026-12-28: Spielbericht nach jedem Spiel

- **Quellen:** `skse64.log`, Berichte von Mods wie Crash Logger (`crash-*.log`) und das Ereignisprotokoll von Windows, begrenzt auf die Spielzeit. NordCore greift nicht in das laufende Spiel ein.
- **Verdacht statt Urteil:** Gehört die abgestürzte Datei zu einer Mod, gilt sie als wahrscheinlich beteiligt. Alles andere heißt ausdrücklich nur Anhaltspunkt.
- **Vergleich:** Je Profil merkt sich NordCore die Mods des letzten problemlosen Spiels ab einer Minute und nennt nach einem Absturz, was seitdem neu ist oder fehlt.
- **Kein Fenster von selbst:** Bei Problemen erscheint auf der Startseite nur eine Meldung mit Knopf.

## 2026-12-28: Spielstände sichern

- **Wann:** vor dem Start, wenn sich die aktiven Mods seit dem letzten Start geändert haben, und von Hand. Geht es schief, startet das Spiel trotzdem und die Startseite warnt.
- **Umfang:** die 10 neuesten Spielstände samt SKSE-Dateien, höchstens 10 Sicherungen je Profil unter `%LOCALAPPDATA%\NordCore\saves`. Gleiche Stände werden nicht doppelt gesichert.
- **Zurückholen:** ersetzt nur gleichnamige Dateien und sichert sie vorher. Mods schaltet es nicht um.

## 2026-12-28: Eigene Regeln, fehlende Mods, ENB-Presets mit Auswahl

- **Eigene Regeln** („A lädt nach B“) gelten je Profil und gehen der LOOT-Liste vor, aber nicht den Mastern. Unmögliche Regeln lehnt NordCore beim Anlegen ab.
- **Fehlende Mods:** Ist die nötige Datei schon in der Ablage, genügt ein Klick auf „Einschalten“. Sonst öffnet NordCore die Seite aus der LOOT-Liste oder die Nexus-Suche und erkennt das Archiv am Inhalt, nicht am Namen.
- **ENB-Presets:** Auswahl-Installer legen sie nach `Data` oder `Root`. NordCore setzt die zu ENB gehörenden Dateien stattdessen neben `SkyrimSE.exe`.

## 2026-12-28: Nexus-Downloads, Updates und Mod-Listen

- **Anmeldung:** mit dem persönlichen API-Schlüssel, verschlüsselt mit Windows (DPAPI) und nie im Protokoll. Nexus duldet das zum Testen und für den Eigengebrauch. **Vor einer öffentlichen Version muss NordCore bei Nexus registriert werden** (support@nexusmods.com), dann entfällt der Schlüssel von Hand.
- **Ohne Premium** erlaubt Nexus Downloads nur nach einem Klick auf der Webseite. NordCore umgeht das nicht, sondern öffnet die passende Seite. Mit Premium lädt es direkt.
- **Download-Knöpfe:** `nxm`-Links übernimmt NordCore erst, wenn man es unter „Optionen“ einschaltet. Das vorige Programm, etwa Vortex, bekommt sie beim Ausschalten zurück.
- **Ein NordCore je Windows-Konto:** Ein weiterer Start reicht seinen Link an das offene Fenster weiter.
- **Herkunft:** bei eigenen Downloads aus der Liste, sonst aus dem Dateinamen von Nexus. Umbenannte Archive bleiben unbekannt.
- **Updates:** nur auf Knopfdruck, eine Anfrage je Nexus-Seite. Es zählt die Kette, die der Autor pflegt. Fehlt sie, gilt eine einzige neuere Hauptdatei, falls die eigene als alt markiert ist. Eingespielt wird ein Update wie eine Neuinstallation.
- **Mod-Listen** (`.nordcore`, JSON) enthalten aktive Mods, Reihenfolge, Auswahl, eigene Regeln und Körperform, aber keine Mods und keine Pfade. Daraus entsteht immer ein neues Profil, bestehende bleiben unverändert.

## 2026-12-28: Ruhigere Oberfläche

- **Ein Fenster „Optionen“** für Grafik, Spielordner und Nexus. Die Profilwahl bleibt auf der Startseite.
- **Kein Abgleich beim Öffnen:** „Mods“ und „Werkzeuge“ berechnen nur noch die Hinweise neu, im Hintergrund. In den Spielordner schreibt NordCore bei Änderungen und vor dem Start.
- **Mod-Liste:** Suche, Filter, Schalter in jeder Zeile und weiches Scrollen. Beim Umschalten bleibt sie an ihrer Stelle.

## 2026-12-28: Programme von SKSE-Erweiterungen

Programme (`.exe`) unter `SKSE/Plugins` übernimmt NordCore jetzt, alle anderen lässt es weiter aus. Mods wie Skyrim Nanite starten sie im Spiel selbst und laufen sonst nicht. Ihre DLL führt ohnehin eigenen Code aus, das Risiko wächst dadurch nicht. NordCore nennt die Programme vor dem Import und startet sie nie.

## 2026-12-28: Eigenes Format .skmod

- **Was:** ein umbenanntes ZIP mit `mod.json`, `icon.png`, `data/` und `scripts/`. Beschrieben in [skmod.md](skmod.md). Ein Doppelklick öffnet NordCore, eine schon vergebene Endung bleibt unberührt.
- **Leitlinien:** Einfachheit, Kompatibilität und gute Dokumentation gehen vor Funktionsumfang.
- **Kennung statt Dateiname:** Die `id` erkennt neue Versionen derselben Mod und gibt ihr einen eigenen Ordner `Data/NordCore/Mods/<id>`. Fremde Ordner darin und NordCores eigene DLL kann eine `.skmod` nicht ersetzen.
- **Umwandeln:** Jede importierte Mod lässt sich als `.skmod` speichern, außer Werkzeugen und Mods mit Dateien neben `SkyrimSE.exe`.

## 2026-12-28: Skripte in Lua

- **Lua 5.4** statt einer eigenen oder unbekannten Sprache (Rhai war der erste Entwurf): leicht zu lernen und vielen aus Roblox, WoW oder Factorio bekannt.
- **Alles über Papyrus:** Skripte rufen jede Papyrus-Funktion direkt auf. So steht fast alles offen, ohne dass NordCore jede Funktion nachbauen muss, und Skyrims eigene Regeln gelten weiter.
- **Prüfung vor jedem Aufruf:** NordCore schlägt Funktion, Anzahl und Art der Werte vorher nach. Ohne das würde ein Tippfehler bei statischen Funktionen das Spiel abstürzen lassen.
- **Getrennt und begrenzt:** Jede Mod hat ihre eigene Lua-Umgebung ohne Dateien, Internet und Programme, mit Grenzen für Speicher und Rechenzeit. Nach dem ersten Fehler hält nur diese Mod an. Skripte starten bei jedem Laden neu und speichern noch nichts.

## 2026-12-28: NordCores Teil im Spiel

- **SKSE-Erweiterung in Rust** (`runtime/`), nur für Skyrim **1.7.104**. Die festen Adressen stammen aus den Quellen von SKSE und CommonLibSSE und sind am Programmcode dieser Version geprüft. Andere Versionen lehnt die DLL ab, statt zu raten.
- **Nur bei Bedarf:** NordCore setzt sie ein, wenn eine aktive Mod Skripte hat, und nimmt sie danach wieder heraus.
- **Fertig im Repo:** `runtime/dist/NordCore.dll` liegt gebaut bei, damit `dev.bat` ohne Rust auskommt. Nach Änderungen baut `runtime/dist.cmd` sie neu und verweigert eine DLL, in der der Windows-Benutzername steht. GitHub baut und testet den Quellcode zusätzlich.
- **Tests ohne Spiel:** gegen ein nachgestelltes Papyrus und eine nachgebaute VM an denselben Adressen. Die Lua-Beispiele der Anleitung laufen dabei mit.

## 2026-12-28: Mods für das alte Skyrim (LE) umwandeln

- **Beim Import, ohne Nachfrage:** NordCore erkennt alte Modelle und Texturen am Inhalt und wandelt nur die Kopie in seiner Ablage um. Das Archiv bleibt, wie es ist. Mit „Neu installieren“ lässt es sich jederzeit wiederholen.
- **Eigener Umwandler** statt fremder Programme: nichts zusätzlich zu installieren und keine Bindung an die GPL. Er schreibt nur Formen, Knochendaten und Shader-Angaben neu, alle anderen Blöcke bleiben Byte für Byte gleich.
- **Lieber nennen als raten:** Gesichter, Frisuren, Partikel und einige Sonderformen wandelt er nicht um. Solche Dateien bleiben unverändert und stehen bei der Mod als Hinweis, ebenso alte Verhaltensdateien und BSA-Archive.
- **Plugins bleiben unverändert.** Das alte Format (Form 43) liest die Special Edition meist richtig. Sicher ist das nicht bei jeder Mod.
- **Weitergeben:** Umgewandelte Mods anderer darf man nur mit deren Erlaubnis verbreiten.

## 2026-12-28: Große Mods schneller importieren

- **7-Zip-Kern liegt bei** (`tools/7zip/7za.exe`, Version 26.06, LGPL/BSD, unverändert von der offiziellen Seite). Bei einer Probe entpackte er dasselbe Archiv mit 276 statt 21 MB/s. Installieren muss man nichts.
- **NordCore behält die Kontrolle:** 7-Zip liefert nur den Inhalt. Pfade, Größen und Prüfsummen prüft NordCore wie bisher und schreibt die Dateien selbst. Fehlt der Kern oder kennt er das Archiv nicht, entpackt weiter SharpCompress. Es bleibt für RAR und ZIP zuständig.
- **Mehrere Kerne, aber nur die Hälfte:** Der PC soll nebenbei benutzbar bleiben. Eine niedrigere Priorität für 7-Zip war bei laufenden Programmen fast dreimal so langsam und ist deshalb verworfen.
- **Immer ein Lebenszeichen:** Schritt, Menge, Laufzeit, Restzeit und aktuelle Datei. Die Uhr läuft auch dann weiter, wenn gerade nichts fertig wird. Nach 20 Sekunden ohne Fortschritt sagt NordCore das offen.
- **Kein doppelter Platz bei Auswahl-Installern:** Die gewählten Dateien werden aus dem entpackten Archiv verlinkt statt kopiert.

## 2026-12-28: Animationen für das alte Skyrim umwandeln

- **Eigener Umwandler:** Das Creation Kit mit Bethesdas Werkzeug dafür muss niemand installieren. NordCore liest Havoks altes Speicherabbild (32 Bit), das binäre Austauschformat und XML und schreibt das Speicherabbild der Special Edition (64 Bit).
- **Nur bekannte Klassen:** acht, aus denen Animationen und Skelette bestehen. Kommt etwas anderes vor, etwa in Verhaltensdateien, bleibt die Datei unverändert und steht bei der Mod als Hinweis.
- **Maßstab** ist die Ausgabe von Bethesdas Werkzeug, Byte für Byte. Fremde Dateien dafür liegen nicht im Repo, die Tests nutzen eine selbst geschriebene Animation.

## 2026-12-28: Neue Profile beginnen ohne Mods

Ein neues Profil übernimmt Grafik- und Spieleinstellungen, aber alle Mods sind aus. Nur Werkzeuge wie SKSE bleiben an. Wer dieselben Mods will, nimmt „Kopieren“. Das neue Profil ist sofort aktiv, unter „Optionen“ lässt sich das abschalten.

## 2026-12-28: Abhängigkeiten mit einschalten

Braucht eine Mod andere, die schon importiert, aber aus sind, schaltet NordCore sie mit ein und nennt sie. Das gilt für benötigte Plugins, andere `.skmod`-Mods und SKSE, auch über mehrere Stufen. Beim Ausschalten bleiben sie an, denn sie können auch für sich gewollt sein.

## 2026-12-28: Unpassende SKSE-Erweiterungen weglassen

- **Nicht einsetzen statt nur nennen:** SKSE lädt solche DLLs ohnehin nicht, hält aber jeden Start mit einem Windows-Fenster an. NordCore legt sie deshalb gar nicht erst in den Spielordner. Alle anderen Dateien der Mod bleiben. Bringt eine andere aktive Mod dieselbe DLL passend mit, gilt deren Fassung.
- **Nichts geht verloren:** In der Ablage bleibt die DLL liegen. Passt sie nach einem Wechsel der Spielversion, setzt NordCore sie beim nächsten Abgleich von selbst ein.
- **Sagen, was fehlt:** Hinweis beim Import, bei der Mod, beim Start und im Spielbericht. Bei Auswahl-Installern kommt er vor dem Abschluss, damit man noch eine andere Ausgabe wählen kann. Bei 7z- und RAR-Archiven über 500 MB erscheint er erst nach dem Import, weil das Nachsehen vorher zu lange dauern kann.
- **Im Zweifel einsetzen:** DLLs, die NordCore nicht lesen kann oder die keine SKSE-Erweiterungen sind, bleiben drin.

## 2026-12-28: Skripte merken sich etwas und reagieren auf Tasten

- **Im Spielstand, nicht in einer eigenen Datei** (geändert am 2026-12-29, siehe „Eigener Weg ins Spiel“)**:** `saved` geht über SKSEs Speicher-Schnittstelle in die `.skse`-Datei neben dem Spielstand. So passt es immer zum geladenen Stand, und SKSE ordnet Formen nach geänderter Ladereihenfolge neu zu.
- **Eine gewöhnliche Tabelle:** kein Speichern-Befehl, den man vergessen kann. NordCore legt nach jedem Schritt eine fertige Kopie bereit, damit Skyrim beim Speichern nie auf ein Skript wartet.
- **Nichts still verlieren:** Was sich nicht merken lässt, hält die Mod mit einer Meldung an, die die Stelle nennt. Daten ausgeschalteter Mods bleiben im Spielstand, solange NordCores Spielteil läuft.
- **Tasten über Windows** statt über feste Adressen in Skyrim, nur für angemeldete Tasten und nur mit Skyrim im Vordergrund. Vor jedem Aufruf fragt NordCore, ob ein Menü offen ist.

## 2026-12-28: Mappings statt fester Adressen

- **Was:** `runtime/src/mapping.rs` gibt jeder Stelle in `SkyrimSE.exe`, die NordCore benutzt, einen Namen und die Nummer aus der Address Library. Das entspricht den Mappings bei Forge und Fabric, nur dass Skyrim keine verschleierten Namen hat, sondern gar keine.
- **1.7.104 wie bisher:** Hier gelten die geprüften festen Adressen, ohne Address Library.
- **Neuere Versionen nur mit Beweis:** NordCore übernimmt die Adressen aus der Address Library nur, wenn an jeder Stelle derselbe Programmcode steht und jede Funktionstabelle noch gleich aufgebaut ist. Sonst laufen keine Skripte, und der Spielbericht sagt es. Von anderen Erweiterungen umgeleitete Plätze sind erlaubt.
- **Ältere Versionen bleiben draußen:** Dafür fehlt ein Spiel zum Prüfen.
- **SKSE gegenüber** gibt die DLL an, ihre Stellen selbst zu suchen (Signaturen). Mit der Angabe „Address Library“ könnte sie ohne diese auch in 1.7.104 abgelehnt werden.

## 2026-12-28: Namen, Ereignisse und Nachrichten

- **Namen statt FormIDs:** Skyrim vergisst die Namen aus dem Creation Kit beim Laden. NordCore liest sie bei Bedarf in einem eigenen Thread aus den Plugins des Spielers. So liegen keine Daten von Bethesda im Repo, und es geht auch mit fremden Mods.
- **Tippfehler halten an, fehlende Plugins nicht:** Ein falscher Name ist ein Fehler der Mod, eine nicht installierte Mod dagegen normal.
- **18 Ereignisse,** abgelesen am Programmcode: Skyrims eigene VM meldet sich für dieselben an, und ihre Typinformationen nennen sie beim Namen. NordCore hört nur zu, wo genau dieser Empfänger schon angemeldet ist.
- **Nachrichten zwischen Mods** mit der Kennung des Absenders davor, damit sich gleiche Namen nicht treffen. Zugestellt wird im nächsten Takt und als Kopie: Zwei Mods, die einander antworten, können das Spiel so nicht anhalten.

## 2026-12-28: Eigene Gegenstände aus einer Textdatei

- **Was:** Eine `items.json` in der `.skmod` beschreibt Gegenstände, NordCore baut daraus beim Import ein leichtes Plugin. So braucht niemand das Creation Kit.
- **Vorlage kopieren statt alles angeben:** Der Eintrag kommt aus der `Skyrim.esm` des Spielers. Daten von Bethesda liegen weder im Repo noch in der `.skmod`, und niemand muss die vielen Felder kennen.
- **Nur Skyrim.esm als Quelle:** Sie ist immer da. Vorlagen aus Erweiterungen oder Mods würden das Plugin von ihnen abhängig machen.
- **Fertig gebaut statt zur Laufzeit erzeugt:** Skyrim, Spielstände und Ladereihenfolge behandeln das Plugin wie jedes andere, auch ohne den Spielteil von NordCore.
- **Nummern hängen am Namen,** nicht an der Reihenfolge, damit Spielstände neue Fassungen der Mod überstehen.

## 2026-12-28: Einstellungen einer Mod in NordCore ändern

- **Was:** Aus `settings` in der `mod.json` macht NordCore von selbst ein Fenster. Wer eine Mod schreibt, muss dafür nichts programmieren, einfache Werte ohne Beschreibung gehen weiterhin.
- **Je Profil und nur Abweichungen:** `settings.json` im Profil enthält nur, was vom Standardwert abweicht. Verbessert ein Update einen Standardwert, gilt er für alle, die ihn nie geändert haben. Neue Profile beginnen mit den Standardwerten.
- **Die mod.json bleibt unverändert,** die Werte kommen als eigene Datei nach `Data/NordCore/Mods/settings.json`.
- **Doppelt geprüft:** Auch der Spielteil prüft die Werte und nimmt sonst den Standardwert, denn nach einem Update der Mod können alte Werte unpassend sein.
- **Nach dem Entfernen einer Mod bleiben ihre Werte im Profil** und gelten wieder, wenn sie zurückkommt.

## 2026-12-28: Eigenes Aussehen und Objekte für die Welt

- **Was:** `items.json` kann jetzt auch Texturen, Modelle, Truhen, Möbel, Lichter und Dekoration. Bilder sind PNG oder JPG, Modelle OBJ, denn das kann jedes Programm speichern.
- **Vorlage auch beim Modell:** NordCore tauscht im Modell der Vorlage nur Form und Textur. Material, Aufbau und Kollision bleiben die von Skyrim, die Kollision wird an die neue Größe angepasst.
- **Gebaut beim Spieler:** Geänderte Modelle enthalten Daten von Bethesda. Sie entstehen deshalb beim Import aus dem Skyrim des Spielers und fehlen in exportierten Mods.
- **Kein OBJ für Rüstungen und Bögen:** Sie bewegen sich mit Knochen, die eine OBJ nicht kennt. NordCore sagt das, statt etwas Kaputtes zu bauen.

## 2026-12-28: Eigene Bewegungen ohne Pandora

- **Was:** `animations.json` beschreibt Bewegungen, NordCore trägt sie selbst in Skyrims Verhaltensdateien ein. Eine `.skmod` braucht dafür weder Pandora noch FNIS.
- **Eigener Code:** Von Pandora stammt nur Wissen über das Dateiformat, kein Code. Pandora steht unter der GPL.
- **Zuletzt:** NordCore setzt diese Einträge auf das Ergebnis der fremden Animationsmods.
- **Winken als Muster:** Jede Bewegung ist eine Kopie der Einträge von „IdleWave“ mit eigenem Namen und eigener Datei. Bestehende Einträge bleiben unverändert.
- **Nummern hängen am Namen,** wie bei Gegenständen, damit eine Mod die Bewegungen einer anderen nicht verschiebt.
- **Haltungen in Grad gegenüber dem ruhigen Stehen:** So lässt sich eine Geste ohne 3D-Programm schreiben.

## 2026-12-28: FNIS-Mods ohne Pandora

- **Was:** Mods mit `FNIS_*_List.txt` baut NordCore selbst ein, bei Menschen und Tieren.
- **Verknüpfen statt nachbauen:** Einfache Bewegungen und Folgen liegen den Mods fertig als `FNIS_*_Behavior.hkx` bei. NordCore trägt nur den Verweis darauf, die Dateinamen und die Variablen ein.
- **Skyrim als Vorbild:** Möbel und Armhaltungen fehlen in diesen Dateien. Sie entstehen als Kopie von Skyrims Anlehnen an die Wand und Korbtragen. Pandora hatte Pamas Möbel ohne Meldung ausgelassen.
- **Eine kaputte Mod hält die anderen nicht auf:** Was nicht passt, bleibt draußen und steht im Fenster „Mods“.
- **Noch nicht eingebaut,** aber gemeldet: Strecken (`MD`, `RD`). Paare, Todesstöße und wechselnder Ersatz kamen am selben Tag dazu, siehe unten.

## 2026-12-28: Nemesis- und Pandora-Mods ohne Pandora

- **Was:** NordCore liest beide Formate selbst. Pandora, sein Download und sein Fenster sind entfernt. Einen schon heruntergeladenen Ordner `tools\pandora` lässt NordCore liegen.
- **Eigener Code:** Übernommen ist nur Wissen über die Formate, kein Code aus Nemesis oder Pandora (beide GPL-3.0).
- **Ganz oder gar nicht:** Passt ein Teil einer Mod nicht, bleibt die ganze Mod weg und steht im Fenster „Mods“. Halb eingebaut könnte sie das Spiel abstürzen lassen.
- **Listen vereinen statt überschreiben:** Jede Mod bezieht sich auf Skyrims eigene Einträge. Ergänzungen anderer Mods bleiben erhalten, doppelte Namen fallen weg.
- **Bewusst anders als Pandora:** Es übergeht im Vergleich einige Variablen, Knochengewichte und Änderungen an den Bewegungssätzen. NordCore baut sie ein.
- **Mods mit Programmcode für Pandora** gehen nicht. NordCore führt keinen fremden Code aus.

## 2026-12-28: Wechselnder Ersatz und Bewegungen zu zweit

- **Eigene Skripte statt FNIS:** Mods fragen im Spiel die Skripte `FNIS` und `FNIS_aa`. FNIS darf nicht weitergegeben werden, deshalb erzeugt NordCore eigene mit denselben Funktionen. Sie gewinnen gegen mitgebrachte Fassungen.
- **Fehlt eine Ersatzdatei,** läuft an ihrer Stelle Skyrims eigene Bewegung.
- **Kürzel und Ereignisse gibt es nur einmal:** Verwenden zwei Mods dasselbe, zählt die erste, die andere wird gemeldet.
- **Paare nach Skyrims Vorbild:** „HugA“ für Bewegungen zu zweit, „KillMoveH2HSneakNeckBreak“ für Todesstöße. Jedes Paar bekommt einen eigenen Bewegungssatz, damit Skyrim die Datei rechtzeitig lädt.

## 2026-12-29: Eigener Weg ins Spiel, ohne SKSE

- **Was:** Mods mit Skripten brauchen kein SKSE mehr. NordCore startet Skyrim angehalten, lädt `NordCore.dll` hinein und lässt das Spiel dann loslaufen. An den Dateien des Spiels ändert sich nichts.
- **Warum:** SKSE darf nicht mitgeliefert werden, und für 1.7.104 gibt es es nur auf Nexus. Wer eine `.skmod` ausprobieren will, soll nur NordCore brauchen.
- **Kein Ersatz für SKSE:** Fremde Mods mit eigenen SKSE-Erweiterungen, etwa RaceMenu, brauchen es weiterhin. Ist SKSE im Profil aktiv, startet NordCore wie bisher damit, und SKSE lädt denselben Spielteil.
- **Nur acht Stellen:** Aufträge im Hauptthread (2), Plugins geladen, Speichern, Laden, neues Spiel, Löschen (2). Sie stehen in `mapping.rs` und werden vor dem Umbau geprüft. Passt eine nicht, ändert NordCore gar nichts und sagt es im Spielbericht.
- **Eigene Datei neben dem Spielstand:** `saved` liegt jetzt in `<Spielstand>.nordcore`, mit und ohne SKSE. So geht beim Wechsel nichts verloren. Die Datei nennt die Plugins mit, damit FormIDs auch nach geänderter Ladereihenfolge stimmen. Daten aus `.skse`-Dateien früherer Entwicklungsstände liest NordCore nicht mehr.
- **Lieber kein Start als ein halber:** Lässt sich der Spielteil nicht laden, startet Skyrim nicht. Sonst fehlte beim nächsten Speichern, was sich die Mods gemerkt haben.
- **Eigener Code:** Von SKSE stammt nur Wissen über die Stellen im Programm.

## 2026-12-29: Mods dürfen den Renderer austauschen

- **Was:** Eine `.skmod` kann im Ordner `renderer` eine eigene `d3d11.dll` und `dxgi.dll` mitbringen. NordCore legt sie neben `SkyrimSE.exe`, dort nimmt Windows sie statt der eigenen.
- **NordCore bringt selbst keinen mit:** Es schafft nur den Platz dafür. DXVK war die Probe und gehört nicht zum Projekt.
- **Dateien statt Umleitung im Spiel:** Ein Umbau über NordCores Spielteil wäre auch möglich. Dann fände der neue Renderer aber die schon geladene `dxgi.dll` von Windows statt seiner eigenen. So geht es außerdem auch mit SKSE.
- **Immer nur einer:** Ein neuer Renderer schaltet den vorigen aus, auch ENB. Beide säßen an derselben Stelle.
- **Verständliche Fehler:** 32-Bit-DLLs lehnt NordCore beim Import ab. Endet Skyrim sofort wieder, nennt der Spielbericht den Renderer als mögliche Ursache.

## 2026-12-29: Eigene Bildeffekte für Mods

- **Was:** Jede Datei `effects/*.hlsl` in einer `.skmod` ist ein Bildeffekt. Der Modder schreibt nur die Funktion `effect`, alles andere bringt NordCore mit: Bild, Abstand zur Kamera, Zeit und die Einstellungen aus der `mod.json`.
- **Keine eigene Beschreibungsdatei:** Die Einstellungen gibt es schon, mit Reglern für den Spieler. Im Effekt heißen sie genauso. Mods ohne Skript sind möglich.
- **NordCore selbst hat keinen eigenen Look.** „Comic Sight“ ist nur ein Beispiel.
- **Nur eine Stelle im Spiel:** Der Aufruf, mit dem Skyrim das 3D-Bild fertigstellt, gleich vor den Menüs. NordCore schaltet sich nur ein, wenn eine Mod Effekte hat. Passt die Stelle nicht, fehlen die Effekte, Skripte laufen trotzdem.
- **Skyrims Einstellungen bleiben unberührt:** NordCore zeichnet mit einem eigenen Zustand der Grafikkarte (`SwapDeviceContextState`) und stellt danach den von Skyrim wieder her.
- **Fehler vor dem Spielen:** Übersetzt wird beim Start mit dem Compiler von Windows. Ein Tippfehler steht deshalb sofort im Bericht, mit Datei und Zeile. Andere Dateien kann ein Effekt nicht einlesen.
- **Neue Abhängigkeit:** `windows` von Microsoft (MIT) für Direct3D, statt die Schnittstellen selbst abzuschreiben.

## 2026-12-29: Eigene Welten aus einem Höhenbild

- **Was:** `worlds.json` in einer `.skmod` beschreibt Welten. Die Höhen kommen aus einem Bild in Graustufen, ein Bildpunkt ist ein Punkt im Gelände. Alles Weitere hat brauchbare Vorgaben: Böden nach Hang, Wasser und Schnee, dazu verteilte Pflanzen.
- **Ein Malprogramm statt des Creation Kits:** Punkte und Graustufen gibt man so an, wie das Malprogramm sie zeigt.
- **Gebaut wird beim Import:** Das Land kommt in das Plugin, das auch die eigenen Gegenstände enthält. Mit Welten zählt es als normales Plugin, denn in den Nummern eines leichten ist kein Platz für so viele Zellen.
- **Fernsicht gleich mitgebaut:** Sonst endet die Welt hinter den fünf mal fünf geladenen Zellen, oder jeder Modder bräuchte ein weiteres Werkzeug. Das Meer reicht über das Bild hinaus. Die Farben kommen aus Skyrims Bodentexturen auf dem PC des Spielers, weitergegeben wird davon nichts.
- **`travel` statt Türen:** Ein Befehl für hin und zurück reicht für den Anfang. Den Rückweg merkt sich eine unsichtbare Marke in der Welt.
- **Laufwege aus dem Raster:** Je zwei Punkte im Gelände ein Feld. Ausgespart sind steile Hänge, tiefes Wasser und Großes, das im Weg steht. Gröber als von Hand gemacht, dafür ohne Zutun.

## 2026-12-29: Mods dürfen einzelne Shader von Skyrim ersetzen

- **Was:** Jede Datei `shaders/<Name>.<Prüfsumme>.hlsl` in einer `.skmod` tritt an die Stelle des Shaders mit dieser Prüfsumme.
- **Warum:** Beim Messen war immer die Grafikkarte die Bremse, und davon ging etwa die Hälfte in Schritte über das ganze Bild: Spiegelungen, Kantenglättung, Unschärfe. Weniger Objekte zu zeichnen, wie es übliche Performance-Mods tun, ändert daran nichts.
- **Prüfsumme statt Liste von Spielversionen:** Es kann nie der falsche Shader getroffen werden. Kennt Skyrim ihn nicht, bleibt alles beim Alten.
- **So früh wie möglich:** NordCore schaltet sich vor `D3D11CreateDeviceAndSwapChain`, mit und ohne SKSE, aber nur, wenn eine Mod Shader mitbringt.
- **„Swift Skyrim“ ist eine Mod, kein Teil von NordCore.** Wer sie nicht will, lässt sie weg.
- **Gleiches Aussehen wird nachgerechnet:** Alter und neuer Shader liefen außerhalb des Spiels mit denselben, im Spiel mitgeschnittenen Eingaben. Eine Abweichung um eine von 255 Helligkeitsstufen an wenigen Bildpunkten ist erlaubt, mehr nicht.
- **Verworfen, weil langsamer oder ohne Wirkung:** eigene Weichzeichner für Spiegelungen, Licht und Umgebungsschatten, dazu die neuere Art, Bilder an Windows zu übergeben (Flip-Modell).

## 2026-12-29: Gebäude in der Fernsicht eigener Welten

- **Was:** NordCore setzt Gebäude, Mauern und Felsen aus Skyrims eigenen Fernmodellen zusammen, für alle drei Entfernungen.
- **Beim Import, aus dem Skyrim des Spielers:** Weitergegeben wird davon nichts, genau wie bei Böden und Wäldern.
- **Nur was Skyrim selbst von weitem zeigt:** Eigene Modelle aus der `items.json` haben keine vereinfachte Fassung und erscheinen erst in der Nähe.
