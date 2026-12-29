//! Lädt Skript-Mods und führt sie aus. Kennt Skyrim nur über `Game` und lässt sich deshalb ohne Spiel testen.

use crate::effects::{self, Effect};
use crate::events;
use crate::keys;
use crate::memory::{self, Memory, Saved};
use crate::names::Found;
use crate::settings::{self, Settings};
use crate::shaders;
use mlua::{Function, HookTriggers, IntoLuaMulti, Lua, LuaOptions, MultiValue, StdLib, Table, Thread, ThreadStatus, Value as LuaValue, Variadic, VmState};
use serde::{Deserialize, Serialize};
use std::cell::{Cell, RefCell};
use std::collections::{BTreeMap, HashMap};
use std::path::{Path, PathBuf};
use std::rc::Rc;
use std::sync::Arc;
use std::time::{Duration, Instant};

/// Neueste Fassung des Formats, die dieser Spielteil versteht. Steht als "skmod" in der mod.json.
pub const FORMAT: u32 = 1;

/// Liegt neben den Ordnern der Mods und enthält, was der Spieler in NordCore an ihren Einstellungen geändert hat.
const SETTINGS_FILE: &str = "settings.json";
const ANIMATIONS_FILE: &str = "animations.json";
const WORLDS_FILE: &str = "worlds.json";
const MAX_FILE: u64 = 1024 * 1024;
const MAX_MEMORY: usize = 64 * 1024 * 1024;
const MAX_WAITING: usize = 1000;
/// Länger wartet eine Taste nicht auf die Antwort, ob gerade ein Menü offen ist.
const MAX_KEY_AGE: Duration = Duration::from_secs(1);
const MIN_INTERVAL: f64 = 0.1;
/// So viele Lua-Befehle darf ein Skript am Stück ausführen, das ist deutlich unter einer Sekunde.
const MAX_STEPS: u32 = 10_000_000;
const STEPS_PER_CHECK: u32 = 10_000;

/// Ein Wert, den Skript und Papyrus austauschen.
#[derive(Clone, Debug, PartialEq)]
pub enum Value {
    None,
    Bool(bool),
    Int(i32),
    Float(f32),
    Text(String),
    /// Gemerkt wird nur die FormID, nie eine Adresse, denn das Spiel kann das Objekt jederzeit entfernen.
    Form(u32),
}

/// Welche Art Wert eine Papyrus-Funktion an einer Stelle erwartet.
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Kind {
    Bool,
    Int,
    Float,
    Text,
    Object,
    Array,
}

impl Kind {
    pub fn name(self) -> &'static str {
        match self {
            Kind::Bool => "true oder false",
            Kind::Int => "ganze Zahl",
            Kind::Float => "Zahl",
            Kind::Text => "Text",
            Kind::Object => "Form",
            Kind::Array => "Liste",
        }
    }

    /// Papyrus unterscheidet 5 und 5.0 streng, Lua kaum. Wo nichts verloren geht, gleicht NordCore das aus.
    pub fn convert(self, value: Value) -> Option<Value> {
        match (self, value) {
            (Kind::Float, Value::Int(number)) => Some(Value::Float(number as f32)),
            (Kind::Int, Value::Float(number)) if number.fract() == 0.0 && number.abs() < 16_777_216.0 => Some(Value::Int(number as i32)),
            (Kind::Object | Kind::Array, Value::None) => Some(Value::None),
            (Kind::Bool, value @ Value::Bool(_)) | (Kind::Int, value @ Value::Int(_)) | (Kind::Float, value @ Value::Float(_))
            | (Kind::Text, value @ Value::Text(_)) | (Kind::Object, value @ Value::Form(_)) => Some(value),
            _ => None,
        }
    }
}

pub enum Target {
    Script(String),
    Form(u32),
}

pub trait Game {
    /// Ruft eine Papyrus-Funktion auf. Das Ergebnis kommt später über `Host::reply` mit dieser Nummer.
    fn call(&self, target: &Target, function: &str, args: Vec<Value>, reply: Option<u64>) -> Result<(), String>;
    /// Sucht eine Form über ihren Namen. None heißt: Die Antwort kommt später über `Host::found` mit dieser Nummer.
    fn find(&self, name: &str, plugin: Option<&str>, reply: u64) -> Option<Found>;
    fn log(&self, line: &str);
}

