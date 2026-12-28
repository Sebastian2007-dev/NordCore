//! Protokoll und Stand für die NordCore-Anwendung, im selben Ordner wie skse64.log.

use crate::mods::ModStatus;
use serde::Serialize;
use std::cell::{Cell, RefCell};
use std::fs::File;
use std::io::Write;
use std::path::{Path, PathBuf};

const MAX_LINES: u32 = 5000;

#[derive(Serialize)]
struct State<'a> {
    version: &'a str,
    problem: Option<&'a str>,
    mods: &'a [ModStatus],
}

pub struct Report {
    folder: PathBuf,
    file: RefCell<Option<File>>,
    lines: Cell<u32>,
}

impl Report {
    pub fn create(folder: &Path) -> Self {
        let _ = std::fs::create_dir_all(folder);
        Self { folder: folder.into(), file: RefCell::new(File::create(folder.join("NordCore.log")).ok()), lines: Cell::new(0) }
    }

    /// Ohne Protokoll läuft das Spiel trotzdem weiter.
    pub fn log(&self, line: &str) {
        let count = self.lines.get();
        self.lines.set(count.saturating_add(1));
        if let Some(file) = self.file.borrow_mut().as_mut().filter(|_| count <= MAX_LINES) {
            let _ = writeln!(file, "{}", if count == MAX_LINES { "Weitere Zeilen entfallen." } else { line });
        }
    }

    pub fn save(&self, problem: Option<&str>, mods: &[ModStatus]) {
        let state = State { version: env!("CARGO_PKG_VERSION"), problem, mods };
        let text = serde_json::to_string_pretty(&state).unwrap_or_default();
        // Erst vollständig schreiben, dann ersetzen: Das Spiel kann jederzeit enden.
        let next = self.folder.join("NordCore.json.new");
        if let Err(error) = std::fs::write(&next, text).and_then(|()| std::fs::rename(&next, self.folder.join("NordCore.json"))) {
            self.log(&format!("Stand nicht gespeichert: {error}"));
        }
    }
}
