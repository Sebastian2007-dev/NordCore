//! Lädt Skript-Mods und führt sie aus. Kennt Skyrim nur über `Game` und lässt sich deshalb ohne Spiel testen.

use mlua::{Function, HookTriggers, Lua, LuaOptions, MultiValue, StdLib, Table, Thread, ThreadStatus, Value as LuaValue, Variadic, VmState};
use serde::{Deserialize, Serialize};
use std::cell::{Cell, RefCell};
use std::collections::{BTreeMap, HashMap};
use std::path::{Path, PathBuf};
use std::rc::Rc;
use std::time::{Duration, Instant};

/// Neueste Fassung des Formats, die dieser Spielteil versteht. Steht als "skmod" in der mod.json.
pub const FORMAT: u32 = 1;

/// Ereignisse, auf die ein Skript mit `on` warten kann.
pub const EVENTS: [&str; 4] = ["death", "item", "equip", "activate"];

const MAX_FILE: u64 = 1024 * 1024;
const MAX_MEMORY: usize = 64 * 1024 * 1024;
const MAX_WAITING: usize = 1000;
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
    fn log(&self, line: &str);
}

#[derive(Deserialize)]
struct Manifest {
    skmod: u32,
    name: String,
    #[serde(default)]
    version: String,
    #[serde(default)]
    settings: BTreeMap<String, serde_json::Value>,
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
    timers: Vec<Timer>,
    sleeping: Vec<(Instant, Thread)>,
    replies: HashMap<u64, Thread>,
}

type Shared = Rc<RefCell<Pending>>;

struct Script {
    // Reihenfolge wichtig: `pending` hält Verweise in `lua`.
    pending: Shared,
    steps: Rc<Cell<u32>>,
    wrap: Function,
    lua: Lua,
}

struct LoadedMod {
    status: ModStatus,
    folder: PathBuf,
    settings: BTreeMap<String, serde_json::Value>,
    /// Die Mod selbst ist nicht ausführbar, etwa wegen eines Tippfehlers.
    broken: bool,
    script: Option<Script>,
}

pub struct Host {
    game: Rc<dyn Game>,
    mods: Vec<LoadedMod>,
    next_reply: Rc<Cell<u64>>,
}

impl Host {
    /// Liest alle Mods mit Skripten aus diesem Ordner und prüft ihre Schreibweise. Ausgeführt wird noch nichts.
    pub fn load(folder: &Path, game: Rc<dyn Game>) -> Self {
        let mut folders: Vec<_> = std::fs::read_dir(folder)
            .map(|entries| entries.flatten().map(|entry| entry.path()).filter(|path| path.join("main.lua").is_file()).collect())
            .unwrap_or_default();
        folders.sort();
        let mods = folders.into_iter().map(|path| load_mod(path, &game)).collect();
        Self { game, mods, next_reply: Rc::new(Cell::new(1)) }
    }

    pub fn status(&self) -> Vec<ModStatus> {
        self.mods.iter().map(|item| item.status.clone()).collect()
    }

