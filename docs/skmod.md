# Eigene Mods für NordCore

Eine `.skmod` ist eine Mod in einer einzigen Datei. Wer sie bekommt, macht einen Doppelklick, und NordCore richtet sie ein. Innen ist sie ein umbenanntes ZIP-Archiv, du brauchst also keine besonderen Programme.

Hinein darf alles, was Skyrim-Mods heute können: Plugins, Texturen, Modelle, Papyrus-Skripte und SKSE-Erweiterungen. Dazu kommen einfache Skripte in der Sprache [Lua](https://www.lua.org/manual/5.4/), die NordCore im Spiel ausführt. Dafür brauchst du kein Creation Kit und musst nichts kompilieren.

> **Stand:** Skripte brauchen Skyrim **1.7.104** oder neuer, aber kein SKSE. Dafür musst du das Spiel mit NordCore starten. Geprüft ist nur 1.7.104 von Steam. Nach einem Update von Skyrim schaut NordCore beim Start nach, ob es sich noch zurechtfindet, und sagt es sonst im Spielbericht. Dafür braucht es die passende Address Library. Mods ohne Skripte laufen mit jeder Version. Der Spielteil ist neu und noch wenig im echten Spiel erprobt.

**Inhalt:** [Deine erste Mod](#deine-erste-mod) · [Aufbau](#aufbau) · [mod.json](#modjson) · [Eigene Gegenstände](#eigene-gegenstände) · [Eigene Bewegungen](#eigene-bewegungen) · [Eigene Welten](#eigene-welten) · [Skripte](#skripte) · [Ereignisse](#auf-etwas-reagieren) · [Namen](#dinge-beim-namen-nennen) · [Papyrus](#alles-aus-papyrus-benutzen) · [Rezepte](#rezepte) · [Bildeffekte](#eigene-bildeffekte) · [Renderer](#einen-anderen-renderer-mitbringen) · [Fehler finden](#fehler-finden) · [Mit anderen Mods vertragen](#mit-anderen-mods-vertragen) · [Grenzen](#grenzen)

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

Ein vollständiges Beispiel ist [Bounty Hunter](../examples/BountyHunter): Es zahlt dir für jeden besiegten Gegner Kopfgeld, merkt sich die Summe und zeigt sie auf Tastendruck. Zum Ausprobieren gibt es die [fertige Datei](../examples/BountyHunter.skmod).

Das zweite Beispiel, [Göttermodus](../examples/GodMode) ([fertige Datei](../examples/GodMode.skmod)), verbindet ein Skript mit einem Plugin: Du bist unverwundbar und bekommst einen eigenen Zauber.

[Comic Sight](../examples/ComicSight) ([fertige Datei](../examples/ComicSight.skmod)) zeigt [eigene Bildeffekte](#eigene-bildeffekte): Skyrim sieht damit aus wie ein Comic. [Mist Isle](../examples/MistIsle) ([fertige Datei](../examples/MistIsle.skmod)) ist eine [eigene Welt](#eigene-welten): eine kleine Insel mit Berg, Wald und Wachturm. [Swift Skyrim](../examples/SwiftSkyrim) ([fertige Datei](../examples/SwiftSkyrim.skmod)) [ersetzt drei Shader](#shader-von-skyrim-ersetzen) durch schnellere, das Bild bleibt gleich.

Mit der [API-Prüfung](../examples/ApiCheck) ([fertige Datei](../examples/ApiCheck.skmod)) siehst du beim Spielen, wann welches Ereignis kommt und was darin steht.

## Aufbau

```
Meine Mod.skmod
├── mod.json        Angaben zur Mod (Pflicht)
├── icon.png        Bild für die Mod-Liste
├── items.json      eigene Gegenstände und Objekte
├── animations.json eigene Bewegungen
├── worlds.json     eigene Welten
├── assets/         eigene Bilder, Modelle und Bewegungen dafür
├── effects/        eigene Bildeffekte
├── shaders/        Ersatz für Shader von Skyrim (für Fortgeschrittene)
├── renderer/       ein eigener Renderer (für Fortgeschrittene)
├── data/           alles, was in Skyrims Data-Ordner gehört
│   ├── MeineMod.esp
│   └── textures/…
└── scripts/        Lua-Skripte für NordCore
    └── main.lua    hier geht es los
```

Außer `mod.json` ist alles freiwillig, aber `items.json`, `animations.json`, `worlds.json`, `data`, `scripts`, `effects`, `shaders` oder `renderer` muss etwas enthalten.

Bilder (`.png`, `.jpg`) in `data/textures` wandelt NordCore beim Importieren in Skyrims Format `.dds` um.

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
| `settings` | Werte für deine Skripte und Bildeffekte, die Spieler in NordCore ändern können, siehe [Einstellungen](#einstellungen). |

```json
{
  "skmod": 1,
  "id": "bounty-hunter",
  "name": "Bounty Hunter",
  "version": "1.0",
  "author": "Dein Name",
  "description": "Kopfgeld für besiegte Gegner.",
  "needs": ["SkyUI_SE.esp"],
  "settings": { "gold": 10, "gold_per_level": 2 }
}
```

### Einstellungen

Alles unter `settings` können Spieler im Fenster „Mods“ über **Einstellungen** ändern, für jedes Profil eigens. Du musst dafür nichts programmieren. Im Skript steht immer der Wert, der gerade gilt: `settings.gold`.

Ein einfacher Wert genügt. Mit geschweiften Klammern gibst du ihm einen Namen und Grenzen:

```json
"settings": {
  "gold": 10,
  "bonus": { "value": 2, "name": "Zuschlag je Stufe", "hint": "Kommt für jede Stufe dazu.", "min": 0, "max": 100 },
  "loud": { "value": true, "name": "Meldungen anzeigen" },
  "mode": { "value": "leicht", "name": "Schwierigkeit", "options": ["leicht", "schwer"] },
  "key": { "value": "K", "name": "Taste", "key": true }
}
```

| Angabe | Bedeutung |
|---|---|
| `value` | Der Wert, der am Anfang gilt: Zahl, Text, `true` oder `false`. Pflicht. |
| `name`, `hint` | Beschriftung und eine kurze Erklärung darunter |
| `min`, `max`, `step` | Grenzen einer Zahl und wie weit ein Klick sie ändert. Sind alle Angaben ganze Zahlen, sind nur ganze Zahlen erlaubt. |
| `options` | Die Texte, die zur Wahl stehen |
| `key` | Mit `true` wählt man eine Taste aus, passend für [on_key](#auf-tasten-reagieren). |

Benenne eine Einstellung später nicht um, sonst gilt für alle Spieler wieder der Anfangswert.

## Eigene Gegenstände

Neue Waffen, Rüstungen, Tränke und Bücher schreibst du in eine Datei `items.json` neben die `mod.json`. Jeder Gegenstand beginnt als Kopie eines vorhandenen, und du gibst nur an, was anders sein soll:

```json
[
  {
    "id": "FrostForgeBlade",
    "name": "Frostklinge",
    "like": "SteelSword",
    "damage": 14,
    "value": 450,
    "enchantment": "EnchWeaponFrostDamage02",
    "recipe": { "at": "forge", "needs": { "IngotSteel": 3, "FrostSalts": 1 } },
    "improve": { "IngotSteel": 1 }
  }
]
```

Beim Importieren baut NordCore daraus ein Plugin, das wie die Mod heißt: Aus der `id` `frost-forge` wird `frost-forge.esp`. Es zählt als leichtes Plugin und verbraucht keinen der 254 normalen Plätze. Klang und [Aussehen](#aussehen) kommen von der Vorlage, das Aussehen kannst du ändern.

| Angabe | Gilt für | Bedeutung |
|---|---|---|
| `id` | alles | Eigener Name aus Buchstaben ohne Umlaute, Ziffern und `_`. Pflicht. |
| `name` | alles | So heißt der Gegenstand im Spiel. Pflicht, außer bei Lichtern und Dekoration. |
| `like` | alles | Name der Vorlage aus dem Creation Kit, siehe [Dinge beim Namen nennen](#dinge-beim-namen-nennen). Pflicht. Sie muss aus dem Grundspiel stammen, nicht aus einer Erweiterung oder Mod. |
| `value`, `weight` | alles | Wert in Gold und Gewicht |
| `description` | Waffen, Rüstungen, Pfeile, Bücher | Kurzer Text in der Gegenstandsansicht |
| `damage` | Waffen, Pfeile | Schaden |
| `speed`, `reach` | Waffen | Tempo und Reichweite, `1` ist ein normales Einhandschwert |
| `armor` | Rüstungen | Rüstungswert |
| `enchantment` | Waffen, Rüstungen | Name einer Verzauberung aus Skyrim |
| `charge` | Waffen | Ladung der Verzauberung, sonst 1000 |
| `strength`, `duration` | Tränke, Essen | Stärke und Dauer in Sekunden. Bei mehreren Wirkungen gilt das für die erste. |
| `text` | Bücher | Inhalt des Buchs, `\n` beginnt eine neue Zeile |
| `recipe` | alles | Herstellen: `at` ist `forge` (Schmiede), `skyforge` (Himmelsschmiede), `smelter` (Schmelzofen), `tanning` (Gerbgestell) oder `cooking` (Kochtopf). `needs` nennt die Zutaten mit Anzahl, `count` wie viele herauskommen. |
| `improve` | Waffen, Rüstungen | Zutaten zum Verbessern am Schleifstein oder an der Werkbank |

- Als Zutat gehen auch eigene Gegenstände, mit ihrer `id`.
- Tippfehler meldet NordCore beim Importieren und schlägt den richtigen Namen vor.
- Ändere eine `id` nicht mehr, sobald jemand deine Mod spielt. Daran hängt die Nummer, die Spielstände sich merken. Neue Gegenstände fügst du **am Ende** der Liste an.
- Im Skript bekommst du einen eigenen Gegenstand mit `form("FrostForgeBlade", "frost-forge.esp")`.

Ein vollständiges Beispiel mit Schwert, Helm, Trank und Buch ist die [Frostschmiede](../examples/FrostForge).

### Aussehen

Ohne weitere Angabe sieht ein Gegenstand aus wie seine Vorlage. So änderst du das:

| Angabe | Bedeutung |
|---|---|
| `look` | Name eines anderen Gegenstands derselben Art, dessen Aussehen er bekommt, zum Beispiel `"look": "GlassSword"` |
| `texture` | Eigenes Bild als `.png` oder `.jpg`, höchstens 4096 × 4096 Punkte. Es ersetzt die wichtigste Textur. |
| `model` | Eigenes Modell als `.obj`, dann gehört immer eine `texture` dazu. Oder ein fertiges `.nif`, aus Skyrim oder aus deinem Ordner `data`, zum Beispiel `"clutter/bucket01.nif"`. |
| `scale` | Größe eines `.obj`, `1` lässt sie, wie sie ist |
| `normal` | Eigene Normal-Map zur `texture`, für feine Unebenheiten |

Bilder und `.obj`-Modelle kommen in den Ordner `assets`. In der `items.json` steht nur ihr Name:

```json
{
  "id": "CrystalBlade",
  "name": "Kristallklinge",
  "like": "SteelSword",
  "model": "crystal_blade.obj",
  "texture": "crystal_blade.png"
}
```

- Ein `.obj` speichert jedes 3D-Programm, zum Beispiel Blender. Es darf höchstens 65.535 Punkte und ebenso viele Dreiecke haben.
- Hat ein Modell mehrere Texturen, nennst du sie einzeln: `"texture": { "steelsword": "klinge.png" }`. Schreibst du einen falschen Namen, zählt NordCore die richtigen auf.
- Rüstungen können nur `look`, `texture` und `normal`, denn ihre Modelle müssen sich mit dem Körper bewegen. Bögen und Armbrüste brauchen aus demselben Grund ein `.nif` statt eines `.obj`.
- Die fertigen Modelle baut NordCore auf dem PC des Spielers aus dessen eigenem Skyrim. In deiner `.skmod` sind nur deine eigenen Dateien.

### Objekte für die Welt

In dieselbe Datei gehören auch Dinge, die man nicht einsteckt: Säulen, Truhen, Möbel, Lichter. Die Art bestimmt wieder die Vorlage:

```json
[
  {
    "id": "CrystalSpire",
    "name": "Kristallsäule",
    "like": "C06StatueOfYsgramor",
    "model": "crystal_spire.obj",
    "texture": "crystal.png",
    "action": "Berühren"
  },
  { "id": "CrystalLight", "like": "DefaultTorch01NS", "color": "#B48CFF", "radius": 400 }
]
```

| Vorlage | Eigene Angaben |
|---|---|
| Benutzbares Objekt, Pflanze | `action`: das Wort, das beim Anschauen erscheint, zum Beispiel „Berühren“ |
| Truhe, Fass | `contents`: Inhalt mit Anzahl, etwa `{ "Gold001": 50 }`. Skyrim füllt sie nicht wieder auf und leert sie auch nicht. |
| Licht | `color` wie `"#FFAA33"` und `radius`, die Reichweite. Ein `name` ist nicht nötig. |
| Möbel, Tür, Dekoration | nur das [Aussehen](#aussehen). Dekoration braucht keinen `name`. |

`value`, `weight`, `recipe` und alles andere aus der ersten Tabelle gelten hier nicht.

In die Welt stellst du ein Objekt mit einem Skript, siehe [Rezepte](#rezepte). Es bleibt dort im Spielstand, bis du es mit `Delete()` entfernst.

## Eigene Bewegungen

Bewegungen beschreibst du in einer Datei `animations.json` neben der `mod.json`. Pandora oder FNIS braucht deine Mod dafür nicht.

```json
[
  { "id": "Wave", "like": "IdleWave", "speed": 0.5 },
  { "id": "Dance", "file": "dance.hkx", "loop": true },
  {
    "id": "Salute",
    "poses": [
      { "at": 0 },
      { "at": 0.5, "RightUpperArm": [90, 0, 0], "Head": [-10, 0, 0] },
      { "at": 1.5, "RightUpperArm": [90, 0, 0], "Head": [-10, 0, 0] },
      { "at": 2 }
    ]
  }
]
```

Im Skript spielst du sie mit ihrer `id` ab:

```lua
on_key("J", function()
    papyrus.Game.ForceThirdPerson()
    play(player, "Salute")
end)
```

| Angabe | Bedeutung |
|---|---|
| `id` | Eigener Name aus Buchstaben ohne Umlaute, Ziffern und `_`. Pflicht. |
| `like` | Eine Bewegung aus Skyrim. Bei einem Tippfehler nennt NordCore ähnliche Namen. |
| `file` | Eine fertige `.hkx`-Datei aus dem Ordner `assets`. Dateien für das alte Skyrim wandelt NordCore um. |
| `poses` | Selbst geschriebene Haltungen, siehe unten |
| `loop` | Mit `true` wiederholt sich die Bewegung, bis `stop(player)` sie beendet. |
| `speed` | Tempo von 0.1 bis 10, `1` ist normal |

Von `like`, `file` und `poses` gibst du genau eins an.

- Die eigene Figur sieht man nur von außen, daher `ForceThirdPerson`.
- `play` geht mit allen menschenähnlichen Figuren, nicht mit Tieren und den meisten Ungeheuern.
- `play(player, "IdleWave")` spielt auch ohne `animations.json` eine Bewegung aus Skyrim ab.

### Haltungen schreiben

Jede Haltung nennt mit `at` ihren Zeitpunkt in Sekunden und dahinter, was sich gegenüber dem ruhigen Stehen dreht. Was du weglässt, bleibt in Ruhe. Dazwischen bewegt sich die Figur von selbst weich weiter. Die erste Haltung beginnt bei `0`, die letzte endet spätestens nach 60 Sekunden.

Die drei Zahlen sind Winkel in Grad:

| Zahl | Dreht um | Beispiel mit dem hängenden Arm |
|---|---|---|
| 1. | die Achse von links nach rechts | `[90, 0, 0]` hebt ihn nach vorn |
| 2. | die Achse von hinten nach vorn | `[0, 90, 0]` hebt den linken zur Seite, `[0, -90, 0]` den rechten |
| 3. | die Achse von unten nach oben | bewegt einen schon gehobenen Arm waagerecht |

Beim Oberkörper und Kopf beugt eine negative erste Zahl nach vorn.

- Körperteile: `Body` (die ganze Figur), `Hips`, `Belly`, `Chest`, `Neck`, `Head`, und mit `Right` oder `Left` davor `Shoulder`, `UpperArm`, `Forearm`, `Hand`, `Fingers`, `Thigh`, `Calf`, `Foot`.
- Alles, was an einem Körperteil hängt, geht mit: Drehst du den Oberarm, folgt die Hand.
- `"move": [0, 0, -20]` verschiebt die ganze Figur, hier nach unten. Ein Mensch ist etwa 128 groß.

Alles zusammen zeigt die [Kristallwerkstatt](../examples/CrystalWorkshop) ([fertige Datei](../examples/CrystalWorkshop.skmod)).

## Eigene Welten

Aus einem Bild in Graustufen macht NordCore ein Land, in dem man herumlaufen kann: Schwarz ist tief, Weiß ist hoch. Du brauchst dafür nur ein Malprogramm und eine Datei `worlds.json`:

```json
[
  {
    "id": "MistIsle",
    "name": "Nebelinsel",
    "map": "isle.png",
    "height": 4500,
    "water": 50,
    "snow": 165,
    "plants": [
      { "what": ["TreePineForest01", "TreePineForest02"], "count": 350 }
    ],
    "objects": [
      { "what": "Campfire01Burning", "at": [131, 122] }
    ]
  }
]
```

Das Bild `isle.png` liegt im Ordner `assets`. Hin kommst du mit einer Zeile im Skript, zurück mit `travel()`:

```lua
on_key("O", function()
    travel("MistIsle")
end)
```

Das vollständige Beispiel ist [Mist Isle](../examples/MistIsle) ([fertige Datei](../examples/MistIsle.skmod)).

**Das Bild:** Ein Bildpunkt ist ein Punkt im Gelände, etwa 1,8 Meter vom nächsten entfernt. 257 × 257 Punkte sind eine Insel, die man in etwa eineinhalb Minuten überquert, höchstens gehen 2049 × 2049. Oben im Bild ist Norden. Male weiche Übergänge, harte Kanten werden zu steilen Wänden. Ein Weichzeichner hilft fast immer.

| Angabe | Bedeutung |
|---|---|
| `id` | Name der Welt für Skripte, nur Buchstaben, Ziffern und Unterstriche. Pflicht. |
| `name` | Wie die Welt im Spiel heißt. Pflicht. |
| `map` | Das Bild für die Höhen, als `.png` oder `.jpg` in `assets`. Pflicht. |
| `height` | Wie hoch Weiß liegt, in Skyrims Einheiten. 70 Einheiten sind etwa ein Meter. Sonst 4000. |
| `water` | Bis zu welchem Grau Wasser steht, von 0 bis 255. Den Wert zeigt dir die Pipette im Malprogramm. Ohne die Angabe gibt es kein Wasser. |
| `snow` | Ab welchem Grau Schnee liegt, von 0 bis 255 |
| `ground` | Andere Böden: `flat` für ebenes Land, `steep` für Hänge, `shore` für Strand und Meeresgrund, `snow` für den Schnee. Zum Beispiel `{ "flat": "LTundra01", "steep": "LRocks01" }`. |
| `paint` | Gemalte Böden, siehe unten |
| `start` | Wo man ankommt, als Punkt im Bild. Sonst in der Mitte. |
| `plants` | Was NordCore von selbst verteilt: `what` nennt eine Sorte oder mehrere, `count` wie viele, `scale` die Größe. Pflanzen stehen nicht im Wasser, nicht an steilen Hängen und nicht auf gemalten Böden. |
| `creatures` | Tiere und andere Figuren, verteilt wie `plants`, zum Beispiel `[{ "what": ["EncDeer", "EncWolf"], "count": 12 }]` |
| `objects` | Was an einer bestimmten Stelle steht, auch Figuren: `what` und `at`, dazu auf Wunsch `turn` (Drehung in Grad), `scale` (Größe) und `raise` (wie weit über dem Boden). |
| `climate`, `music` | Wetter und Musik aus Skyrim, sonst `SkyrimClimate` und `MUSExploreForestPine` |

Punkte wie `[131, 122]` zählst du so, wie dein Malprogramm sie anzeigt: zuerst von links, dann von oben.

**Wege und Felder malen:** Lege ein zweites Bild an, zum Beispiel eine Kopie des ersten, und male mit kräftigen Farben darauf. `"paint": { "image": "paths.png", "colors": { "#FF0000": "LDirtPath01" } }` macht aus allem Roten einen Weg. Was keine der genannten Farben hat, bleibt, wie es ist.

**Ein Portal statt einer Taste:** Stelle etwas zum Benutzen in die Welt, zum Beispiel die Bank `CommonBench01`, und reagiere darauf. Wer sie benutzt, kommt hier zurück nach Himmelsrand:

```lua
on("activate", function(e)
    if e.actor == player and e.target:GetBaseObject() == form("CommonBench01") and player:GetWorldSpace() == form("MistIsle", "mist-isle.esp") then
        travel()
    end
end)
```

**Welche Namen es gibt:** Für `what` gilt jedes Objekt, jeder Gegenstand und jede Figur mit ihrem Namen aus dem Creation Kit, auch deine eigenen aus der [items.json](#eigene-gegenstände). Böden beginnen mit `L`, zum Beispiel `LFieldGrass01`, `LTundra01`, `LSnow01`, `LRocks01`, `LDirt02`, `LPineForest01` und `LCoastBeach01`. Vertippst du dich, schlägt NordCore den ähnlichsten Namen vor.

- NordCore baut auch die Fernsicht, damit Berge, Wälder und Meer bis zum Horizont zu sehen sind. Bei Bäumen geht das mit Skyrims Kiefern (`TreePineForest…`) und Espen (`TreeAspen…`), bei Gebäuden, Mauern und Felsen mit allem, was Skyrim auch selbst von weitem zeigt, etwa `Farmhouse01` oder `ImpExtTower01`. Alles andere taucht erst in der Nähe auf, auch deine Modelle aus der `items.json`.
- Hinter dem Rand des Bildes geht nur die Fernsicht weiter. Umgib dein Land am besten mit Wasser oder hohen Bergen.
- NordCore legt auch die Wege an, auf denen Figuren laufen. Sie meiden steile Hänge, tiefes Wasser, Baumstämme und alles Große, was du hingestellt hast.
- `travel` merkt sich, wo du warst. `travel()` bringt dich genau dorthin zurück.
- Änderst du die Karte in einer neuen Version deiner Mod, kann ein Spieler, der gerade dort steht, im Boden landen. Sag ihm, dass er vorher zurückreisen soll.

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
| `open` | Eine Tür oder Truhe geht auf oder zu | `target`, `actor`, `opened` |
| `hit` | Ein Treffer | `target`, `attacker`, `source` (Waffe oder Zauber), `projectile`, dazu `power`, `sneak`, `bash`, `blocked` (`true` oder `false`) |
| `shot` | Die Spielfigur schießt mit Bogen oder Armbrust | `weapon`, `ammo`, `power` (0 bis 1) |
| `spell` | Jemand wirkt einen Zauber | `actor`, `spell` |
| `effect` | Ein magischer Effekt beginnt | `target`, `caster`, `effect` |
| `combat` | Ein Kampf beginnt oder endet | `actor`, `target`, `state` (`"start"`, `"search"` oder `"end"`) |
| `bleedout` | Jemand geht schwer verletzt in die Knie | `actor` |
| `location` | Jemand wechselt den Ort | `actor`, `from`, `to` |
| `furniture` | Jemand setzt sich, legt sich hin oder benutzt eine Werkbank | `actor`, `furniture`, `entered` (`false` beim Aufstehen) |
| `sleep` | Die Spielfigur legt sich schlafen | `hours` (geplante Stunden) |
| `wake` | Die Spielfigur wacht auf | `interrupted` (`true`, wenn sie geweckt wurde) |
| `travel` | Eine Schnellreise ist zu Ende | `hours` (vergangene Stunden) |
| `quest` | Eine Quest erreicht einen neuen Abschnitt | `quest`, `stage` |
| `stat` | Skyrims Statistik ändert sich | `name` (englisch), `value` (neuer Stand) |

- Jedes Feld kann `nil` sein. Beim Tod durch einen Sturz gibt es zum Beispiel keinen `killer`.
- Fast alles gilt für **alle** Figuren in der Nähe, nicht nur für dich. Prüfe also zum Beispiel `event.actor == player`.
- `hit` und `effect` kommen im Kampf sehr oft, ein einziger Schlag mit einer verzauberten Waffe löst mehrere aus.
- Hinter `stat` steckt mehr, als man denkt: Unter „Level Increases“ meldet Skyrim zum Beispiel einen Stufenaufstieg, unter „Locations Discovered“ einen neuen Ort. Weitere sind „Dungeons Cleared“, „Quests Completed“, „Days Passed“ und „Dragon Souls Collected“. Die [API-Prüfung](../examples/ApiCheck) schreibt dir jeden ins Protokoll, den sie sieht.
- Die FormIDs in `source`, `spell`, `effect` und `quest` gehören zur Vorlage, also zum Beispiel zu „Eisenschwert“ und nicht zu genau diesem einen Schwert.

### Dinge beim Namen nennen

Fast alles in Skyrim hat einen Namen aus dem Creation Kit. Damit musst du keine Nummern abschreiben:

```lua
local sword = form("IronSword")
player:AddItem(sword, 1, false)
```

- Es ist nicht der Name, den man im Spiel sieht, sondern der aus dem Creation Kit, dort „Editor ID“ genannt. Groß- und Kleinschreibung ist egal.
- **Den richtigen Namen finden:** Schreib vorübergehend `form("*Sword*")` in dein Skript. Die Mod hält dann an, und im [Bericht](#fehler-finden) stehen alle Namen, in denen „Sword“ vorkommt, bis zu 60 davon.
- Ohne weitere Angabe sucht NordCore in Skyrim und seinen drei Erweiterungen. Für eine andere Mod schreibst du ihr Plugin dazu: `form("MeinZauber", "MeineMod.esp")`. Fehlt es, kommt `nil`.
- Bei einem Tippfehler hält die Mod an und NordCore schlägt den ähnlichsten Namen vor.
- Nicht dabei sind Innenräume, Welten, Gespräche und einzelne Dinge oder Figuren, die irgendwo in der Welt stehen. Dafür brauchst du die FormID.

### Auf Tasten reagieren

```lua
on_key("K", function()
    notify("Du hast K gedrückt.")
end)
```

Möglich sind `A` bis `Z`, `0` bis `9`, `F1` bis `F12`, `Num0` bis `Num9` sowie `Space`, `Tab`, `Enter`, `Backspace`, `Insert`, `Delete`, `Home`, `End`, `PageUp`, `PageDown`, `Left`, `Right`, `Up`, `Down`, `Mouse4` und `Mouse5`.

- In Menüs, in der Konsole und solange Skyrim nicht im Vordergrund ist, passiert nichts.
- Skyrim bekommt die Taste trotzdem. Nimm also eine, die im Spiel frei ist, zum Beispiel `K`, `G` oder `B`.
- Schreib die Taste am besten in `settings` und benutze `on_key(settings.key, …)`. Dann muss niemand dein Skript ändern, um sie zu wechseln.

### Sich etwas merken

Alles in der Tabelle `saved` landet im Spielstand und ist nach dem Laden wieder da:

```lua
saved.visits = (saved.visits or 0) + 1
notify("Du bist zum " .. saved.visits .. ". Mal hier.")
```

- Beim ersten Mal ist `saved` leer, deshalb das `or 0`.
- Merken lassen sich Zahlen, Texte, `true` und `false`, Formen wie `player` und Tabellen daraus. Funktionen gehen nicht.
- **Jeder Spielstand hat sein eigenes `saved`.** Lädst du einen älteren, gilt wieder dessen Stand. Ein neues Spiel beginnt leer.
- Gespeichert wird zusammen mit dem Spiel. Was seit dem letzten Speichern passiert ist, geht beim Laden verloren, genau wie im Spiel selbst.
- Gibt es eine gemerkte Form nicht mehr, weil ihr Plugin fehlt, fällt sie weg.
- Gewöhnliche Variablen beginnen weiterhin bei jedem Laden von vorn.

### Mit anderen Mods reden

Mit `send` verschickst du eine Nachricht, auf die jede Mod mit `on` warten kann:

```lua
on("stat", function(event)
    if event.name == "Level Increases" then
        send("level", { level = event.value + 1 })
    end
end)
```

Die andere Mod setzt die `id` deiner Mod davor. Heißt sie `meine-erste-mod`, sieht das so aus:

```lua
on("meine-erste-mod:level", function(data)
    notify("Stufe " .. data.level .. "!")
end)
```

- Mitgeben kannst du dasselbe, was auch in `saved` darf. Jeder Empfänger bekommt eine eigene Kopie.
- Hört niemand zu, passiert nichts. Du musst also nicht prüfen, ob die andere Mod da ist.
- Eine Nachricht kommt einen Augenblick später an. Direkt nach dem Laden warten alle Mods schon, die ihr `on` gleich am Anfang von `main.lua` stehen haben.
- Beschreibe deine Nachrichten in der Anleitung deiner Mod und ändere sie später möglichst nicht mehr.

### Was immer da ist

| Befehl | Wirkung |
|---|---|
| `notify("Text")` | Zeigt oben links eine Meldung. |
| `print(...)` | Schreibt ins [Protokoll](#fehler-finden), im Spiel sieht man nichts. |
| `wait(5)` | Wartet 5 Sekunden. Das Spiel läuft weiter. |
| `after(5, function() … end)` | Führt etwas in 5 Sekunden aus, das Skript läuft sofort weiter. |
| `every(5, function() … end)` | Wiederholt etwas alle 5 Sekunden. |
| `player` | Die Spielfigur. |
| `form("Gold001")` | Etwas aus Skyrim über seinen [Namen](#dinge-beim-namen-nennen). |
| `form(0xF)` | Dasselbe über die FormID. |
| `form(0x800, "MeineMod.esp")` | Etwas aus einem Plugin. Fehlt das Plugin, kommt `nil`. |
| `settings.name` | Ein Wert aus der `mod.json`. |
| `travel("Name")`, `travel()` | Bringt den Spieler in eine [eigene Welt](#eigene-welten) und wieder zurück |
| `effects.name.on` | Schaltet einen eigenen [Bildeffekt](#eigene-bildeffekte) ein oder aus. |
| `saved.name` | Ein Wert, der [im Spielstand bleibt](#sich-etwas-merken). |
| `on_key("K", function() … end)` | Reagiert auf eine [Taste](#auf-tasten-reagieren). |
| `send("name", { … })` | Schickt eine [Nachricht an andere Mods](#mit-anderen-mods-reden). |
| `play(player, "IdleWave")` | Lässt eine Figur eine [Bewegung](#eigene-bewegungen) machen, eine eigene oder eine aus Skyrim. |
| `stop(player)` | Beendet die Bewegung. |
| `require("teile/beute")` | Lädt ein eigenes Skript, hier `scripts/teile/beute.lua`. |

Zeiten sind Sekunden in Echtzeit, nicht in Spielzeit, und mindestens 0,1. Aus Lua gibt es außerdem `string`, `table`, `math` und `utf8`.

### Alles aus Papyrus benutzen

Papyrus ist Skyrims eigene Skriptsprache. **Jede ihrer Funktionen kannst du direkt aufrufen**, auch die von anderen installierten Mods. Funktionen, die erst SKSE mitbringt, gibt es nur mit SKSE. Trage dann `"skse"` bei `needs` ein. Nachschlagen kannst du sie im [Wiki zum Creation Kit](https://ck.uesp.net/wiki/Category:Papyrus).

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

**Ausgeruht aufwachen**

```lua
on("wake", function(event)
    if not event.interrupted then
        player:RestoreActorValue("Stamina", 1000)
        notify("Du hast gut geschlafen.")
    end
end)
```

**Schleichangriffe belohnen**

```lua
local reward = form("Gold001")

on("hit", function(event)
    if event.attacker == player and event.sneak then
        player:AddItem(reward, 5, true)
        notify("Lautlos!")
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

**Einen Ort merken und dorthin zurückkehren**

```lua
on_key("G", function()
    if saved.marker then
        saved.marker:MoveTo(player, 0.0, 0.0, 0.0, true)
    else
        -- 0x3B ist ein unsichtbarer Marker aus Skyrim.
        saved.marker = player:PlaceAtMe(form(0x3B), 1, true, false)
    end
    notify("Ort gemerkt.")
end)

on_key("B", function()
    if saved.marker then
        player:MoveTo(saved.marker, 0.0, 0.0, 0.0, true)
    else
        notify("Du hast noch keinen Ort gemerkt.")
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

**Ein eigenes Objekt aufstellen**

```lua
local spire = form("CrystalSpire", "crystal-workshop.esp")

on_key("H", function()
    if spire then
        saved.spire = player:PlaceAtMe(spire, 1, true, false)
        notify("Die Säule steht.")
    end
end)

on("activate", function(event)
    if event.actor == player and event.target == saved.spire then
        notify("Die Säule summt leise.")
    end
end)
```

Das Objekt steht genau dort, wo du stehst. Wie du es vor dich stellst, zeigt die [Kristallwerkstatt](../examples/CrystalWorkshop).

**Ein Skript, das eine andere Mod nutzt, wenn sie da ist**

```lua
local special = form(0x800, "AndereMod.esp")

if special then
    player:AddItem(special, 1, false)
else
    print("AndereMod.esp ist nicht aktiv, das ist in Ordnung.")
end
```

## Eigene Bildeffekte

Ein Bildeffekt verändert Skyrims fertiges Bild, bevor die Menüs darüberkommen: andere Farben, Nebel, ein Comic-Look, ein Blick wie durch Wasser. Er ist eine einzige Datei im Ordner `effects`, zum Beispiel `effects/warm.hlsl`:

```hlsl
float4 effect(float2 uv)
{
    return color(uv) * float4(1.2, 1.0, 0.8, 1);
}
```

Das ist schon der ganze Effekt. Zusammen mit einer `mod.json` ist es eine fertige Mod, ein Skript brauchst du nicht. Die Sprache heißt [HLSL](https://learn.microsoft.com/windows/win32/direct3dhlsl/dx-graphics-hlsl). Sie sieht aus wie einfaches C und läuft auf der Grafikkarte.

Skyrim ruft `effect` für jeden Bildpunkt einmal auf. `uv` sagt, für welchen: `uv.x` geht von 0 (links) bis 1 (rechts), `uv.y` von 0 (oben) bis 1 (unten). Zurück gibst du die neue Farbe, also Rot, Grün und Blau von 0 bis 1. Der vierte Wert zählt nicht.

| Was du benutzen kannst | Bedeutung |
|---|---|
| `color(uv)` | Die Farbe des Bildes an dieser Stelle. Du darfst auch neben dir nachsehen. |
| `depth(uv)` | Wie weit weg ist, was man dort sieht, in Skyrims Einheiten. 70 Einheiten sind etwa ein Meter, der Himmel ist sehr weit weg. |
| `time` | Sekunden, die fortlaufend zählen. Damit bewegt sich etwas. |
| `size` | Breite und Höhe des Bildes in Bildpunkten |
| `pixel` | Die Größe eines Bildpunkts. `uv + pixel` ist der Nachbar schräg rechts unten. |
| deine Einstellungen | Jede Zahl und jedes `true`/`false` aus `settings` in der `mod.json`, unter demselben Namen. |

**Mit Einstellung:** Steht in der `mod.json` `"settings": { "strength": { "value": 0.5, "name": "Stärke", "min": 0.0, "max": 1.0, "step": 0.1 } }`, bekommt der Spieler dafür einen Regler, und im Effekt ist es einfach `strength`:

```hlsl
// Nebel, der mit der Entfernung dichter wird.
float4 effect(float2 uv)
{
    float fog = saturate(depth(uv) / 10000) * strength;
    return lerp(color(uv), float4(0.6, 0.7, 0.8, 1), fog);
}
```

**Aus dem Skript steuern:** Von selbst sind alle Effekte an, sobald ein Spielstand geladen ist. `effects.fog.on = false` schaltet `effects/fog.hlsl` aus. Auch die Werte kannst du beim Spielen ändern, jeden Effekt für sich: `effects.fog.strength = 0.9`. Das gilt ab dem nächsten Bild und bis zum nächsten Laden. Hier wird die Welt grau, wenn du fast tot bist:

```hlsl
// effects/fading.hlsl, dazu in der mod.json: "settings": { "amount": 0.0 }
float4 effect(float2 uv)
{
    float4 here = color(uv);
    float gray = dot(here.rgb, float3(0.3, 0.6, 0.1));
    return lerp(here, gray, amount);
}
```

```lua
-- scripts/main.lua
every(0.5, function()
    local health = player:GetActorValuePercentage("Health")
    effects.fading.amount = math.max(0, 1 - health * 2)
end)
```

- Hat eine Mod mehrere Effekte, kommen sie der Reihe nach dran, nach Dateinamen geordnet. Jeder sieht, was der vorige daraus gemacht hat. Danach kommen die der nächsten Mod.
- Eigene Funktionen schreibst du vor `effect`. Nenne sie und deine Variablen anders als alles aus der Tabelle oben.
- Bei einem Fehler nennt der Spielbericht Datei und Zeile, die Meldung selbst ist auf Englisch.
- Namen mit Umlauten oder Bindestrichen kennt HLSL nicht. Solche Einstellungen gibt es nur im Skript.
- Mehr als 100 Mal je Bildpunkt solltest du `color` oder `depth` nicht aufrufen, sonst ruckelt es auf schwächeren Karten.

## Shader von Skyrim ersetzen

Ein Shader ist ein kleines Programm auf der Grafikkarte. Skyrim hat davon Tausende: für Wasser, Schatten, Kantenglättung und vieles mehr. Mit dem Ordner `shaders` tauschst du einzelne davon aus, zum Beispiel gegen schnellere. Für neue Farben oder Nebel nimm lieber einen [Bildeffekt](#eigene-bildeffekte), das ist viel einfacher.

```
Schnelles Wasser.skmod
├── mod.json
└── shaders/
    └── reflections.78d7402edbfed5d1.hlsl
```

Vor `.hlsl` steht die Prüfsumme des Shaders, den du ersetzt. Der Name davor ist frei. In der Datei steht ein vollständiger Pixel-Shader mit der Funktion `main`. Kommt darin `[numthreads` vor, wird es ein Compute-Shader. Eingänge, Texturen und Konstanten müssen genau dort liegen, wo der alte Shader sie erwartet. Ein Programm wie [RenderDoc](https://renderdoc.org) zeigt sie dir und speichert den alten Shader als Datei. Die Prüfsumme rechnest du so aus:

```python
import sys
summe = 0xcbf29ce484222325
for byte in open(sys.argv[1], "rb").read():
    summe = (summe ^ byte) * 0x100000001b3 % 2**64
print(f"{summe:016x}")
```

- Passt die Prüfsumme zu keinem Shader, passiert nichts. Nach einem Update von Skyrim kann deine Mod also höchstens wirkungslos werden.
- In `Dokumente\My Games\Skyrim Special Edition\SKSE\NordCore.log` steht zu jeder Datei, ob Skyrim den Shader benutzt.
- Ersetzen zwei Mods denselben Shader, gilt die, deren `id` im Alphabet zuerst kommt.
- Hat eine Datei einen Fehler, ersetzt NordCore keinen Shader dieser Mod und nennt im Spielbericht Datei und Zeile.
- Schreibe deinen Shader selbst. Skyrims Shader gehören Bethesda und dürfen nicht in deine Mod.
- Zusammen mit ENB oder Community Shaders ist das nicht erprobt. Tauschen sie denselben Shader aus, wirkt deiner nicht.

## Einen anderen Renderer mitbringen

Skyrim zeichnet mit DirectX 11 über zwei Dateien: `d3d11.dll` und `dxgi.dll`. Legst du eigene in den Ordner `renderer`, nimmt Skyrim deine. Damit kann eine Mod das Zeichnen ganz übernehmen, zum Beispiel mit Vulkan, oder sich nur dazwischenschalten.

```
Mein Renderer.skmod
├── mod.json
└── renderer/
    ├── d3d11.dll
    ├── dxgi.dll        nur, wenn dein Renderer sie braucht
    └── dxvk.conf       eigene Einstellungen, falls es welche gibt
```

Programmieren musst du dafür nichts, wenn es den Renderer schon gibt. [DXVK](https://github.com/doitsujin/dxvk/releases) zum Beispiel übersetzt DirectX 11 nach Vulkan: Nimm `d3d11.dll` und `dxgi.dll` aus seinem Ordner `x64`, dazu eine `mod.json`, fertig. Die neueste Fassung braucht auch einen neuen Grafiktreiber. Findet sie keine passende Karte, beendet sich Skyrim sofort, dann hilft oft eine ältere wie 2.6.2. Achte bei fremden Dateien auf ihre Lizenz, bevor du sie weitergibst.

- NordCore legt den Inhalt von `renderer` neben `SkyrimSE.exe` und räumt ihn beim Ausschalten wieder weg.
- Es braucht 64-Bit-DLLs. Mindestens eine der beiden muss direkt in `renderer` liegen.
- Immer nur ein Renderer ist eingeschaltet. ENB sitzt an derselben Stelle und zählt deshalb mit.
- Ein Renderer ist Programmcode und darf alles. NordCore weist beim Import darauf hin.

## Fehler finden

- Nach dem Spiel nennt NordCore im Bericht jede Mod, deren Skript einen Fehler hatte, mit Datei und Zeile: `main.lua:12: Actor hat keine Funktion GetLevle.`
- Alles aus `print` steht in `Dokumente\My Games\Skyrim Special Edition\SKSE\NordCore.log`.
- Nach einem Fehler hält NordCore nur diese eine Mod an. Alle anderen und das Spiel laufen weiter. Beim nächsten Laden startet sie neu.

| Meldung | Was hilft |
|---|---|
| `… braucht 3 Werte …` | Du hast Werte weggelassen, die in Papyrus freiwillig sind. |
| `… hat keine Funktion …` | Tippfehler, oder die Funktion gehört zu einer anderen Art von Form. |
| `… gibt es nichts mit dem Namen …` | Tippfehler im Namen, oder er gehört zu einem Plugin, das du dazuschreiben musst. |
| `Das Papyrus-Skript … gibt es nicht` | Tippfehler, oder die Mod mit diesem Skript fehlt. |
| `attempt to index a nil value` | Etwas ist `nil`. Prüfe es vorher mit `if`. |
| `saved… lässt sich nicht merken` | In `saved` steht etwas Verbotenes, etwa eine Funktion. |
| `Das Skript rechnet zu lange` | Meist eine Schleife ohne Ende. Mit `wait(1)` darin läuft sie im Hintergrund. |

## Mit anderen Mods vertragen

- Skripte ändern keine Dateien. Beliebig viele Mods können auf dasselbe Ereignis reagieren, ohne sich in die Quere zu kommen.
- Lege in `data` nur ab, was du wirklich änderst. Bei gleichen Dateien gewinnt die Mod, die in der Liste weiter unten steht.
- Soll eine andere Mod auf deine reagieren können, [verschicke Nachrichten](#mit-anderen-mods-reden).
- Verlass dich nicht auf fremde Mods. Prüfe mit `form(…, "Plugin.esp")`, ob sie da sind, oder trage sie bei `needs` ein.
- Jede Mod läuft für sich. Ihre Variablen sieht keine andere.

## Grenzen

- In `saved` passen je Mod höchstens 20.000 Werte und 1 MB Text.
- Schaltest du **alle** Mods mit Skripten aus und speicherst dann, fehlt in diesem neuen Spielstand, was sie sich gemerkt hatten. Solange noch eine davon läuft, bleibt auch das der anderen erhalten.
- Tasten gibt es nur für Tastatur und Maus, nicht für Gamepads.
- Eigene Gegenstände und Objekte gehen nur über [items.json](#eigene-gegenstände). Neue Zauber, Figuren, Innenräume und Quests brauchen weiterhin ein Plugin in `data`.
- [Eigene Welten](#eigene-welten) haben keine Übersichtskarte wie Himmelsrand.
- Eigene Bewegungen gibt es nur für Figuren mit menschlichem Körper. Kämpfen, Gehen und andere eingebaute Bewegungen ersetzen sie nicht.
- Alles aus `items.json` und `animations.json` ist im echten Spiel noch nicht erprobt.
- Bildeffekte verändern nur das fertige Bild. Schatten, Licht und einzelne Gegenstände neu zu zeichnen geht damit nicht, dafür müsstest du [Shader ersetzen](#shader-von-skyrim-ersetzen). Zusammen mit ENB sind sie nicht erprobt.
- Es gibt noch keine eigenen Menüs. Dafür brauchst du weiterhin eine SKSE-Erweiterung oder Papyrus, beides darf in `data` liegen.
- Listen (Arrays) von Papyrus kann ein Skript weder übergeben noch lesen.
- Skripte haben keinen Zugriff auf Dateien, Internet oder andere Programme. Für SKSE-Erweiterungen in `data` gilt das nicht, sie dürfen alles.