#[derive(Deserialize)]
struct Manifest {
    skmod: u32,
    name: String,
    #[serde(default)]
    version: String,
    #[serde(default)]
    settings: Settings,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct ModStatus {
    pub id: String,
    pub name: String,
    pub version: String,
    /// "ready", "running" oder "failed"
    pub state: &'static str,
    pub error: Option<String>,
}

struct Timer {
    due: Instant,
    every: Option<Duration>,
    run: Function,
}

/// Was ein Skript angemeldet hat und worauf es wartet.
#[derive(Default)]
struct Pending {
    handlers: Vec<(String, Function)>,
    keys: Vec<(u8, Function)>,
    timers: Vec<Timer>,
    sleeping: Vec<(Instant, Thread)>,
    replies: HashMap<u64, Thread>,
    /// Mit `send` verschickt, aber noch nicht zugestellt.
    sent: Vec<(String, Saved)>,
}

type Shared = Rc<RefCell<Pending>>;

struct Script {
    // Reihenfolge wichtig: `pending` hält Verweise in `lua`.
    pending: Shared,
    steps: Rc<Cell<u32>>,
    wrap: Function,
    form: Table,
    lua: Lua,
}

struct LoadedMod {
    status: ModStatus,
    folder: PathBuf,
    settings: Settings,
    /// Die Mod selbst ist nicht ausführbar, etwa wegen eines Tippfehlers.
    broken: bool,
    /// Seit dem letzten Blick auf `saved` ist etwas gelaufen.
    ran: bool,
    script: Option<Script>,
    effects: Vec<Arc<Effect>>,
}

pub struct Host {
    game: Rc<dyn Game>,
    mods: Vec<LoadedMod>,
    next_reply: Rc<Cell<u64>>,
    memory: Memory,
    /// Gedrückte Tasten, für die noch offen ist, ob gerade ein Menü offen ist.
    pressed: HashMap<u64, (u8, Instant)>,
}

impl Host {
    /// Liest alle Mods mit Skripten, Bildeffekten oder Shadern aus diesem Ordner und prüft ihre Schreibweise. Ausgeführt wird noch nichts.
    pub fn load(folder: &Path, game: Rc<dyn Game>) -> Self {
        let mut folders: Vec<_> = std::fs::read_dir(folder)
            .map(|entries| entries.flatten().map(|entry| entry.path()).filter(|path| path.join("main.lua").is_file() || effects::exist(path) || shaders::exist(path)).collect())
            .unwrap_or_default();
        folders.sort();
        let file = folder.join(SETTINGS_FILE);
        let changed: BTreeMap<String, Settings> = if file.is_file() {
            read(&file).and_then(|text| serde_json::from_str(&text).map_err(|error| error.to_string())).unwrap_or_else(|error| {
                game.log(&format!("{SETTINGS_FILE} ist nicht lesbar, es gelten die Standardwerte: {error}"));
                BTreeMap::new()
            })
        } else {
            BTreeMap::new()
        };
        let mods = folders.into_iter().map(|path| {
            let mut item = load_mod(path, &game);
            for name in settings::apply(&mut item.settings, changed.get(&item.status.id)) {
                game.log(&format!("{}: Der geänderte Wert für „{name}“ passt nicht mehr, es gilt der Standardwert.", item.status.id));
            }
            if !item.broken {
                match shaders::check(&item.folder).and_then(|()| effects::load(&item.folder, item.settings.iter())) {
                    Ok(effects) => item.effects = effects,
                    Err(error) => refuse(&mut item, &game, error),
                }
            }
            item
        }).collect();
        Self { game, mods, next_reply: Rc::new(Cell::new(1)), memory: Memory::new(), pressed: HashMap::new() }
    }

    pub fn status(&self) -> Vec<ModStatus> {
        self.mods.iter().map(|item| item.status.clone()).collect()
    }

    /// Alle Bildeffekte in der Reihenfolge, in der sie gezeichnet werden.
    pub fn effects(&self) -> Vec<Arc<Effect>> {
        self.mods.iter().flat_map(|item| item.effects.iter().cloned()).collect()
    }

    /// Setzt ein, was sich die Mods in diesem Spielstand gemerkt haben. Gilt ab dem nächsten `start`.
    pub fn restore(&mut self, memory: Memory) {
        self.memory = memory;
    }

    /// Was sich die Mods gemerkt haben. Eine angehaltene Mod behält ihren letzten Stand vor dem Fehler.
    /// None, wenn sich seit dem letzten Aufruf nichts geändert haben kann.
    pub fn memory(&mut self) -> Option<&Memory> {
        let mut changed = false;
        for item in &mut self.mods {
            if !std::mem::take(&mut item.ran) {
                continue;
            }
            let Some(script) = &item.script else { continue };
            let saved = match script.lua.globals().raw_get::<LuaValue>("saved") {
                Ok(LuaValue::Table(table)) => memory::read(&table, "saved", &|table| table.metatable().as_ref() == Some(&script.form)),
                _ => Err("saved muss eine Tabelle bleiben.".into()),
            };
            match saved {
                Ok(saved) if self.memory.get(&item.status.id) == Some(&saved) => {}
                Ok(saved) => {
                    self.memory.insert(item.status.id.clone(), saved);
                    changed = true;
                }
                Err(text) => fail(item, &self.game, &problem(&text)),
            }
        }
        changed.then_some(&self.memory)
    }

