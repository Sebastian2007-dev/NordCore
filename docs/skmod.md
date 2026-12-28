# Eigene Mods für NordCore

Eine `.skmod` ist eine Mod in einer einzigen Datei. Wer sie bekommt, macht einen Doppelklick, und NordCore richtet sie ein. Innen ist sie ein umbenanntes ZIP-Archiv, du brauchst also keine besonderen Programme.

Hinein darf alles, was Skyrim-Mods heute können: Plugins, Texturen, Modelle, Papyrus-Skripte und SKSE-Erweiterungen. Dazu kommen einfache Skripte in der Sprache [Lua](https://www.lua.org/manual/5.4/), die NordCore im Spiel ausführt. Dafür brauchst du kein Creation Kit und musst nichts kompilieren.

> **Stand:** Die Skripte laufen zurzeit nur mit Skyrim **1.7.104** (Steam) und SKSE. Mods ohne Skripte laufen mit jeder Version. Der Spielteil ist neu und noch wenig im echten Spiel erprobt.

**Inhalt:** [Deine erste Mod](#deine-erste-mod) · [Aufbau](#aufbau) · [mod.json](#modjson) · [Skripte](#skripte) · [Papyrus](#alles-aus-papyrus-benutzen) · [Rezepte](#rezepte) · [Fehler finden](#fehler-finden) · [Mit anderen Mods vertragen](#mit-anderen-mods-vertragen) · [Grenzen](#grenzen)

## Deine erste Mod

1. Lege einen Ordner an, darin eine Datei `mod.json`:

   ```json
   {
     "skmod": 1,
     "id": "meine-erste-mod",
     "name": "Meine erste Mod"
   }
   ```

2. Lege daneben den Ordner `scripts` an und darin die Datei `main.lua`:

   ```lua
   notify("Hallo Himmelsrand!")
   ```

3. Markiere `mod.json` und `scripts` und packe sie als ZIP. Beide müssen **ganz oben** im Archiv liegen, nicht in einem Unterordner.
4. Benenne die ZIP-Datei in `Meine erste Mod.skmod` um.
5. Doppelklick, importieren, einschalten, spielen. Sobald dein Spielstand geladen ist, erscheint oben links dein Text.

Ein vollständiges Beispiel ist [Bounty Hunter](../examples/BountyHunter): Es zahlt dir für jeden besiegten Gegner Kopfgeld. Zum Ausprobieren gibt es die [fertige Datei](../examples/BountyHunter.skmod).

Das zweite Beispiel, [Göttermodus](../examples/GodMode) ([fertige Datei](../examples/GodMode.skmod)), verbindet ein Skript mit einem Plugin: Du bist unverwundbar und bekommst einen eigenen Zauber.

## Aufbau

```
Meine Mod.skmod
├── mod.json        Angaben zur Mod (Pflicht)
├── icon.png        Bild für die Mod-Liste
├── data/           alles, was in Skyrims Data-Ordner gehört
│   ├── MeineMod.esp
│   └── textures/…
└── scripts/        Lua-Skripte für NordCore
    └── main.lua    hier geht es los
```

Außer `mod.json` ist alles freiwillig, aber `data` oder `scripts` muss etwas enthalten.

Eine vorhandene Mod wandelst du im Fenster „Mods“ mit **Als .skmod speichern** um. Gib fremde Mods nur weiter, wenn ihre Autoren es erlauben.

## mod.json

| Angabe | Bedeutung |
|---|---|
| `skmod` | Fassung des Formats, zurzeit immer `1`. Pflicht. |
| `id` | Eindeutige Kennung aus Kleinbuchstaben, Ziffern und Bindestrichen. Pflicht. Ändere sie nie, denn daran erkennt NordCore neue Versionen deiner Mod. |
| `name` | Name in der Mod-Liste. Pflicht. |
| `version` | Zum Beispiel `"1.2"`. |
| `author` | Dein Name. |
| `description` | Ein, zwei Sätze, was die Mod tut. |
| `needs` | Was die Mod braucht: `"skse"`, ein Plugin wie `"SkyUI_SE.esp"` oder die `id` einer anderen `.skmod`. NordCore weist darauf hin, wenn etwas fehlt. |
| `settings` | Werte für deine Skripte: Zahlen, Texte, `true` oder `false`. Im Skript heißen sie `settings.name`. |

```json
{
  "skmod": 1,
  "id": "bounty-hunter",
  "name": "Bounty Hunter",
  "version": "1.0",
  "author": "Dein Name",
  "description": "Kopfgeld für besiegte Gegner.",
  "needs": ["skse"],
  "settings": { "gold": 10, "gold_per_level": 2 }
}
```

## Skripte

`main.lua` startet jedes Mal von vorn, wenn ein Spielstand geladen wird oder ein neues Spiel beginnt. Meist meldest du dort an, worauf deine Mod reagieren soll.

### Auf etwas reagieren

```lua
on("death", function(event)
    if event.killer == player then
        notify("Besiegt!")
    end
end)
```

| Ereignis | Wann | Felder |
|---|---|---|
| `death` | Jemand ist gestorben | `victim`, `killer` |
| `item` | Ein Gegenstand wechselt den Besitzer | `item`, `count`, `from`, `to` |
| `equip` | Jemand legt etwas an oder ab | `actor`, `item`, `equipped` (`true` beim Anlegen) |
| `activate` | Jemand benutzt etwas, etwa eine Tür oder Truhe | `target`, `actor` |

Jedes Feld kann `nil` sein. Beim Tod durch einen Sturz gibt es zum Beispiel keinen `killer`.

### Was immer da ist

| Befehl | Wirkung |
|---|---|
| `notify("Text")` | Zeigt oben links eine Meldung. |
| `print(...)` | Schreibt ins [Protokoll](#fehler-finden), im Spiel sieht man nichts. |
| `wait(5)` | Wartet 5 Sekunden. Das Spiel läuft weiter. |
| `after(5, function() … end)` | Führt etwas in 5 Sekunden aus, das Skript läuft sofort weiter. |
| `every(5, function() … end)` | Wiederholt etwas alle 5 Sekunden. |
| `player` | Die Spielfigur. |
| `form(0xF)` | Etwas aus Skyrim über seine FormID, hier Gold. |
| `form(0x800, "MeineMod.esp")` | Etwas aus einem Plugin. Fehlt das Plugin, kommt `nil`. |
| `settings.name` | Ein Wert aus der `mod.json`. |
| `require("teile/beute")` | Lädt ein eigenes Skript, hier `scripts/teile/beute.lua`. |

Zeiten sind Sekunden in Echtzeit, nicht in Spielzeit, und mindestens 0,1. Aus Lua gibt es außerdem `string`, `table`, `math` und `utf8`.

### Alles aus Papyrus benutzen

Papyrus ist Skyrims eigene Skriptsprache. **Jede ihrer Funktionen kannst du direkt aufrufen**, auch die von SKSE und anderen installierten Mods. Nachschlagen kannst du sie im [Wiki zum Creation Kit](https://ck.uesp.net/wiki/Category:Papyrus).

Gehört die Funktion zu einer Figur oder einem Gegenstand, schreibst du einen Doppelpunkt:

```lua
local level = player:GetLevel()
player:AddItem(form(0xF), 100, true)
```

Steht im Wiki „Global Function“, schreibst du `papyrus`, den Namen des Skripts und die Funktion:

```lua
local days = papyrus.Utility.GetCurrentGameTime()
print("Vergangene Tage: " .. days)
```

Drei Regeln dazu:

- **Gib immer alle Werte an**, auch die, die in Papyrus freiwillig sind. `AddItem` braucht also Gegenstand, Anzahl und ob es still geschehen soll.
- `None` heißt in Lua `nil`.
- Dein Skript wartet von selbst, bis die Antwort da ist. In der Zwischenzeit kann im Spiel etwas passieren, zum Beispiel kann ein Gegner schon verschwunden sein.

## Rezepte

**Dietriche nachfüllen, wenn sie ausgehen**

```lua
local lockpick = form(0xA)

every(30, function()
    if player:GetItemCount(lockpick) == 0 then
        player:AddItem(lockpick, 3, true)
        notify("Du findest noch drei Dietriche in deiner Tasche.")
    end
end)
```

**Im Kampf langsam heilen**

```lua
every(2, function()
    if player:IsInCombat() then
        player:RestoreActorValue("Health", 5)
    end
end)
```

**Kisten und Türen zählen**

```lua
local count = 0

on("activate", function(event)
    if event.actor == player then
        count = count + 1
        print("Benutzt: " .. count)
    end
end)
```

**Auf gefundenes Gold reagieren**

```lua
local gold = form(0xF)

on("item", function(event)
    if event.item == gold and event.to == player and event.count >= 100 then
        notify("Ein guter Fund: " .. event.count .. " Gold")
    end
end)
```

Vorsicht: Gibst du beim Ereignis `item` selbst einen Gegenstand, löst das wieder `item` aus. Prüfe also immer, worum es geht, sonst hört es nicht mehr auf.

**Einen eigenen Zauber geben**

Der Zauber selbst gehört in ein Plugin in `data`, zum Beispiel aus dem Creation Kit oder xEdit. Das Skript gibt ihn der Spielfigur, falls sie ihn noch nicht hat:

```lua
local spell = form(0x801, "GodMode.esp")

if spell and not player:HasSpell(spell) then
    player:AddSpell(spell, false)
    notify("Du hast einen neuen Zauber gelernt.")
end
```

**Ein Skript, das eine andere Mod nutzt, wenn sie da ist**

```lua
local special = form(0x800, "AndereMod.esp")

if special then
    player:AddItem(special, 1, false)
else
    print("AndereMod.esp ist nicht aktiv, das ist in Ordnung.")
end
```

## Fehler finden

- Nach dem Spiel nennt NordCore im Bericht jede Mod, deren Skript einen Fehler hatte, mit Datei und Zeile: `main.lua:12: Actor hat keine Funktion GetLevle.`
- Alles aus `print` steht in `Dokumente\My Games\Skyrim Special Edition\SKSE\NordCore.log`.
- Nach einem Fehler hält NordCore nur diese eine Mod an. Alle anderen und das Spiel laufen weiter. Beim nächsten Laden startet sie neu.

| Meldung | Was hilft |
|---|---|
| `… braucht 3 Werte …` | Du hast Werte weggelassen, die in Papyrus freiwillig sind. |
| `… hat keine Funktion …` | Tippfehler, oder die Funktion gehört zu einer anderen Art von Form. |
| `Das Papyrus-Skript … gibt es nicht` | Tippfehler, oder die Mod mit diesem Skript fehlt. |
| `attempt to index a nil value` | Etwas ist `nil`. Prüfe es vorher mit `if`. |
| `Das Skript rechnet zu lange` | Meist eine Schleife ohne Ende. Mit `wait(1)` darin läuft sie im Hintergrund. |

## Mit anderen Mods vertragen

- Skripte ändern keine Dateien. Beliebig viele Mods können auf dasselbe Ereignis reagieren, ohne sich in die Quere zu kommen.
- Lege in `data` nur ab, was du wirklich änderst. Bei gleichen Dateien gewinnt die Mod, die in der Liste weiter unten steht.
- Verlass dich nicht auf fremde Mods. Prüfe mit `form(…, "Plugin.esp")`, ob sie da sind, oder trage sie bei `needs` ein.
- Jede Mod läuft für sich. Ihre Variablen sieht keine andere.

## Grenzen

- **Merken geht noch nicht.** Variablen beginnen bei jedem Laden von vorn. Gold, Gegenstände und andere Änderungen am Spiel speichert Skyrim wie gewohnt.
- Es gibt noch keine Tasten, keine eigenen Menüs und keine weiteren Ereignisse. Dafür brauchst du weiterhin eine SKSE-Erweiterung oder Papyrus, beides darf in `data` liegen.
- Listen (Arrays) von Papyrus kann ein Skript weder übergeben noch lesen.
- Skripte haben keinen Zugriff auf Dateien, Internet oder andere Programme. Für SKSE-Erweiterungen in `data` gilt das nicht, sie dürfen alles.
