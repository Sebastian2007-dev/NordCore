//! Findet Formen über ihren Namen aus dem Creation Kit, etwa `IronSword`. Skyrim selbst vergisst die meisten dieser Namen beim
//! Laden, sie stehen aber in den Plugins. NordCore liest sie dort, wenn ein Skript zum ersten Mal danach fragt.

use miniz_oxide::inflate::decompress_to_vec_zlib_with_limit;
use std::collections::HashMap;
use std::fs::File;
use std::io::{BufReader, Read};
use std::path::{Path, PathBuf};
use std::sync::Arc;

/// Skyrims eigene Plugins. Sie sind immer aktiv und immer in dieser Reihenfolge, ihre FormIDs stehen deshalb fest.
const GAME_PLUGINS: [&str; 5] = ["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"];
/// Orte, Welten und Gespräche: In Skyrim selbst sind das sehr viele Einträge, die kaum jemand beim Namen nennt.
const SKIPPED: [&[u8; 4]; 3] = [b"CELL", b"WRLD", b"DIAL"];
const COMPRESSED: u32 = 0x0004_0000;
const LONGEST_NAME: usize = 256;
const MOST_MATCHES: usize = 60;

#[derive(Clone, Debug, PartialEq)]
pub enum Found {
    /// Die FormID gilt so, wie sie ist. Mit Plugin ist es die Nummer innerhalb dieses Plugins.
    Form(u32, Option<String>),
    NoPlugin,
    Unknown(String),
}

/// Kleingeschriebener Name, Name und Nummer im Plugin, nach dem ersten sortiert.
type Index = Vec<(Box<str>, Box<str>, u32)>;

pub struct Names {
    data: PathBuf,
    known: HashMap<String, Option<Arc<Index>>>,
}

impl Names {
    pub fn new(data: PathBuf) -> Self {
        Self { data, known: HashMap::new() }
    }

    /// Antwortet nur, wenn dafür keine Datei gelesen werden muss.
    pub fn find_known(&self, name: &str, plugin: Option<&str>) -> Option<Found> {
        search(name, plugin, |file| self.known.get(&file.to_lowercase()).cloned())
    }

    pub fn find(&mut self, name: &str, plugin: Option<&str>) -> Found {
        search(name, plugin, |file| {
            Some(self.known.entry(file.to_lowercase()).or_insert_with(|| {
                // Ein Skript nennt nur den Dateinamen, nie einen Weg zu anderen Ordnern.
                let plain = !file.contains(['/', '\\', ':']);
                let is_game = GAME_PLUGINS.iter().any(|own| own.eq_ignore_ascii_case(file));
                plain.then(|| read_plugin(&self.data.join(file), is_game).ok()).flatten().map(Arc::new)
            }).clone())
        }).unwrap_or(Found::NoPlugin)
    }
}

/// `load` liefert None, solange ein Plugin noch nicht gelesen ist, und Some(None), wenn es fehlt.
fn search(name: &str, plugin: Option<&str>, mut load: impl FnMut(&str) -> Option<Option<Arc<Index>>>) -> Option<Found> {
    let lower = name.to_lowercase();
    let files = plugin.map_or_else(|| GAME_PLUGINS.to_vec(), |plugin| vec![plugin]);
    let mut indexes = Vec::new();
    for file in files {
        let Some(index) = load(file)? else { continue };
        if let Ok(at) = index.binary_search_by(|entry| (*entry.0).cmp(&lower)) {
            let id = index[at].2;
            return Some(match GAME_PLUGINS.iter().position(|own| own.eq_ignore_ascii_case(file)) {
                Some(place) => Found::Form((place as u32) << 24 | id, None),
                None => Found::Form(id, Some(file.into())),
            });
        }
        indexes.push(index);
    }
    if indexes.is_empty() {
        return Some(Found::NoPlugin);
    }
    let place = plugin.unwrap_or("Skyrim");
    if lower.contains('*') {
        return Some(Found::Unknown(list(&lower.replace('*', ""), place, &indexes)));
    }
    let tip = suggest(&lower, &indexes).map_or_else(String::new, |other| format!(" Meintest du „{other}“?"));
    Some(Found::Unknown(format!("In {place} gibt es nichts mit dem Namen „{name}“.{tip}")))
}