    /// Startet alle Skripte von vorn, sobald ein Spielstand geladen ist.
    pub fn start(&mut self) {
        self.stop();
        for item in self.mods.iter_mut().filter(|item| !item.broken) {
            item.status.state = "running";
            item.effects.iter().for_each(|effect| effect.reset(true));
            if !item.folder.join("main.lua").is_file() {
                continue;
            }
            let result = create_script(item, &self.game, &self.next_reply, &self.memory).and_then(|(script, main)| {
                let thread = script.lua.create_thread(main)?;
                item.script = Some(script);
                Ok(thread)
            });
            match result {
                Ok(thread) => resume(item, &self.game, thread, MultiValue::new()),
                Err(error) => fail(item, &self.game, &error),
            }
        }
    }

    /// Vergisst alles aus dem bisherigen Spielstand.
    pub fn stop(&mut self) {
        self.pressed.clear();
        for item in self.mods.iter_mut().filter(|item| !item.broken) {
            release(item);
            item.status.state = "ready";
            item.status.error = None;
        }
    }

    /// Wartet ein Skript auf dieses Ereignis? Sonst muss das Spiel es gar nicht erst melden.
    pub fn listens(&self, event: &str) -> bool {
        self.mods.iter().filter_map(|item| item.script.as_ref())
            .any(|script| script.pending.borrow().handlers.iter().any(|(name, _)| name == event))
    }

    /// Alle Tasten, auf die gerade ein Skript wartet.
    pub fn keys(&self) -> Vec<u8> {
        self.mods.iter().filter_map(|item| item.script.as_ref())
            .flat_map(|script| script.pending.borrow().keys.iter().map(|(key, _)| *key).collect::<Vec<_>>()).collect()
    }

    /// Eine Taste wurde gedrückt. In Menüs, der Konsole und beim Tippen gehört sie dem Spiel, deshalb wird zuerst danach gefragt.
    pub fn key(&mut self, key: u8, now: Instant) {
        if !self.keys().contains(&key) {
            return;
        }
        self.pressed.retain(|_, (_, since)| now.saturating_duration_since(*since) <= MAX_KEY_AGE);
        let id = self.next_reply.replace(self.next_reply.get() + 1);
        match self.game.call(&Target::Script("Utility".into()), "IsInMenuMode", Vec::new(), Some(id)) {
            Ok(()) => drop(self.pressed.insert(id, (key, now))),
            Err(error) => self.game.log(&format!("Taste nicht gemeldet: {error}")),
        }
    }

    fn run_key(&mut self, key: u8) {
        for item in &mut self.mods {
            let Some(script) = &item.script else { continue };
            let handlers: Vec<Function> = script.pending.borrow().keys.iter().filter(|(own, _)| *own == key).map(|(_, handler)| handler.clone()).collect();
            for handler in handlers {
                let Some(script) = &item.script else { break };
                match script.lua.create_thread(handler) {
                    Ok(thread) => resume(item, &self.game, thread, MultiValue::new()),
                    Err(error) => fail(item, &self.game, &error),
                }
            }
        }
    }

    pub fn event(&mut self, event: &str, fields: &[(&str, Value)]) {
        self.dispatch(event, |script| {
            let table = script.lua.create_table()?;
            for (name, value) in fields {
                table.set(*name, to_lua(script, value.clone())?)?;
            }
            Ok(LuaValue::Table(table))
        });
    }

    /// Ruft alle auf, die mit `on` darauf warten. Jeder bekommt eigene Daten und kann den anderen nichts verändern.
    fn dispatch(&mut self, event: &str, data: impl Fn(&Script) -> mlua::Result<LuaValue>) {
        for item in &mut self.mods {
            let Some(script) = &item.script else { continue };
            let handlers: Vec<Function> = script.pending.borrow().handlers.iter()
                .filter(|(name, _)| name == event).map(|(_, handler)| handler.clone()).collect();
            for handler in handlers {
                // Nach einem Fehler ist das Skript weg.
                let Some(script) = &item.script else { break };
                match data(script).and_then(|data| Ok((script.lua.create_thread(handler)?, data))) {
                    Ok((thread, data)) => resume(item, &self.game, thread, MultiValue::from_iter([data])),
                    Err(error) => fail(item, &self.game, &error),
                }
            }
        }
    }

