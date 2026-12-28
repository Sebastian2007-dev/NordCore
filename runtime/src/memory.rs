//! Was sich Skripte in `saved` merken. SKSE legt es neben dem Spielstand ab, jeder Spielstand hat also sein eigenes.

use mlua::{Lua, Table, Value as LuaValue};
use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;

const MAX_DEPTH: usize = 16;
const MAX_VALUES: usize = 20_000;
const MAX_TEXT: usize = 1024 * 1024;

/// Die Werte aller Mods nach ihrer Kennung, auch von Mods, die gerade ausgeschaltet sind.
pub type Memory = BTreeMap<String, Saved>;

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
pub enum Saved {
    #[serde(rename = "b")]
    Bool(bool),
    #[serde(rename = "i")]
    Int(i64),
    #[serde(rename = "n")]
    Number(f64),
    #[serde(rename = "s")]
    Text(String),
    #[serde(rename = "f")]
    Form(u32),
    #[serde(rename = "t")]
    Table(Vec<(Saved, Saved)>),
}

/// Wandelt den Inhalt einer Lua-Tabelle um. Der Fehlertext nennt die Stelle, die sich nicht merken lässt.
/// `place` ist der Name, unter dem das Skript die Tabelle kennt.
pub fn read(table: &Table, place: &str, is_form: &dyn Fn(&Table) -> bool) -> Result<Saved, String> {
    Reader { is_form, values: 0, text: 0 }.table(table, place, 0)
}

struct Reader<'a> {
    is_form: &'a dyn Fn(&Table) -> bool,
    values: usize,
    text: usize,
}

impl Reader<'_> {
    fn table(&mut self, table: &Table, place: &str, depth: usize) -> Result<Saved, String> {
        if depth == MAX_DEPTH {
            return Err(format!("{} ist zu tief verschachtelt oder enthält sich selbst.", shorten(place)));
        }
        let mut entries = Vec::new();
        for pair in table.pairs::<LuaValue, LuaValue>() {
            let (key, value) = pair.map_err(|error| error.to_string())?;
            let inner = match &key {
                LuaValue::String(name) => format!("{place}.{}", name.to_string_lossy()),
                LuaValue::Integer(number) => format!("{place}[{number}]"),
                _ => format!("{place}[…]"),
            };
            let key = match key {
                LuaValue::Table(table) if !(self.is_form)(&table) => return Err(format!("In {} ist eine Tabelle der Schlüssel, das lässt sich nicht merken.", shorten(place))),
                key => self.value(key, &inner, depth)?,
            };
            entries.push((key, self.value(value, &inner, depth)?));
        }
        // Die Reihenfolge von Lua wechselt. Geordnet entsteht aus denselben Werten immer dasselbe.
        entries.sort_by(|(left, _), (right, _)| left.order(right));
        Ok(Saved::Table(entries))
    }

    fn value(&mut self, value: LuaValue, place: &str, depth: usize) -> Result<Saved, String> {
        self.values += 1;
        let saved = match value {
            LuaValue::Boolean(flag) => Saved::Bool(flag),
            LuaValue::Integer(number) => Saved::Int(number),
            LuaValue::Number(number) if number.is_finite() => Saved::Number(number),
            LuaValue::Number(_) => return Err(format!("{} ist keine gültige Zahl, oft nach einer Teilung durch 0.", shorten(place))),
            LuaValue::String(text) => {
                self.text += text.as_bytes().len();
                Saved::Text(text.to_str().map_err(|_| format!("{} ist kein gültiger Text.", shorten(place)))?.to_string())
            }
            LuaValue::Table(table) if (self.is_form)(&table) => Saved::Form(table.raw_get("id").map_err(|error| error.to_string())?),
            LuaValue::Table(table) => self.table(&table, place, depth + 1)?,
            other => return Err(format!("{} lässt sich nicht merken, erlaubt sind Zahlen, Texte, true/false, Formen und Tabellen. Gefunden: {}.", shorten(place), other.type_name())),
        };
        if self.values > MAX_VALUES || self.text > MAX_TEXT {
            return Err("In saved steht zu viel. Räume alte Einträge auf.".into());
        }
        Ok(saved)
    }
}

fn shorten(place: &str) -> String {
    if place.chars().count() <= 60 { place.into() } else { format!("{}…", place.chars().take(60).collect::<String>()) }
}

impl Saved {
    pub fn to_lua(&self, lua: &Lua, form: &dyn Fn(u32) -> mlua::Result<LuaValue>) -> mlua::Result<LuaValue> {
        Ok(match self {
            Saved::Bool(flag) => LuaValue::Boolean(*flag),
            Saved::Int(number) => LuaValue::Integer(*number),
            Saved::Number(number) => LuaValue::Number(*number),
            Saved::Text(text) => LuaValue::String(lua.create_string(text)?),
            Saved::Form(id) => form(*id)?,
            Saved::Table(entries) => {
                let table = lua.create_table()?;
                for (key, value) in entries {
                    table.raw_set(key.to_lua(lua, form)?, value.to_lua(lua, form)?)?;
                }
                LuaValue::Table(table)
            }
        })
    }

    /// Passt FormIDs an eine geänderte Ladereihenfolge an. Was es nicht mehr gibt, fällt weg. Listen rücken dann auf.
    pub fn resolve(self, find: &dyn Fn(u32) -> Option<u32>) -> Option<Saved> {
        Some(match self {
            Saved::Form(id) => Saved::Form(find(id)?),
            Saved::Table(entries) => {
                let (before, list) = (entries.len(), entries.iter().enumerate().all(|(index, (key, _))| *key == Saved::Int(index as i64 + 1)));
                let mut entries: Vec<_> = entries.into_iter().filter_map(|(key, value)| Some((key.resolve(find)?, value.resolve(find)?))).collect();
                if list && entries.len() < before {
                    for (index, entry) in entries.iter_mut().enumerate() {
                        entry.0 = Saved::Int(index as i64 + 1);
                    }
                }
                Saved::Table(entries)
            }
            other => other,
        })
    }

    fn order(&self, other: &Self) -> std::cmp::Ordering {
        let rank = |value: &Self| match value {
            Saved::Int(_) => 0,
            Saved::Number(_) => 1,
            Saved::Text(_) => 2,
            Saved::Bool(_) => 3,
            Saved::Form(_) => 4,
            Saved::Table(_) => 5,
        };
        match (self, other) {
            (Saved::Int(left), Saved::Int(right)) => left.cmp(right),
            (Saved::Number(left), Saved::Number(right)) => left.total_cmp(right),
            (Saved::Text(left), Saved::Text(right)) => left.cmp(right),
            (Saved::Bool(left), Saved::Bool(right)) => left.cmp(right),
            (Saved::Form(left), Saved::Form(right)) => left.cmp(right),
            _ => rank(self).cmp(&rank(other)),
        }
    }
}