/// Zum Nachschlagen beim Schreiben einer Mod: alle Namen, in denen dieser Text vorkommt.
fn list(part: &str, place: &str, indexes: &[Arc<Index>]) -> String {
    let mut matches: Vec<&str> = indexes.iter().flat_map(|index| index.iter()).filter(|entry| entry.0.contains(part)).map(|entry| &*entry.1).collect();
    if matches.is_empty() {
        return format!("In {place} enthält kein Name „{part}“.");
    }
    // Kurze Namen sind meist die gesuchten, lange gehören oft zu verzauberten Abwandlungen.
    matches.sort_by_key(|name| name.len());
    let rest = matches.len().saturating_sub(MOST_MATCHES);
    matches.truncate(MOST_MATCHES);
    let more = if rest > 0 { format!(" und {rest} weitere") } else { String::new() };
    format!("Namen mit „{part}“ in {place}: {}{more}.", matches.join(", "))
}

/// Der ähnlichste Name, wenn er wirklich nah dran ist.
fn suggest(name: &str, indexes: &[Arc<Index>]) -> Option<String> {
    let limit = (name.chars().count() / 4).clamp(1, 3);
    indexes.iter().flat_map(|index| index.iter()).filter(|entry| entry.0.len().abs_diff(name.len()) <= limit)
        .map(|entry| (distance(name, &entry.0), entry)).filter(|(distance, _)| *distance <= limit)
        .min_by_key(|(distance, _)| *distance).map(|(_, entry)| entry.1.to_string())
}

/// Wie viele Buchstaben man ändern, vertauschen, einfügen oder löschen muss.
fn distance(a: &str, b: &str) -> usize {
    let (a, b): (Vec<char>, Vec<char>) = (a.chars().collect(), b.chars().collect());
    let mut rows = [vec![0; b.len() + 1], (0..=b.len()).collect::<Vec<_>>(), vec![0; b.len() + 1]];
    for i in 1..=a.len() {
        rows[2][0] = i;
        for j in 1..=b.len() {
            let mut best = (rows[1][j - 1] + usize::from(a[i - 1] != b[j - 1])).min(rows[1][j] + 1).min(rows[2][j - 1] + 1);
            if i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1] {
                best = best.min(rows[0][j - 2] + 1);
            }
            rows[2][j] = best;
        }
        rows.rotate_left(1);
    }
    rows[1][b.len()]
}

fn number(bytes: &[u8], at: usize) -> u32 {
    u32::from_le_bytes([bytes[at], bytes[at + 1], bytes[at + 2], bytes[at + 3]])
}