    /// Stellt zu, was seit dem letzten Mal verschickt wurde. Antworten darauf kommen erst beim nächsten Mal an die Reihe, deshalb
    /// können zwei Mods, die sich gegenseitig antworten, das Spiel nicht anhalten.
    fn deliver(&mut self) {
        let sent: Vec<_> = self.mods.iter().filter_map(|item| item.script.as_ref())
            .flat_map(|script| std::mem::take(&mut script.pending.borrow_mut().sent)).collect();
        for (name, data) in sent {
            self.dispatch(&name, |script| data.to_lua(&script.lua, &|id| script.wrap.call(id)));
        }
    }

    /// Das Ergebnis einer Suche nach einem Namen.
    pub fn found(&mut self, id: u64, found: Found) {
        self.answer(id, |script| found_values(script.lua.clone(), found));
    }

    /// Das Ergebnis eines Papyrus-Aufrufs. Nummern aus einem früheren Spielstand sind nicht mehr bekannt.
    pub fn reply(&mut self, id: u64, value: Value) {
        if let Some((key, since)) = self.pressed.remove(&id) {
            if value == Value::Bool(false) && since.elapsed() <= MAX_KEY_AGE {
                self.run_key(key);
            }
            return;
        }
        self.answer(id, |script| Ok(MultiValue::from_iter([to_lua(script, value)?])));
    }

    fn answer(&mut self, id: u64, values: impl FnOnce(&Script) -> mlua::Result<MultiValue>) {
        for item in &mut self.mods {
            let Some(script) = &item.script else { continue };
            let Some(thread) = script.pending.borrow_mut().replies.remove(&id) else { continue };
            match values(script) {
                Ok(values) => resume(item, &self.game, thread, values),
                Err(error) => fail(item, &self.game, &error),
            }
            return;
        }
    }