    /// Startet alle Skripte von vorn, sobald ein Spielstand geladen ist.
    pub fn start(&mut self) {
        self.stop();
        for item in self.mods.iter_mut().filter(|item| !item.broken) {
            item.status.state = "running";
            let result = create_script(item, &self.game, &self.next_reply).and_then(|(script, main)| {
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

    pub fn event(&mut self, event: &str, fields: &[(&str, Value)]) {
        for item in &mut self.mods {
            let Some(script) = &item.script else { continue };
            let handlers: Vec<Function> = script.pending.borrow().handlers.iter()
                .filter(|(name, _)| name == event).map(|(_, handler)| handler.clone()).collect();
            for handler in handlers {
                // Nach einem Fehler ist das Skript weg.
                let Some(script) = &item.script else { break };
                let data = script.lua.create_table().and_then(|table| {
                    for (name, value) in fields {
                        table.set(*name, to_lua(script, value.clone())?)?;
                    }
                    Ok((script.lua.create_thread(handler)?, table))
                });
                match data {
                    Ok((thread, table)) => resume(item, &self.game, thread, MultiValue::from_iter([LuaValue::Table(table)])),
                    Err(error) => fail(item, &self.game, &error),
                }
            }
        }
    }

    /// Das Ergebnis eines Papyrus-Aufrufs. Nummern aus einem früheren Spielstand sind nicht mehr bekannt.
    pub fn reply(&mut self, id: u64, value: Value) {
        for item in &mut self.mods {
            let Some(script) = &item.script else { continue };
            let Some(thread) = script.pending.borrow_mut().replies.remove(&id) else { continue };
            match to_lua(script, value) {
                Ok(value) => resume(item, &self.game, thread, MultiValue::from_iter([value])),
                Err(error) => fail(item, &self.game, &error),
            }
            return;
        }
    }

    pub fn tick(&mut self, now: Instant) {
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
        folder, settings: BTreeMap::new(), broken: false, script: None,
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
            check_syntax(&item.folder.join("main.lua"))
        });
    match checked {
        Ok(()) => game.log(&format!("{}: bereit", item.status.id)),
        Err(error) => {
            game.log(&format!("{}: {error}", item.status.id));
            item.broken = true;
            item.status.state = "failed";
            item.status.error = Some(error);
        }
    }
    item
}

fn check_syntax(file: &Path) -> Result<(), String> {
    let text = read(file)?;
    Lua::new_with(StdLib::NONE, LuaOptions::default()).and_then(|lua| compile(&lua, &text, "main.lua").map(drop)).map_err(|error| describe(&error))
}

fn compile(lua: &Lua, text: &str, name: &str) -> mlua::Result<Function> {
    // Nur Text: Fertig übersetzter Lua-Code könnte das Spiel abstürzen lassen.
    lua.load(text).set_name(format!("@{name}")).set_mode(mlua::ChunkMode::Text).into_function()
}

fn read(file: &Path) -> Result<String, String> {
    let name = file.file_name().unwrap_or_default().to_string_lossy().into_owned();
    let size = std::fs::metadata(file).map_err(|_| format!("{name} fehlt."))?.len();
    if size > MAX_FILE {
        return Err(format!("{name} ist zu groß."));
    }
    let text = std::fs::read_to_string(file).map_err(|error| format!("{name} ist nicht lesbar: {error}. Speichere sie als UTF-8."))?;
    Ok(text.trim_start_matches('\u{feff}').to_string())
}

/// Ein Skript kann nur, was hier angemeldet ist: keine Dateien, kein Internet, keine anderen Programme.
fn create_script(item: &LoadedMod, game: &Rc<dyn Game>, next_reply: &Rc<Cell<u64>>) -> mlua::Result<(Script, Function)> {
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

    let shared = pending.clone();
    globals.set("on", lua.create_function(move |_, (event, handler): (String, Function)| {
        if !EVENTS.contains(&event.as_str()) {
            return Err(problem(&format!("Das Ereignis „{event}“ gibt es nicht. Möglich sind: {}", EVENTS.join(", "))));
        }
        let handlers = &mut shared.borrow_mut().handlers;
        room(handlers.len())?;
        handlers.push((event, handler));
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
    let (wrap, metatable): (Function, Table) = compile(&lua, include_str!("prelude.lua"), "prelude")?.call((request, read_script, yielding, limit, check_time))?;
    *form.borrow_mut() = Some(metatable);

    let main = compile(&lua, &read(&item.folder.join("main.lua")).map_err(|text| problem(&text))?, "main.lua")?;
    Ok((Script { pending, steps, wrap, lua }, main))
}

fn settings_table(lua: &Lua, settings: &BTreeMap<String, serde_json::Value>) -> mlua::Result<Table> {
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