/// Liest die Namen aller Einträge, die dieses Plugin selbst mitbringt. Änderungen an fremden Einträgen zählen nicht.
fn read_plugin(file: &Path, is_game: bool) -> std::io::Result<Index> {
    let mut input = BufReader::with_capacity(64 * 1024, File::open(file)?);
    let length = input.get_ref().metadata()?.len();
    let mut head = [0u8; 24];
    let mut own = None;
    let mut index = Index::new();
    let mut place = 0u64;
    while place + 24 <= length {
        input.read_exact(&mut head)?;
        place += 24;
        let size = u64::from(number(&head, 4));
        if &head[..4] == b"GRUP" {
            let skipped = is_game && number(&head, 12) == 0 && SKIPPED.iter().any(|kind| kind[..] == head[8..12]);
            if skipped {
                let rest = size.saturating_sub(24);
                input.seek_relative(rest as i64)?;
                place += rest;
            }
            continue;
        }
        if size > length - place {
            return Err(std::io::ErrorKind::UnexpectedEof.into());
        }
        place += size;
        let Some(own) = own else {
            // Der erste Eintrag beschreibt das Plugin. Die Zahl seiner Master ist zugleich seine eigene Nummer.
            if &head[..4] != b"TES4" {
                return Err(std::io::ErrorKind::InvalidData.into());
            }
            let mut data = vec![0; size as usize];
            input.read_exact(&mut data)?;
            own = Some(count_masters(&data));
            continue;
        };
        let id = number(&head, 12);
        if id >> 24 < own {
            input.seek_relative(size as i64)?;
            continue;
        }
        let compressed = number(&head, 8) & COMPRESSED != 0;
        // Der Name steht immer ganz vorn.
        let part = if compressed { size } else { size.min(6 + LONGEST_NAME as u64) } as usize;
        let mut data = vec![0; part];
        input.read_exact(&mut data)?;
        input.seek_relative((size - part as u64) as i64)?;
        if compressed {
            // Mehr als der Anfang ist nicht nötig. Ein kaputter Eintrag soll nicht alle anderen Namen kosten.
            data = decompress_to_vec_zlib_with_limit(data.get(4..).unwrap_or_default(), 6 + LONGEST_NAME).unwrap_or_else(|error| error.output);
        }
        if let Some(name) = editor_name(&data) {
            index.push((name.to_lowercase().into(), name.into(), id & 0x00FF_FFFF));
        }
    }
    index.sort();
    index.shrink_to_fit();
    Ok(index)
}

fn count_masters(data: &[u8]) -> u32 {
    let (mut at, mut count) = (0, 0);
    while at + 6 <= data.len() {
        count += u32::from(&data[at..at + 4] == b"MAST");
        at += 6 + usize::from(u16::from_le_bytes([data[at + 4], data[at + 5]]));
    }
    count
}

