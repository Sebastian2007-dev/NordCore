"""Baut examples/GodMode/data/GodMode.esp und packt examples/GodMode.skmod.

Zeigt nebenbei, wie wenig ein Zauber in Skyrim braucht: einen Effekt (MGEF) und den Zauber selbst (SPEL).
Aussehen und Klang sind Verweise auf Skyrims eigene Funken, kopiert wird nichts.
"""
import struct
import zipfile
from pathlib import Path

EXAMPLES = Path(__file__).resolve().parent.parent / "examples"
MOD = EXAMPLES / "GodMode"

# Die erste Stelle ist die Nummer des Plugins: 0 = Skyrim.esm, 1 = dieses hier.
EFFECT, SPELL = 0x01000800, 0x01000801
DAMAGE = 1_000_000.0

HOSTILE, DETRIMENTAL, NO_AREA, KEEPS_VISUALS = 0x1, 0x4, 0x800, 0x1000
COST_IS_FIXED, NOT_ABSORBED, IGNORES_RESISTANCE = 0x1, 0x80000, 0x100000
HEALTH, DESTRUCTION, NOTHING = 24, 20, -1
# Wirkt, solange man die Taste hält, ohne Aufladen.
CONCENTRATION, AIMED = 2, 2


def field(kind, data):
    return kind + struct.pack("<H", len(data)) + data


def text(kind, value):
    # Nur ASCII, damit der Text in jeder Sprachfassung stimmt.
    return field(kind, value.encode("ascii") + b"\0")


def record(kind, form, fields, flags=0):
    data = b"".join(fields)
    return kind + struct.pack("<IIIIHH", len(data), flags, form, 0, 44, 0) + data


def group(kind, records):
    return b"GRUP" + struct.pack("<I4sIII", 24 + len(records), kind, 0, 0, 0) + records


effect_data = struct.pack(
    "<IfIiiHHIfIIIIffffIiIIIIiIIIfIfIIIIIIIff",
    HOSTILE | DETRIMENTAL | NO_AREA | KEEPS_VISUALS, 0, 0, DESTRUCTION, NOTHING,  # Art, Grundkosten, -, Schule, Widerstand
    0, 0, 0x057C68, 0, 0x057C67, 0,             # Licht, Nachwirkung, Trefferschimmer, Verzauberung
    0, 0, 0, 0, 0, 0,                           # Mindestfertigkeit, Fläche, Zauberzeit, Nachwirkung, zweiter Wert
    0, HEALTH, 0x034190, 0,                     # Art: Wert ändern; welcher Wert; Geschoss, Explosion
    CONCENTRATION, AIMED, NOTHING,
    0x058E9B, 0, 0x038B05, 1.4, 0, 1,           # Hand, Treffer, Einschlag, Übung, beidhändig, Größe
    0, 0, 0, 0, 0, 0, 0, 0, 0)
assert len(effect_data) == 152

effect = record(b"MGEF", EFFECT, [
    text(b"EDID", "NordCoreDeathBoltEffect"),
    text(b"FULL", "Todesblitz"),
    field(b"MDOB", struct.pack("<I", 0x0435A5)),
    field(b"DATA", effect_data),
    field(b"SNDD", struct.pack("<6I", 0, 0x03F208, 3, 0x03F206, 4, 0x03F205)),
    text(b"DNAM", "Ein Blitz ohne Ende. Wen er trifft, der ist tot."),
])
spell = record(b"SPEL", SPELL, [
    text(b"EDID", "NordCoreDeathBolt"),
    field(b"OBND", bytes(12)),
    text(b"FULL", "Todesblitz"),
    field(b"MDOB", struct.pack("<I", 0x09FA64)),
    field(b"ETYP", struct.pack("<I", 0x013F44)),  # in jeder Hand
    text(b"DESC", ""),
    field(b"SPIT", struct.pack("<IIIfIIffI", 0, COST_IS_FIXED | NOT_ABSORBED | IGNORES_RESISTANCE, 0, 0, CONCENTRATION, AIMED, 0, 0, 0)),
    field(b"EFID", struct.pack("<I", EFFECT)),
    field(b"EFIT", struct.pack("<fII", DAMAGE, 0, 1)),
])
# 0x200: belegt keinen der 254 Plätze für gewöhnliche Plugins. Anzahl: zwei Gruppen mit je einem Eintrag.
header = record(b"TES4", 0, [
    field(b"HEDR", struct.pack("<fII", 1.7, 4, 0x802)),
    text(b"CNAM", "NordCore"),
    text(b"MAST", "Skyrim.esm"),
    field(b"DATA", bytes(8)),
], flags=0x200)

plugin = MOD / "data" / "GodMode.esp"
plugin.parent.mkdir(exist_ok=True)
plugin.write_bytes(header + group(b"MGEF", effect) + group(b"SPEL", spell))

with zipfile.ZipFile(EXAMPLES / "GodMode.skmod", "w", zipfile.ZIP_DEFLATED) as archive:
    for file in sorted(path for path in MOD.rglob("*") if path.is_file()):
        # Festes Datum: Ohne Änderung entsteht wieder genau dieselbe Datei.
        entry = zipfile.ZipInfo(file.relative_to(MOD).as_posix(), (2026, 1, 1, 0, 0, 0))
        entry.compress_type = zipfile.ZIP_DEFLATED
        archive.writestr(entry, file.read_bytes())
print(f"Fertig: {EXAMPLES / 'GodMode.skmod'}")
