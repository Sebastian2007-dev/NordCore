//! Was sich Skripte merken, liegt in `<Spielstand>.nordcore` neben dem Spielstand. So passt es immer zum geladenen Stand,
//! mit und ohne SKSE. Die erste Zeile nennt die Plugins, für die die FormIDs darin gelten, danach folgen die Werte.

use crate::memory::Memory;
use serde::{Deserialize, Serialize};
use std::ffi::{CStr, c_char};
use std::io::{ErrorKind, Write};
use std::path::{Path, PathBuf};

const FORMAT: u32 = 1;
const MAX_FILE: u64 = 64 * 1024 * 1024;
const LIGHT: u32 = 0xFE;

/// Alle geladenen Plugins mit dem Anfang ihrer FormIDs: 0x05 oder bei leichten Plugins 0xFE003.
#[derive(Clone, Debug, Default, PartialEq, Serialize, Deserialize)]
pub struct Plugins(Vec<(u32, String)>);

#[derive(Serialize, Deserialize)]
struct Head {
    nordcore: u32,
    plugins: Plugins,
}

impl Plugins {
    /// Liest die Liste aus Skyrims TESDataHandler (GameData.h aus SKSE 2.3.1).
    ///
    /// # Safety
    /// `handler` muss Skyrims Datenverwaltung sein, nachdem alle Plugins geladen sind.
    pub unsafe fn read(handler: *const u8) -> Self {
        let mut result = Vec::new();
        if handler.is_null() {
            return Self(result);
        }
        for (list, most) in [(0xD70, 0xFF), (0xD88, 0x1000)] {
            unsafe {
                let files = *handler.add(list).cast::<*const *const u8>();
                let count = *handler.add(list + 0x10).cast::<u32>() as usize;
                for index in 0..if files.is_null() { 0 } else { count.min(most) } {
                    let file = *files.add(index);
                    if !file.is_null() {
                        let start = if most == 0xFF { u32::from(*file.add(0x478)) } else { LIGHT << 12 | u32::from(*file.add(0x47A).cast::<u16>()) };
                        result.push((start, CStr::from_ptr(file.add(0x58).cast::<c_char>()).to_string_lossy().into_owned()));
                    }
                }
            }
        }
        Self(result)
    }

    /// Rechnet eine FormID von einer Ladereihenfolge in eine andere um. None, wenn es das Plugin nicht mehr gibt.
    fn convert(&self, id: u32, now: &Self) -> Option<u32> {
        // Was erst im Spiel entstanden ist, gehört zu keinem Plugin und behält seine Nummer.
        if id >> 24 == 0xFF {
            return Some(id);
        }
        let start = if id >> 24 == LIGHT { id >> 12 } else { id >> 24 };
        let name = &self.0.iter().find(|entry| entry.0 == start)?.1;
        let start = now.0.iter().find(|entry| entry.1.eq_ignore_ascii_case(name))?.0;
        let own = if id >> 24 == LIGHT { id & 0xFFF } else { id & 0x00FF_FFFF };
        // Ein leichtes Plugin hat nur Platz für 4096 Nummern. Ist ein Plugin erst später leicht geworden, passen nicht mehr alle.
        if start > 0xFF { (own <= 0xFFF).then_some(start << 12 | own) } else { Some(start << 24 | own) }
    }
}

/// Die Datei zu einem Spielstand. None, wenn der Name keiner ist, aus dem sich sicher eine Datei bilden lässt.
pub fn file_of(folder: &Path, save: &str) -> Option<PathBuf> {
    let plain = save.len().checked_sub(4).filter(|&at| save.is_char_boundary(at) && save[at..].eq_ignore_ascii_case(".ess")).map_or(save, |at| &save[..at]);
    (!plain.trim().is_empty() && !plain.contains(['/', '\\', ':'])).then(|| folder.join(format!("{plain}.nordcore")))
}

/// Ohne Werte bleibt auch keine Datei, etwa von einem überschriebenen Schnellspeicherstand.
pub fn write(file: &Path, plugins: &Plugins, memory: &[u8]) -> std::io::Result<()> {
    if memory.is_empty() {
        return remove(file);
    }
    // Erst daneben schreiben: Stürzt das Spiel dabei ab, bleibt die bisherige Datei ganz.
    let part = file.with_extension("nordcore-neu");
    let mut output = std::fs::File::create(&part)?;
    serde_json::to_writer(&mut output, &Head { nordcore: FORMAT, plugins: plugins.clone() })?;
    output.write_all(b"\n")?;
    output.write_all(memory)?;
    drop(output);
    std::fs::rename(part, file)
}

pub fn remove(file: &Path) -> std::io::Result<()> {
    match std::fs::remove_file(file) {
        Err(error) if error.kind() != ErrorKind::NotFound => Err(error),
        _ => Ok(()),
    }
}