fn editor_name(data: &[u8]) -> Option<String> {
    let rest = data.strip_prefix(b"EDID")?;
    let length = usize::from(u16::from_le_bytes([*rest.first()?, *rest.get(1)?]));
    let text = rest.get(2..2 + length)?;
    let text = String::from_utf8_lossy(text.strip_suffix(&[0]).unwrap_or(text)).into_owned();
    (!text.is_empty()).then_some(text)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn record(kind: &[u8; 4], id: u32, name: &str, compressed: bool) -> Vec<u8> {
        let mut data = [b"EDID", &(name.len() as u16 + 1).to_le_bytes()[..], name.as_bytes(), &[0], b"DATA", &[4, 0, 1, 2, 3, 4]].concat();
        if compressed {
            // Länger als der Teil, den NordCore liest.
            data.extend([7; 5000]);
            data = [&(data.len() as u32).to_le_bytes()[..], &miniz_oxide::deflate::compress_to_vec_zlib(&data, 1)].concat();
        }
        let flags = if compressed { COMPRESSED } else { 0 };
        [&kind[..], &(data.len() as u32).to_le_bytes(), &flags.to_le_bytes(), &id.to_le_bytes(), &[0; 8], &data].concat()
    }

    fn group(kind: &[u8; 4], records: &[Vec<u8>]) -> Vec<u8> {
        let data = records.concat();
        [b"GRUP", &(data.len() as u32 + 24).to_le_bytes()[..], kind, &[0; 12], &data].concat()
    }

    fn plugin(masters: &[&str], groups: &[Vec<u8>]) -> Vec<u8> {
        let masters: Vec<u8> = masters.iter().flat_map(|name| [b"MAST", &(name.len() as u16 + 1).to_le_bytes()[..], name.as_bytes(), &[0]].concat()).collect();
        [b"TES4", &(masters.len() as u32).to_le_bytes()[..], &[0; 16], &masters, &groups.concat()].concat()
    }

    #[test]
    fn names_lead_to_forms() {
        let data = std::env::temp_dir().join(format!("nordcore-names-{}", std::process::id()));
        std::fs::create_dir_all(&data).unwrap();
        std::fs::write(data.join("Skyrim.esm"), plugin(&[], &[
            group(b"WEAP", &[record(b"WEAP", 0x12EB7, "IronSword", false), record(b"WEAP", 0x13989, "SteelSword", true)]),
            group(b"CELL", &[record(b"CELL", 0x99, "Hidden", false)]),
            group(b"MISC", &[record(b"MISC", 0xF, "Gold001", false)])])).unwrap();
        std::fs::write(data.join("Dawnguard.esm"), plugin(&["Skyrim.esm", "Update.esm"], &[
            group(b"WEAP", &[record(b"WEAP", 0x12EB7, "IronSwordChanged", false), record(b"WEAP", 0x0200_0800, "DLC1Axe", false)])])).unwrap();
        std::fs::write(data.join("Mod.esp"), plugin(&["Skyrim.esm"], &[group(b"SPEL", &[record(b"SPEL", 0x0100_0801, "Blitz", false)])])).unwrap();
        std::fs::write(data.join("Kaputt.esp"), "kein Plugin, aber lang genug").unwrap();

        let mut names = Names::new(data.clone());
        assert_eq!(None, names.find_known("IronSword", None));
        assert_eq!(Found::Form(0x12EB7, None), names.find("ironsword", None));
        assert_eq!(Found::Form(0x13989, None), names.find("SteelSword", Some("skyrim.esm")));
        assert_eq!(Found::Form(0x0200_0800, None), names.find("DLC1Axe", None));
        assert_eq!(Found::Form(0x801, Some("Mod.esp".into())), names.find("Blitz", Some("Mod.esp")));
        assert_eq!(Some(Found::Form(0xF, None)), names.find_known("Gold001", None));
        assert_eq!(Found::Unknown("In Skyrim gibt es nichts mit dem Namen „IronSwrod“. Meintest du „IronSword“?".into()), names.find("IronSwrod", None));
        for unknown in ["Hidden", "IronSwordChanged", "Zzz"] {
            assert!(matches!(names.find(unknown, None), Found::Unknown(text) if !text.contains("Meintest")), "{unknown}");
        }
        assert_eq!(Found::Unknown("Namen mit „sword“ in Skyrim: IronSword, SteelSword.".into()), names.find("*Sword*", None));
        assert_eq!(Found::Unknown("In Mod.esp enthält kein Name „sword“.".into()), names.find("*sword*", Some("Mod.esp")));
        for missing in ["Fehlt.esp", "Kaputt.esp", "../Mod.esp"] {
            assert_eq!(Found::NoPlugin, names.find("Blitz", Some(missing)));
        }
        std::fs::remove_dir_all(&data).unwrap();
    }

    /// Liest das installierte Spiel, falls NORDCORE_GAME auf seinen Ordner zeigt.
    #[test]
    fn installed_game_has_the_well_known_names() {
        let Some(game) = std::env::var_os("NORDCORE_GAME") else { return };
        let mut names = Names::new(Path::new(&game).join("Data"));
        let start = std::time::Instant::now();
        for (name, id) in [("IronSword", 0x12EB7), ("Gold001", 0xF), ("Lockpick", 0xA), ("Player", 0x7), ("WhiterunLocation", 0x18A56)] {
            assert_eq!(Found::Form(id, None), names.find(name, None), "{name}");
        }
        let first = start.elapsed();
        println!("{:?}", names.find("IronSwrod", None));
        println!("{:?}", names.find("*IronSword*", None));
        for (plugin, index) in &names.known {
            println!("{plugin}: {:?} Namen", index.as_ref().map(|index| index.len()));
        }
        println!("Skyrim.esm {first:?}, alles {:?}", start.elapsed());
    }
}
