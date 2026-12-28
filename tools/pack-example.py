"""Packt einen Ordner aus examples in eine .skmod: python tools/pack-example.py ApiCheck"""
import sys
import zipfile
from pathlib import Path

folder = Path(__file__).resolve().parent.parent / "examples" / sys.argv[1]
with zipfile.ZipFile(folder.with_suffix(".skmod"), "w", zipfile.ZIP_DEFLATED) as archive:
    for file in sorted(path for path in folder.rglob("*") if path.is_file()):
        # Feste Zeit, damit aus denselben Dateien dasselbe Archiv entsteht.
        entry = zipfile.ZipInfo(file.relative_to(folder).as_posix(), (2026, 1, 1, 0, 0, 0))
        entry.compress_type = zipfile.ZIP_DEFLATED
        archive.writestr(entry, file.read_bytes())