/// Liefert die Werte mit FormIDs, die in der jetzigen Ladereihenfolge gelten. Leer, wenn es keine Datei gibt.
pub fn read(file: &Path, now: &Plugins) -> std::io::Result<Memory> {
    let bytes = match std::fs::metadata(file) {
        Ok(info) if info.len() <= MAX_FILE => std::fs::read(file)?,
        Ok(_) => return Err(ErrorKind::InvalidData.into()),
        Err(error) if error.kind() == ErrorKind::NotFound => return Ok(Memory::new()),
        Err(error) => return Err(error),
    };
    let end = bytes.iter().position(|&byte| byte == b'\n').ok_or(ErrorKind::InvalidData)?;
    let head: Head = serde_json::from_slice(&bytes[..end])?;
    if head.nordcore != FORMAT {
        return Err(ErrorKind::InvalidData.into());
    }
    let memory: Memory = serde_json::from_slice(&bytes[end + 1..])?;
    Ok(memory.into_iter().filter_map(|(id, saved)| Some((id, saved.resolve(&|id| head.plugins.convert(id, now))?))).collect())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::memory::Saved;

    fn plugins(list: &[(u32, &str)]) -> Plugins {
        Plugins(list.iter().map(|&(start, name)| (start, name.into())).collect())
    }

    #[test]
    fn form_ids_follow_their_plugin() {
        let old = plugins(&[(0, "Skyrim.esm"), (5, "A.esp"), (6, "B.esp"), (0xFE003, "C.esl"), (7, "D.esp")]);
        let now = plugins(&[(0, "Skyrim.esm"), (5, "b.ESP"), (6, "A.esp"), (0xFE001, "C.esl"), (0xFE002, "D.esp")]);
        for (id, expected) in [(0x14, Some(0x14)), (0x0500_0800, Some(0x0600_0800)), (0x06AB_CDEF, Some(0x05AB_CDEF)), (0xFE00_3801, Some(0xFE00_1801)),
            (0xFF00_0123, Some(0xFF00_0123)), (0x0700_0800, Some(0xFE00_2800)), (0x0700_1800, None), (0x0900_0800, None)] {
            assert_eq!(expected, old.convert(id, &now), "{id:08X}");
        }
        assert_eq!(Some(0x0700_0800), now.convert(0xFE00_2800, &old));
        assert_eq!(None, old.convert(0x0500_0800, &Plugins::default()));
    }

    #[test]
    fn plugins_are_read_from_the_game() {
        let file = |name: &[u8], full: u8, light: u16| {
            let mut file = vec![0u8; 0x480];
            file[0x58..0x58 + name.len()].copy_from_slice(name);
            file[0x478] = full;
            file[0x47A..0x47C].copy_from_slice(&light.to_le_bytes());
            file
        };
        let files = [file(b"Skyrim.esm", 0, 0), file(b"A.esp", 1, 0), file(b"L.esl", 0xFE, 2)];
        let (full, light) = ([files[0].as_ptr(), files[1].as_ptr()], [files[2].as_ptr()]);
        let mut handler = vec![0u8; 0xDC0];
        for (at, list, count) in [(0xD70, full.as_ptr() as usize, 2u32), (0xD88, light.as_ptr() as usize, 1)] {
            handler[at..at + 8].copy_from_slice(&list.to_le_bytes());
            handler[at + 0x10..at + 0x14].copy_from_slice(&count.to_le_bytes());
        }
        assert_eq!(plugins(&[(0, "Skyrim.esm"), (1, "A.esp"), (0xFE002, "L.esl")]), unsafe { Plugins::read(handler.as_ptr()) });
        assert_eq!(Plugins::default(), unsafe { Plugins::read(std::ptr::null()) });
    }

    #[test]
    fn files_are_written_whole_or_not_at_all() {
        let folder = std::env::temp_dir().join(format!("nordcore-saves-{}", std::process::id()));
        std::fs::create_dir_all(&folder).unwrap();
        let file = file_of(&folder, "Save1_ABC.ess").unwrap();
        assert_eq!(folder.join("Save1_ABC.nordcore"), file);
        assert_eq!(Some(folder.join("Schnell é.nordcore")), file_of(&folder, "Schnell é"));
        for bad in ["", ".ess", "a/b", "..\\b", "C:x"] {
            assert_eq!(None, file_of(&folder, bad), "{bad}");
        }

        let old = plugins(&[(5, "A.esp")]);
        assert!(read(&file, &old).unwrap().is_empty());
        let memory = Memory::from([("m".to_string(), Saved::Table(vec![(Saved::Text("x".into()), Saved::Form(0x0500_0800))]))]);
        write(&file, &old, &serde_json::to_vec(&memory).unwrap()).unwrap();
        assert_eq!(memory, read(&file, &old).unwrap());
        let moved = read(&file, &plugins(&[(9, "A.esp")])).unwrap();
        assert_eq!(Saved::Table(vec![(Saved::Text("x".into()), Saved::Form(0x0900_0800))]), moved["m"]);
        assert_eq!(1, std::fs::read_dir(&folder).unwrap().count());

        std::fs::write(&file, "kaputt").unwrap();
        assert!(read(&file, &old).is_err());
        write(&file, &old, &[]).unwrap();
        assert!(!file.exists());
        std::fs::remove_dir_all(&folder).unwrap();
    }
}
