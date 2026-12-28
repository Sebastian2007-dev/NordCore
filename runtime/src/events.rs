//! Alle Ereignisse, auf die ein Skript mit `on` warten kann, und wie Skyrim sie meldet.
//!
//! Quellen, Empfänger und Felder sind am Programmcode von SkyrimSE.exe 1.7.104 abgelesen: an der Stelle, an der Skyrims
//! eigene Papyrus-VM sich für dieselben Ereignisse anmeldet, und dort, wo sie die Felder an Papyrus weitergibt.

use crate::mods::Value;
use std::ffi::{CStr, c_char};

pub type Fields = Vec<(&'static str, Value)>;

pub struct Event {
    pub name: &'static str,
    /// Abstand der Quelle in Skyrims Sammlung aller Ereignisse.
    pub source: usize,
    /// Abstand des Empfängers in Skyrims eigener VM. An ihm erkennt NordCore, dass es die richtige Quelle ist.
    pub receiver: usize,
    /// None, wenn diese Meldung nicht zählt.
    pub read: unsafe fn(Raw) -> Option<Fields>,
}

/// Ein Ereignis im Speicher des Spiels.
#[derive(Clone, Copy)]
pub struct Raw(pub *const u8);

impl Raw {
    unsafe fn get<T: Copy>(self, offset: usize) -> T {
        unsafe { self.0.add(offset).cast::<T>().read_unaligned() }
    }

    /// Eine FormID.
    unsafe fn id(self, offset: usize) -> Value {
        match unsafe { self.get::<u32>(offset) } {
            0 => Value::None,
            id => Value::Form(id),
        }
    }

    /// Ein Zeiger auf eine Form.
    unsafe fn form(self, offset: usize) -> Value {
        match unsafe { self.get::<*const u8>(offset) } {
            form if form.is_null() => Value::None,
            form => unsafe { Raw(form).id(0x14) },
        }
    }

    unsafe fn flag(self, offset: usize) -> Value {
        Value::Bool(unsafe { self.get::<u8>(offset) } != 0)
    }

    unsafe fn text(self, offset: usize) -> Value {
        match unsafe { self.get::<*const c_char>(offset) } {
            text if text.is_null() => Value::Text(String::new()),
            text => Value::Text(unsafe { CStr::from_ptr(text) }.to_string_lossy().into_owned()),
        }
    }
}

macro_rules! event {
    ($name:literal, $source:literal, $receiver:literal, |$raw:ident| $read:expr) => {
        Event { name: $name, source: $source, receiver: $receiver, read: { unsafe fn read($raw: Raw) -> Option<Fields> { unsafe { $read } } read } }
    };
}

pub static EVENTS: [Event; 18] = [
    // Kommt zweimal: beim Sterben und danach. Gemeldet wird nur das zweite.
    event!("death", 0x370, 0x50, |e| (e.get::<u8>(0x10) != 0).then(|| vec![("victim", e.form(0)), ("killer", e.form(8))])),
    event!("item", 0x318, 0x48, |e| Some(vec![("from", e.id(0)), ("to", e.id(4)), ("item", e.id(8)), ("count", Value::Int(e.get(0xC)))])),
    event!("equip", 0x478, 0x68, |e| Some(vec![("actor", e.form(0)), ("item", e.id(8)), ("equipped", e.flag(0x12))])),
    event!("activate", 0x058, 0x10, |e| Some(vec![("target", e.form(0)), ("actor", e.form(8))])),
    event!("hit", 0x5D8, 0x88, |e| {
        let flags: u8 = e.get(0x18);
        let flag = |bit: u8| Value::Bool(flags & bit != 0);
        Some(vec![("target", e.form(0)), ("attacker", e.form(8)), ("source", e.id(0x10)), ("projectile", e.id(0x14)),
            ("power", flag(1)), ("sneak", flag(2)), ("bash", flag(4)), ("blocked", flag(8))])
    }),
    event!("spell", 0xE18, 0x138, |e| Some(vec![("actor", e.form(0)), ("spell", e.id(8))])),
    event!("effect", 0x738, 0xA8, |e| Some(vec![("target", e.form(0)), ("caster", e.form(8)), ("effect", e.id(0x10))])),
    event!("shot", 0xE70, 0x190, |e| Some(vec![("weapon", e.id(0)), ("ammo", e.id(4)), ("power", Value::Float(e.get(8)))])),
    event!("combat", 0x2C0, 0x40, |e| {
        let state = match e.get::<u32>(0x10) { 0 => "end", 1 => "start", _ => "search" };
        Some(vec![("actor", e.form(0)), ("target", e.form(8)), ("state", Value::Text(state.into()))])
    }),
    event!("bleedout", 0x420, 0x60, |e| Some(vec![("actor", e.form(0))])),
    event!("location", 0x108, 0x20, |e| Some(vec![("actor", e.form(0)), ("from", e.form(8)), ("to", e.form(0x10))])),
    event!("open", 0x8F0, 0xD0, |e| Some(vec![("target", e.form(0)), ("actor", e.form(8)), ("opened", e.flag(0x10))])),
    event!("furniture", 0x528, 0x78, |e| Some(vec![("actor", e.form(0)), ("furniture", e.form(8)), ("entered", Value::Bool(e.get::<u32>(0x10) == 0))])),
    // Skyrim rechnet hier in Tagen.
    event!("sleep", 0xD68, 0x128, |e| Some(vec![("hours", Value::Float((e.get::<f32>(4) - e.get::<f32>(0)) * 24.0))])),
    event!("wake", 0xDC0, 0x130, |e| Some(vec![("interrupted", e.flag(0))])),
    event!("travel", 0x1238, 0x198, |e| Some(vec![("hours", Value::Float(e.get(0)))])),
    event!("quest", 0xA50, 0xF0, |e| Some(vec![("quest", e.id(8)), ("stage", Value::Int(e.get::<u16>(0xC).into()))])),
    event!("stat", 0xF20, 0x148, |e| Some(vec![("name", e.text(0)), ("value", Value::Int(e.get(8)))])),
];

pub fn names() -> impl Iterator<Item = &'static str> {
    EVENTS.iter().map(|event| event.name)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn read(name: &str, bytes: &[u8]) -> Option<Fields> {
        let event = EVENTS.iter().find(|event| event.name == name).unwrap();
        unsafe { (event.read)(Raw(bytes.as_ptr())) }
    }

    #[test]
    fn fields_come_from_the_right_places() {
        let mut form = [0u8; 0x20];
        form[0x14] = 0x14;
        let form = (form.as_ptr() as u64).to_le_bytes();
        let join = |parts: &[&[u8]]| parts.concat();
        let int = |number: u32| number.to_le_bytes();
        let player = Value::Form(0x14);

        let hit = join(&[&form, &[0; 8], &int(0x12EB7), &int(0), &[0b1001, 0, 0, 0]]);
        assert_eq!(vec![("target", player.clone()), ("attacker", Value::None), ("source", Value::Form(0x12EB7)), ("projectile", Value::None),
            ("power", Value::Bool(true)), ("sneak", Value::Bool(false)), ("bash", Value::Bool(false)), ("blocked", Value::Bool(true))], read("hit", &hit).unwrap());
        assert_eq!(None, read("death", &join(&[&form, &form, &[0; 8]])));
        assert_eq!(vec![("victim", player.clone()), ("killer", player.clone())], read("death", &join(&[&form, &form, &[1; 8]])).unwrap());
        for (state, name) in [(0, "end"), (1, "start"), (2, "search")] {
            assert_eq!(Value::Text(name.into()), read("combat", &join(&[&form, &[0; 8], &int(state)])).unwrap()[2].1);
        }
        assert_eq!(vec![("actor", player.clone()), ("from", Value::None), ("to", player)], read("location", &join(&[&form, &[0; 8], &form])).unwrap());
        assert_eq!(vec![("hours", Value::Float(12.0))], read("sleep", &join(&[&1.0f32.to_le_bytes(), &1.5f32.to_le_bytes()])).unwrap());
        assert_eq!(vec![("quest", Value::Form(5)), ("stage", Value::Int(300))], read("quest", &join(&[&[0; 8], &int(5), &300u16.to_le_bytes(), &[0; 2]])).unwrap());
        let text = (c"Level Increases".as_ptr() as u64).to_le_bytes();
        assert_eq!(vec![("name", Value::Text("Level Increases".into())), ("value", Value::Int(7))], read("stat", &join(&[&text, &int(7)])).unwrap());
    }

    #[test]
    fn every_event_has_its_own_name_and_source() {
        for (index, event) in EVENTS.iter().enumerate() {
            assert!(EVENTS[..index].iter().all(|other| other.name != event.name && other.source != event.source && other.receiver != event.receiver));
        }
        assert!(EVENTS.len() <= 32, "WANTED in plugin.rs hat 32 Bits");
    }
}