    pub fn tick(&mut self, now: Instant) {
        self.deliver();
        for item in &mut self.mods {
            let Some(script) = &item.script else { continue };
            let mut due = Vec::new();
            {
                let pending = &mut *script.pending.borrow_mut();
                let mut index = 0;
                while index < pending.sleeping.len() {
                    if pending.sleeping[index].0 <= now {
                        due.push(Ok(pending.sleeping.remove(index).1));
                    } else {
                        index += 1;
                    }
                }
                pending.timers.retain_mut(|timer| {
                    if timer.due > now {
                        return true;
                    }
                    due.push(script.lua.create_thread(timer.run.clone()));
                    // Nach einer langen Pause nur einmal ausführen, nicht alles nachholen.
                    timer.every.is_some_and(|every| {
                        timer.due = now + every;
                        true
                    })
                });
            }
            for thread in due {
                match thread {
                    Ok(thread) => resume(item, &self.game, thread, MultiValue::new()),
                    Err(error) => fail(item, &self.game, &error),
                }
            }
        }
    }
}

/// Lässt ein Skript weiterlaufen, bis es fertig ist oder wieder auf etwas wartet.
fn resume(item: &mut LoadedMod, game: &Rc<dyn Game>, thread: Thread, values: MultiValue) {
    let Some(script) = &item.script else { return };
    script.steps.set(0);
    item.ran = true;
    let result = thread.resume::<(Option<String>, LuaValue)>(values).and_then(|(reason, value)| {
        if thread.status() != ThreadStatus::Resumable {
            return Ok(());
        }
        let pending = &mut *script.pending.borrow_mut();
        room(pending.replies.len() + pending.sleeping.len())?;
        match (reason.as_deref(), value) {
            (Some("reply"), LuaValue::Integer(id)) => drop(pending.replies.insert(id as u64, thread.clone())),
            (Some("wait"), value) => {
                let seconds = value.as_f64().unwrap_or_default();
                pending.sleeping.push((Instant::now() + Duration::from_secs_f64(seconds), thread.clone()));
            }
            _ => return Err(problem("Das Skript wartet auf etwas Unbekanntes.")),
        }
        Ok(())
    });
    if let Err(error) = result {
        fail(item, game, &error);
    }
}

/// Nach dem ersten Fehler bleibt die Mod bis zum nächsten Laden stehen, statt ihn ständig zu wiederholen.
fn fail(item: &mut LoadedMod, game: &Rc<dyn Game>, error: &mlua::Error) {
    release(item);
    let text = describe(error);
    game.log(&format!("{}: angehalten: {error}", item.status.id));
    item.status.state = "failed";
    item.status.error = Some(text);
}

// Funktionen in `pending` verweisen auf Lua und umgekehrt. Ohne das Leeren würde beides nie frei.
fn release(item: &mut LoadedMod) {
    item.effects.iter().for_each(|effect| effect.reset(false));
    if let Some(script) = item.script.take() {
        drop(script.pending.take());
    }
}

/// Die erste Zeile mit Datei und Zeilennummer, ohne den Aufrufweg.
fn describe(error: &mlua::Error) -> String {
    let error = match error {
        mlua::Error::CallbackError { cause, traceback } => {
            // Fehler aus unseren Funktionen kennen ihre Stelle nicht, der Aufrufweg schon.
            let place = traceback.lines().map(str::trim).find(|line| line.contains(".lua:") && !line.starts_with("prelude"))
                .and_then(|line| line.split(": in ").next());
            let text = describe(cause);
            return place.map_or(text.clone(), |place| format!("{place}: {text}"));
        }
        error => error.to_string(),
    };
    let text = error.lines().next().unwrap_or_default();
    text.trim_start_matches("runtime error: ").trim_start_matches("syntax error: ").to_string()
}

fn load_mod(folder: PathBuf, game: &Rc<dyn Game>) -> LoadedMod {
    let id = folder.file_name().unwrap_or_default().to_string_lossy().into_owned();
    let mut item = LoadedMod {
        status: ModStatus { name: id.clone(), id, version: String::new(), state: "ready", error: None },
        folder, settings: Settings::new(), broken: false, ran: false, script: None, effects: Vec::new(),
    };
    let checked = read(&item.folder.join("mod.json"))
        .and_then(|text| serde_json::from_str::<Manifest>(&text).map_err(|error| format!("mod.json ist fehlerhaft: {error}")))
        .and_then(|manifest| {
            item.status.name = manifest.name;
            item.status.version = manifest.version;
            item.settings = manifest.settings;
            if manifest.skmod == 0 || manifest.skmod > FORMAT {
                return Err("Die Mod braucht eine neuere Ausgabe von NordCore.".into());
            }
            let main = item.folder.join("main.lua");
            if main.is_file() { check_syntax(&main) } else { Ok(()) }
        });
    match checked {
        Ok(()) => game.log(&format!("{}: bereit", item.status.id)),
        Err(error) => refuse(&mut item, game, error),
    }
    item
}

fn refuse(item: &mut LoadedMod, game: &Rc<dyn Game>, error: String) {
    game.log(&format!("{}: {error}", item.status.id));
    item.broken = true;
    item.status.state = "failed";
    item.status.error = Some(error);
}

fn check_syntax(file: &Path) -> Result<(), String> {
    let text = read(file)?;
    Lua::new_with(StdLib::NONE, LuaOptions::default()).and_then(|lua| compile(&lua, &text, "main.lua").map(drop)).map_err(|error| describe(&error))
}

fn compile(lua: &Lua, text: &str, name: &str) -> mlua::Result<Function> {
    // Nur Text: Fertig übersetzter Lua-Code könnte das Spiel abstürzen lassen.
    lua.load(text).set_name(format!("@{name}")).set_mode(mlua::ChunkMode::Text).into_function()
}

pub fn read(file: &Path) -> Result<String, String> {
    let name = file.file_name().unwrap_or_default().to_string_lossy().into_owned();
    let size = std::fs::metadata(file).map_err(|_| format!("{name} fehlt."))?.len();
    if size > MAX_FILE {
        return Err(format!("{name} ist zu groß."));
    }
    let text = std::fs::read_to_string(file).map_err(|error| format!("{name} ist nicht lesbar: {error}. Speichere sie als UTF-8."))?;
    Ok(text.trim_start_matches('\u{feff}').to_string())
}

/// Ein Skript kann nur, was hier angemeldet ist: keine Dateien, kein Internet, keine anderen Programme.
fn create_script(item: &LoadedMod, game: &Rc<dyn Game>, next_reply: &Rc<Cell<u64>>, memory: &Memory) -> mlua::Result<(Script, Function)> {
    let lua = Lua::new_with(StdLib::TABLE | StdLib::STRING | StdLib::UTF8 | StdLib::MATH | StdLib::COROUTINE, LuaOptions::default())?;
    lua.set_memory_limit(MAX_MEMORY)?;
    let globals = lua.globals();
    let steps = Rc::new(Cell::new(0u32));
    let counter = steps.clone();
    lua.set_global_hook(HookTriggers::new().every_nth_instruction(STEPS_PER_CHECK), move |_, _| {
        counter.set(counter.get().saturating_add(STEPS_PER_CHECK));
        check_steps(&counter).map(|()| VmState::Continue)
    })?;

    let pending = Shared::default();
    let yielding: Function = globals.get::<Table>("coroutine")?.get("yield")?;
    // Eigene Coroutinen würden das Warten auf Papyrus abfangen. on, after und wait ersetzen sie.
    for name in ["coroutine", "load", "loadfile", "dofile", "collectgarbage", "require", "package"] {
        globals.raw_remove(name)?;
    }

    let (id, log) = (item.status.id.clone(), game.clone());
    globals.set("print", lua.create_function(move |lua, values: Variadic<LuaValue>| {
        let show: Function = lua.globals().get("tostring")?;
        let texts = values.into_iter().map(|value| show.call::<mlua::String>(value).map(|text| text.to_string_lossy())).collect::<mlua::Result<Vec<_>>>()?;
        log.log(&format!("{id}: {}", texts.join(" ")));
        Ok(())
    })?)?;
    globals.set("settings", settings_table(&lua, &item.settings)?)?;
    globals.set("effects", effects_table(&lua, &item.effects)?)?;

    let shared = pending.clone();
    globals.set("on", lua.create_function(move |_, (event, handler): (String, Function)| {
        let from_mod = event.split_once(':').is_some_and(|(id, name)| !id.is_empty() && !name.is_empty());
        if !from_mod && !events::names().any(|name| name == event) {
            return Err(problem(&format!("Das Ereignis „{event}“ gibt es nicht. Möglich sind: {}. Nachrichten anderer Mods heißen „kennung:name“.",
                events::names().collect::<Vec<_>>().join(", "))));
        }
        let handlers = &mut shared.borrow_mut().handlers;
        room(handlers.len())?;
        handlers.push((event, handler));
        Ok(())
    })?)?;
    let shared = pending.clone();
    globals.set("on_key", lua.create_function(move |_, (name, handler): (String, Function)| {
        let key = keys::find(&name).ok_or_else(|| problem(&format!("Die Taste „{name}“ kennt NordCore nicht. Möglich sind A bis Z, 0 bis 9, F1 bis F12 und einige mehr, siehe Anleitung.")))?;
        let keys = &mut shared.borrow_mut().keys;
        room(keys.len())?;
        keys.push((key, handler));
        Ok(())
    })?)?;
    for (name, repeats) in [("after", false), ("every", true)] {
        let shared = pending.clone();
        globals.set(name, lua.create_function(move |_, (seconds, run): (f64, Function)| {
            let wait = Duration::from_secs_f64(checked_time(seconds)?);
            let timers = &mut shared.borrow_mut().timers;
            room(timers.len())?;
            timers.push(Timer { due: Instant::now() + wait, every: repeats.then_some(wait), run });
            Ok(())
        })?)?;
    }

    let form: Rc<RefCell<Option<Table>>> = Rc::default();
    let (skyrim, next, form_type) = (game.clone(), next_reply.clone(), form.clone());
    let request = lua.create_function(move |_, (wants_reply, target, function, args): (bool, LuaValue, String, Variadic<LuaValue>)| {
        let is_form = |table: &Table| table.metatable() == *form_type.borrow();
        let target = match from_lua(target, &is_form)? {
            Value::Text(script) => Target::Script(script),
            Value::Form(id) => Target::Form(id),
            _ => return Err(problem("Papyrus-Funktionen gehören zu einer Form oder einem Skript.")),
        };
        let args = args.into_iter().map(|value| from_lua(value, &is_form)).collect::<mlua::Result<Vec<_>>>()?;
        let id = next.replace(next.get() + 1);
        skyrim.call(&target, &function, args, wants_reply.then_some(id)).map_err(|text| problem(&text))?;
        Ok(id)
    })?;
    let (own, shared, form_type) = (item.status.id.clone(), pending.clone(), form.clone());
    globals.set("send", lua.create_function(move |_, (name, data): (String, Option<Table>)| {
        if name.is_empty() || name.contains(':') {
            return Err(problem("send braucht einen Namen ohne Doppelpunkt. Die Kennung deiner Mod setzt NordCore selbst davor."));
        }
        let is_form = |table: &Table| table.metatable() == *form_type.borrow();
        let data = match data {
            Some(table) if is_form(&table) => return Err(problem("send braucht eine Tabelle, zum Beispiel send(\"fertig\", { wer = player }).")),
            Some(table) => memory::read(&table, "data", &is_form).map_err(|text| problem(&text))?,
            None => Saved::Table(Vec::new()),
        };
        let sent = &mut shared.borrow_mut().sent;
        room(sent.len())?;
        sent.push((format!("{own}:{name}"), data));
        Ok(())
    })?)?;
    let (skyrim, next) = (game.clone(), next_reply.clone());
    let find = lua.create_function(move |lua, (name, plugin): (String, Option<String>)| {
        let id = next.replace(next.get() + 1);
        match skyrim.find(&name, plugin.as_deref(), id) {
            Some(found) => found_values(lua.clone(), found),
            None => ("wait", id).into_lua_multi(lua),
        }
    })?;
    let folder = item.folder.clone();
    let read_script = lua.create_function(move |lua, name: String| {
        let path = name.replace('.', "/");
        if path.is_empty() || !path.split('/').all(|part| !part.is_empty() && part.chars().all(|c| c.is_ascii_alphanumeric() || c == '_' || c == '-')) {
            return Err(problem("require braucht den Namen eines eigenen Skripts ohne Endung, zum Beispiel require(\"teile/laden\")."));
        }
        compile(lua, &read(&folder.join(format!("{path}.lua"))).map_err(|text| problem(&text))?, &format!("{path}.lua"))
    })?;
    let spent = steps.clone();
    let check_time = lua.create_function(move |_, ()| check_steps(&spent))?;
    let limit = lua.create_function(|_, seconds: f64| checked_time(seconds))?;
    let (wrap, metatable): (Function, Table) = compile(&lua, include_str!("prelude.lua"), "prelude")?.call((request, read_script, yielding, limit, check_time, find, animations(&lua, item)?, worlds(&lua, item)?))?;
    *form.borrow_mut() = Some(metatable.clone());
    globals.set("saved", match memory.get(&item.status.id) {
        Some(saved) => saved.to_lua(&lua, &|id| wrap.call(id))?,
        None => LuaValue::Table(lua.create_table()?),
    })?;

    let main = compile(&lua, &read(&item.folder.join("main.lua")).map_err(|text| problem(&text))?, "main.lua")?;
    Ok((Script { pending, steps, wrap, form: metatable, lua }, main))
}

/// Eigene Bewegungen: klein geschriebener Name und Ereignis. So trägt sie auch die App in Skyrims Verhaltensdateien ein.
fn animations(lua: &Lua, item: &LoadedMod) -> mlua::Result<Table> {
    let events = lua.create_table()?;
    for id in ids(item, ANIMATIONS_FILE)? {
        events.set(id.to_lowercase(), format!("{}_{id}", item.status.id))?;
    }
    Ok(events)
}

/// Eigene Welten: klein geschriebener Name und Name. Unter „1“ steht das Plugin, unter „2“ die erste Welt, denn so kann keine heißen.
fn worlds(lua: &Lua, item: &LoadedMod) -> mlua::Result<Table> {
    let worlds = lua.create_table()?;
    let ids = ids(item, WORLDS_FILE)?;
    worlds.set("1", format!("{}.esp", item.status.id))?;
    worlds.set("2", ids.first().cloned())?;
    for id in ids {
        worlds.set(id.to_lowercase(), id)?;
    }
    Ok(worlds)
}

/// Alle „id“ aus einer Liste der Mod. Geprüft hat sie schon die App.
fn ids(item: &LoadedMod, name: &str) -> mlua::Result<Vec<String>> {
    #[derive(Deserialize)]
    struct Entry {
        id: String,
    }
    let file = item.folder.join(name);
    if !file.is_file() {
        return Ok(Vec::new());
    }
    let list = read(&file).and_then(|text| serde_json::from_str::<Vec<Entry>>(&text).map_err(|error| format!("{name} ist fehlerhaft: {error}")));
    Ok(list.map_err(|error| problem(&error))?.into_iter().map(|entry| entry.id).collect())
}

/// So erwartet es `form` in prelude.lua.
fn found_values(lua: Lua, found: Found) -> mlua::Result<MultiValue> {
    match found {
        Found::Form(id, plugin) => ("found", id, plugin).into_lua_multi(&lua),
        Found::NoPlugin => "missing".into_lua_multi(&lua),
        Found::Unknown(text) => ("unknown", text).into_lua_multi(&lua),
    }
}

fn settings_table(lua: &Lua, settings: &Settings) -> mlua::Result<Table> {
    let table = lua.create_table()?;
    for (name, value) in settings {
        table.set(name.as_str(), match value {
            serde_json::Value::Bool(flag) => LuaValue::Boolean(*flag),
            serde_json::Value::Number(number) => number.as_i64().map_or_else(|| LuaValue::Number(number.as_f64().unwrap_or_default()), LuaValue::Integer),
            serde_json::Value::String(text) => LuaValue::String(lua.create_string(text)?),
            _ => return Err(problem(&format!("Die Einstellung „{name}“ in mod.json muss eine Zahl, ein Text oder true/false sein."))),
        })?;
    }
    let guard = lua.create_table()?;
    guard.set("__index", lua.create_function(|_, (_, name): (Table, String)| -> mlua::Result<()> {
        Err(problem(&format!("In mod.json fehlt unter „settings“ die Einstellung „{name}“.")))
    })?)?;
    table.set_metatable(Some(guard))?;
    Ok(table)
}

/// `effects.regen.on = false` und `effects.regen.dichte = 0.5` wirken ab dem nächsten Bild.
fn effects_table(lua: &Lua, effects: &[Arc<Effect>]) -> mlua::Result<Table> {
    let table = lua.create_table()?;
    for effect in effects {
        let missing = |effect: &Effect, name: &str| problem(&format!("Der Bildeffekt „{}“ kennt kein „{name}“. Möglich sind: {}.",
            effect.name, ["on"].into_iter().chain(effect.names()).collect::<Vec<_>>().join(", ")));
        let guard = lua.create_table()?;
        let own = effect.clone();
        guard.set("__index", lua.create_function(move |_, (_, name): (Table, String)| {
            if name == "on" { Ok(LuaValue::Boolean(own.is_on())) } else { own.get(&name).map(|value| LuaValue::Number(value.into())).ok_or_else(|| missing(&own, &name)) }
        })?)?;
        let own = effect.clone();
        guard.set("__newindex", lua.create_function(move |_, (_, name, value): (Table, String, LuaValue)| {
            let number = match value {
                LuaValue::Boolean(on) if name == "on" => {
                    own.switch(on);
                    return Ok(());
                }
                LuaValue::Boolean(flag) => Some(f32::from(u8::from(flag))),
                LuaValue::Integer(number) => Some(number as f32),
                LuaValue::Number(number) => Some(number as f32),
                _ => None,
            };
            let number = number.filter(|number| number.is_finite() && name != "on").ok_or_else(|| problem(&format!("„{name}“ braucht {}.", if name == "on" { "true oder false" } else { "eine Zahl" })))?;
            if own.set(&name, number) { Ok(()) } else { Err(missing(&own, &name)) }
        })?)?;
        let entry = lua.create_table()?;
        entry.set_metatable(Some(guard))?;
        table.set(effect.name.as_str(), entry)?;
    }
    let guard = lua.create_table()?;
    guard.set("__index", lua.create_function(|_, (_, name): (Table, String)| -> mlua::Result<()> {
        Err(problem(&format!("Den Bildeffekt „{name}“ gibt es nicht. Dafür braucht die Mod die Datei effects/{name}.hlsl.")))
    })?)?;
    table.set_metatable(Some(guard))?;
    Ok(table)
}

fn check_steps(steps: &Cell<u32>) -> mlua::Result<()> {
    if steps.get() <= MAX_STEPS { Ok(()) } else { Err(problem("Das Skript rechnet zu lange. Oft ist es eine Schleife ohne Ende, darin hilft wait(1).")) }
}

fn checked_time(seconds: f64) -> mlua::Result<f64> {
    // Auch NaN fällt hier durch.
    if (0.0..=86_400.0).contains(&seconds) { Ok(seconds.max(MIN_INTERVAL)) } else { Err(problem("Die Zeit muss zwischen 0 und 86400 Sekunden liegen.")) }
}

fn room(waiting: usize) -> mlua::Result<()> {
    if waiting < MAX_WAITING { Ok(()) } else { Err(problem("Die Mod wartet auf zu viel gleichzeitig.")) }
}

fn problem(text: &str) -> mlua::Error {
    mlua::Error::RuntimeError(text.into())
}

fn from_lua(value: LuaValue, is_form: &dyn Fn(&Table) -> bool) -> mlua::Result<Value> {
    Ok(match value {
        LuaValue::Nil => Value::None,
        LuaValue::Boolean(flag) => Value::Bool(flag),
        LuaValue::Integer(number) => Value::Int(i32::try_from(number).map_err(|_| problem("Papyrus kennt nur ganze Zahlen bis 2147483647."))?),
        LuaValue::Number(number) => Value::Float(number as f32),
        LuaValue::String(text) => Value::Text(text.to_string_lossy()),
        LuaValue::Table(table) if is_form(&table) => Value::Form(table.raw_get("id")?),
        other => return Err(problem(&format!("Papyrus kann mit einem Wert der Art „{}“ nichts anfangen.", other.type_name()))),
    })
}

fn to_lua(script: &Script, value: Value) -> mlua::Result<LuaValue> {
    Ok(match value {
        Value::None => LuaValue::Nil,
        Value::Bool(flag) => LuaValue::Boolean(flag),
        Value::Int(number) => LuaValue::Integer(number.into()),
        Value::Float(number) => LuaValue::Number(number.into()),
        Value::Text(text) => LuaValue::String(script.lua.create_string(text)?),
        Value::Form(id) => script.wrap.call(id)?,
    })
}
