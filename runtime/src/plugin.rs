//! Einstieg für SKSE. Nach PluginAPI.h aus SKSE 2.3.1.

use crate::events::{self, EVENTS, Fields, Raw};
use crate::mapping::{Addresses, KNOWN_GAME};
use crate::memory::Memory;
use crate::names::{Found, Names};
use crate::mods::{Game, Host, ModStatus, Target, Value};
use crate::papyrus::Papyrus;
use crate::report::Report;
use std::ffi::{c_char, c_void};
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::path::{Path, PathBuf};
use std::ptr::null_mut;
use std::rc::Rc;
use std::sync::{Arc, Mutex, MutexGuard, TryLockError};
use std::sync::atomic::{AtomicBool, AtomicPtr, AtomicU32, AtomicU64, Ordering};
use std::time::{Duration, Instant};

const TICK: Duration = Duration::from_millis(100);
/// Kurz genug, dass kein Tastendruck verloren geht.
const KEY_CHECK: Duration = Duration::from_millis(10);
const MAX_QUEUE: usize = 10_000;

#[repr(C)]
pub struct VersionData {
    data_version: u32,
    plugin_version: u32,
    name: [u8; 256],
    author: [u8; 256],
    support: [u8; 252],
    independence_ex: u32,
    independence: u32,
    games: [u32; 16],
    skse: u32,
}

const fn text<const N: usize>(value: &str) -> [u8; N] {
    let mut result = [0; N];
    let bytes = value.as_bytes();
    let mut index = 0;
    while index < bytes.len() {
        result[index] = bytes[index];
        index += 1;
    }
    result
}

/// Sucht seine Stellen selbst (Signaturen) und kennt den Aufbau seit 1.6.629. So lädt SKSE die Erweiterung auch nach einem Update
/// von Skyrim. Ob sie dann wirklich arbeitet, entscheidet `mapping`.
const FINDS_ITS_PLACES: u32 = 2 | 4;

#[unsafe(no_mangle)]
#[allow(non_upper_case_globals)]
pub static SKSEPlugin_Version: VersionData = VersionData {
    data_version: 1,
    plugin_version: 1,
    name: text("NordCore"),
    author: text("NordCore"),
    support: text(""),
    independence_ex: 0,
    independence: FINDS_ITS_PLACES,
    games: { let mut games = [0; 16]; games[0] = KNOWN_GAME; games },
    skse: 0,
};

#[repr(C)]
pub struct Skse {
    skse_version: u32,
    game_version: u32,
    editor_version: u32,
    is_editor: u32,
    query: extern "system" fn(u32) -> *mut c_void,
    handle: extern "system" fn() -> u32,
}

const PAPYRUS: u32 = 2;
const SERIALIZATION: u32 = 3;
const TASKS: u32 = 4;
const MESSAGES: u32 = 5;

#[repr(C)]
struct PapyrusInterface {
    version: u32,
    register: extern "system" fn(extern "system" fn(*mut c_void) -> bool) -> bool,
}

type SaveCallback = extern "system" fn(*const SaveInterface);

/// SKSESerializationInterface, Fassung 4. SKSE legt die Daten neben dem Spielstand in der .skse-Datei ab.
#[repr(C)]
struct SaveInterface {
    version: u32,
    set_id: extern "system" fn(u32, u32),
    on_revert: extern "system" fn(u32, SaveCallback),
    on_save: extern "system" fn(u32, SaveCallback),
    on_load: extern "system" fn(u32, SaveCallback),
    on_form_delete: usize,
    write: extern "system" fn(u32, u32, *const c_void, u32) -> bool,
    open: usize,
    write_data: usize,
    next: extern "system" fn(*mut u32, *mut u32, *mut u32) -> bool,
    read: extern "system" fn(*mut c_void, u32) -> u32,
    resolve_handle: usize,
    resolve_form: extern "system" fn(u32, *mut u32) -> bool,
}

const SAVE_ID: u32 = u32::from_be_bytes(*b"NORD");
const SAVE_RECORD: u32 = u32::from_be_bytes(*b"MODS");
const SAVE_VERSION: u32 = 1;
const MAX_SAVE: u32 = 64 * 1024 * 1024;

#[repr(C)]
struct TaskInterface {
    version: u32,
    add: extern "system" fn(*const Task),
}

#[repr(C)]
struct MessageInterface {
    version: u32,
    listen: extern "system" fn(u32, *const c_char, extern "system" fn(*const Message)) -> bool,
}

#[repr(C)]
struct Message {
    sender: *const c_char,
    kind: u32,
    length: u32,
    data: *const c_void,
}

const BEFORE_LOAD: u32 = 2;
const AFTER_LOAD: u32 = 3;
const NEW_GAME: u32 = 7;
const DATA_LOADED: u32 = 8;

/// Kommt aus beliebigen Threads und wird im Hauptthread abgearbeitet.
enum Incoming {
    /// Ein Spielstand ist geladen oder ein neues Spiel beginnt. Die Zahl gehört zu `Store::round`.
    Start(u64),
    /// Gleich wird ein anderer Spielstand geladen.
    Stop,
    Event(usize, Fields),
    Reply(u64, Value),
    Found(u64, Found),
    Key(u8),
}

/// Was beim Speichern in den Spielstand kommt. Skyrim speichert in eigenen Threads und darf nie auf ein Skript warten,
/// deshalb liegt es hier immer fertig bereit.
struct Store {
    /// Zählt mit jedem Laden weiter, damit nichts aus dem vorigen Spielstand in den nächsten gerät.
    round: u64,
    data: Arc<[u8]>,
}

static GAME_VERSION: AtomicU32 = AtomicU32::new(0);
static VM: AtomicPtr<c_void> = AtomicPtr::new(null_mut());
static TASK_INTERFACE: AtomicPtr<TaskInterface> = AtomicPtr::new(null_mut());
static TICK_WAITING: AtomicBool = AtomicBool::new(false);
/// Ein Bit je Ereignis, auf das gerade ein Skript wartet.
static WANTED: AtomicU32 = AtomicU32::new(0);
static WANTED_KEYS: [AtomicU64; 4] = [const { AtomicU64::new(0) }; 4];
static STORE: Mutex<Option<Store>> = Mutex::new(None);
static INCOMING: Mutex<Vec<Incoming>> = Mutex::new(Vec::new());

struct Runtime {
    host: Host,
    game: Rc<SkyrimGame>,
    playing: bool,
    round: u64,
    memory: Arc<[u8]>,
    problem: Option<String>,
    saved: Vec<ModStatus>,
}

/// Skyrim meldet „Daten geladen“ aus einem Ladethread, die Aufträge laufen danach im Hauptthread.
struct Movable(Runtime);

// SAFETY: Nichts darin hängt an einem bestimmten Thread, und alle Verweise darauf liegen hinter derselben Sperre.
unsafe impl Send for Movable {}

static RUNTIME: Mutex<Option<Movable>> = Mutex::new(None);

struct SkyrimGame {
    /// None, wenn NordCore diese Spielversion nicht sicher bedienen kann.
    papyrus: Option<Papyrus>,
    names: Arc<Mutex<Names>>,
    report: Report,
}

impl Game for SkyrimGame {
    fn call(&self, target: &Target, function: &str, args: Vec<Value>, reply: Option<u64>) -> Result<(), String> {
        let papyrus = self.papyrus.as_ref().ok_or("Papyrus ist nicht erreichbar.")?;
        papyrus.call(target, function, args, reply, |id, value| push(Incoming::Reply(id, value)))
    }

    fn find(&self, name: &str, plugin: Option<&str>, reply: u64) -> Option<Found> {
        // Liest gerade ein anderer Thread, wartet das Skript, aber nie das Spiel.
        if let Some(found) = self.names.try_lock().ok().and_then(|names| names.find_known(name, plugin)) {
            return Some(found);
        }
        let (names, name, plugin) = (self.names.clone(), name.to_string(), plugin.map(String::from));
        std::thread::spawn(move || {
            let found = catch_unwind(AssertUnwindSafe(|| names.lock().unwrap_or_else(|error| error.into_inner()).find(&name, plugin.as_deref())));
            push(Incoming::Found(reply, found.unwrap_or(Found::NoPlugin)));
        });
        None
    }

    fn log(&self, line: &str) {
        self.report.log(line);
    }
}

fn push(item: Incoming) {
    let mut queue = INCOMING.lock().unwrap_or_else(|error| error.into_inner());
    if queue.len() < MAX_QUEUE {
        queue.push(item);
    }
}

/// Alles, was noch aus dem bisherigen Spielstand wartet, gilt nicht mehr.
fn restart(item: impl FnOnce(u64) -> Incoming) {
    WANTED.store(0, Ordering::Release);
    for keys in &WANTED_KEYS {
        keys.store(0, Ordering::Release);
    }
    let round = with_store(|store| {
        store.round += 1;
        store.round
    });
    let mut queue = INCOMING.lock().unwrap_or_else(|error| error.into_inner());
    queue.clear();
    queue.push(item(round));
}

fn with_store<T>(action: impl FnOnce(&mut Store) -> T) -> T {
    let mut store: MutexGuard<_> = STORE.lock().unwrap_or_else(|error| error.into_inner());
    action(store.get_or_insert_with(|| Store { round: 0, data: Arc::new([]) }))
}

/// Skyrim verwirft den bisherigen Spielstand.
extern "system" fn on_revert(_: *const SaveInterface) {
    guarded(|| with_store(|store| store.data = Arc::new([])));
}

extern "system" fn on_save(skse: *const SaveInterface) {
    guarded(|| {
        let data = with_store(|store| store.data.clone());
        if !data.is_empty() {
            // SAFETY: SKSE übergibt seine eigene Schnittstelle, der Puffer lebt bis nach dem Aufruf.
            unsafe { ((*skse).write)(SAVE_RECORD, SAVE_VERSION, data.as_ptr().cast(), data.len() as u32) };
        }
    });
}

extern "system" fn on_load(skse: *const SaveInterface) {
    guarded(|| {
        let (mut kind, mut version, mut length) = (0, 0, 0);
        // SAFETY: SKSE übergibt seine eigene Schnittstelle und schreibt nie mehr als die genannte Länge.
        while unsafe { ((*skse).next)(&mut kind, &mut version, &mut length) } {
            if kind != SAVE_RECORD || version != SAVE_VERSION || length > MAX_SAVE {
                continue;
            }
            let mut data = vec![0u8; length as usize];
            if unsafe { ((*skse).read)(data.as_mut_ptr().cast(), length) } != length {
                continue;
            }
            let Ok(memory) = serde_json::from_slice::<Memory>(&data) else { continue };
            let find = |id: u32| {
                let mut found = 0;
                unsafe { ((*skse).resolve_form)(id, &mut found) }.then_some(found)
            };
            let memory: Memory = memory.into_iter().filter_map(|(id, saved)| Some((id, saved.resolve(&find)?))).collect();
            let data = pack(&memory);
            with_store(|store| store.data = data);
        }
    });
}

fn pack(memory: &Memory) -> Arc<[u8]> {
    if memory.is_empty() { Arc::new([]) } else { serde_json::to_vec(memory).unwrap_or_default().into() }
}

fn take() -> Vec<Incoming> {
    std::mem::take(&mut *INCOMING.lock().unwrap_or_else(|error| error.into_inner()))
}

/// Fehler im eigenen Code dürfen nie in das Spiel durchschlagen.
fn guarded(action: impl FnOnce()) {
    let _ = catch_unwind(AssertUnwindSafe(action));
}

/// # Safety
/// Wird nur von SKSE mit seiner eigenen Schnittstelle aufgerufen.
#[unsafe(no_mangle)]
#[allow(non_snake_case)]
pub unsafe extern "system" fn SKSEPlugin_Load(skse: *const Skse) -> bool {
    // SAFETY: SKSE übergibt gültige Schnittstellen, die bis zum Spielende bestehen.
    unsafe {
        if skse.is_null() || (*skse).game_version < KNOWN_GAME || (*skse).is_editor != 0 {
            return false;
        }
        let papyrus = ((*skse).query)(PAPYRUS).cast::<PapyrusInterface>();
        let tasks = ((*skse).query)(TASKS).cast::<TaskInterface>();
        let messages = ((*skse).query)(MESSAGES).cast::<MessageInterface>();
        let saves = ((*skse).query)(SERIALIZATION).cast::<SaveInterface>();
        if papyrus.is_null() || tasks.is_null() || messages.is_null() || saves.is_null() {
            return false;
        }
        std::panic::set_hook(Box::new(|_| {}));
        GAME_VERSION.store((*skse).game_version, Ordering::Release);
        TASK_INTERFACE.store(tasks, Ordering::Release);
        let handle = ((*skse).handle)();
        ((*saves).set_id)(handle, SAVE_ID);
        ((*saves).on_revert)(handle, on_revert);
        ((*saves).on_save)(handle, on_save);
        ((*saves).on_load)(handle, on_load);
        ((*messages).listen)(handle, c"SKSE".as_ptr(), on_message) && ((*papyrus).register)(on_papyrus)
    }
}

extern "system" fn on_papyrus(vm: *mut c_void) -> bool {
    VM.store(vm, Ordering::Release);
    true
}

extern "system" fn on_message(message: *const Message) {
    // SAFETY: SKSE übergibt eine gültige Nachricht.
    let kind = unsafe { (*message).kind };
    guarded(|| match kind {
        DATA_LOADED => prepare(),
        BEFORE_LOAD => restart(|_| Incoming::Stop),
        // Nach einem misslungenen Laden geht das alte Spiel weiter, die Mods beginnen auch dann neu.
        AFTER_LOAD => restart(Incoming::Start),
        NEW_GAME => {
            with_store(|store| store.data = Arc::new([]));
            restart(Incoming::Start);
        }
        _ => {}
    });
}

fn prepare() {
    let (vm, base) = (VM.load(Ordering::Acquire), unsafe { GetModuleHandleW(std::ptr::null()) } as usize);
    let (Some(program), Some(documents)) = (std::env::current_exe().ok(), documents()) else { return };
    if vm.is_null() || base == 0 {
        return;
    }
    let report = Report::create(&documents.join(r"My Games\Skyrim Special Edition\SKSE"));
    report.log(concat!("NordCore ", env!("CARGO_PKG_VERSION")));
    let data = program.parent().unwrap_or(Path::new("")).join("Data");
    // SAFETY: Version und VM stammen von SKSE.
    let papyrus = unsafe { Addresses::find(base, GAME_VERSION.load(Ordering::Acquire), vm, &data.join(r"SKSE\Plugins")).map(|addresses| Papyrus::new(addresses, vm)) };
    let mut problem = None;
    let papyrus = papyrus.inspect_err(|text| {
        report.log(text);
        problem = Some(text.clone());
    }).ok();
    let can_run = papyrus.is_some();
    let game = Rc::new(SkyrimGame { papyrus, names: Arc::new(Mutex::new(Names::new(data.clone()))), report });
    let host = Host::load(&data.join(r"NordCore\Mods"), game.clone());
    let has_mods = can_run && !host.status().is_empty();
    if let Some(papyrus) = game.papyrus.as_ref().filter(|_| has_mods) {
        for (event, sink) in EVENTS.iter().zip(&SINKS) {
            // SAFETY: SINKS ist statisch.
            if !unsafe { papyrus.listen(event, (&raw const *sink).cast_mut().cast()) } {
                game.log(&format!("Ereignis nicht verfügbar: {}", event.name));
                problem = Some("Einige Ereignisse kann NordCore in diesem Spiel nicht erkennen.".into());
            }
        }
    }
    let mut runtime = Runtime { host, game, playing: false, round: 0, memory: Arc::new([]), problem, saved: Vec::new() };
    runtime.save();
    *RUNTIME.lock().unwrap_or_else(|error| error.into_inner()) = Some(Movable(runtime));
    if has_mods {
        std::thread::spawn(|| {
            let (mut down, mut last) = ([false; 256], Instant::now());
            loop {
                std::thread::sleep(KEY_CHECK);
                check_keys(&mut down);
                if last.elapsed() < TICK {
                    continue;
                }
                last = Instant::now();
                // Hält das Spiel an, sammelt sich so höchstens ein Auftrag an.
                if !TICK_WAITING.swap(true, Ordering::AcqRel) {
                    // SAFETY: SKSEPlugin_Load hat die Schnittstelle gesetzt, sie besteht bis zum Spielende.
                    unsafe { ((*TASK_INTERFACE.load(Ordering::Acquire)).add)(&TASK) };
                }
            }
        });
    }
}

/// Fragt nur Tasten ab, auf die ein Skript wartet, und meldet sie nur, wenn Skyrim im Vordergrund ist.
fn check_keys(down: &mut [bool; 256]) {
    for (index, wanted) in WANTED_KEYS.iter().enumerate() {
        let mut bits = wanted.load(Ordering::Acquire);
        while bits != 0 {
            let key = index * 64 + bits.trailing_zeros() as usize;
            bits &= bits - 1;
            // SAFETY: Reine Abfragen ohne Zeiger, bis auf die eigene Prozessnummer.
            let pressed = unsafe { GetAsyncKeyState(key as i32) } < 0;
            if pressed && !std::mem::replace(&mut down[key], pressed) && is_in_front() {
                push(Incoming::Key(key as u8));
            }
            down[key] = pressed;
        }
    }
}

fn is_in_front() -> bool {
    let mut process = 0;
    // SAFETY: `process` ist gültig, ein fehlendes Fenster ist erlaubt.
    unsafe { GetWindowThreadProcessId(GetForegroundWindow(), &mut process) };
    process == std::process::id()
}

impl Runtime {
    fn tick(&mut self) {
        for item in take() {
            match item {
                Incoming::Start(round) => {
                    self.playing = true;
                    self.round = round;
                    self.memory = with_store(|store| store.data.clone());
                    self.host.restore(serde_json::from_slice(&self.memory).unwrap_or_default());
                    self.host.start();
                }
                Incoming::Stop => {
                    self.playing = false;
                    self.host.stop();
                }
                Incoming::Event(event, fields) => self.host.event(EVENTS[event].name, &fields),
                Incoming::Found(id, found) => self.host.found(id, found),
                Incoming::Reply(id, value) => self.host.reply(id, value),
                Incoming::Key(key) => self.host.key(key, Instant::now()),
            }
        }
        if self.playing {
            self.host.tick(Instant::now());
            self.update();
        }
    }

    fn update(&mut self) {
        if let Some(memory) = self.host.memory() {
            self.memory = pack(memory);
        }
        let mut keys = [0u64; 4];
        for key in self.host.keys() {
            keys[usize::from(key) / 64] |= 1 << (key % 64);
        }
        for (wanted, bits) in WANTED_KEYS.iter().zip(keys) {
            wanted.store(bits, Ordering::Release);
        }
        with_store(|store| {
            // Hat inzwischen ein anderer Spielstand begonnen, gehört das hier nicht mehr hinein.
            if store.round == self.round {
                store.data = self.memory.clone();
            }
        });
        let wanted = events::names().enumerate().fold(0, |bits, (index, name)| bits | u32::from(self.host.listens(name)) << index);
        WANTED.store(wanted, Ordering::Release);
        self.save();
    }

    fn save(&mut self) {
        let status = self.host.status();
        if status != self.saved || status.is_empty() {
            self.game.report.save(self.problem.as_deref(), &status);
            self.saved = status;
        }
    }
}

/// Ein Auftrag für SKSE, im Hauptthread auszuführen (TaskDelegate).
#[repr(C)]
struct Task {
    table: &'static [extern "system" fn(*const Task); 2],
}

static TASK: Task = Task { table: &[run_task, dispose_task] };

extern "system" fn run_task(_: *const Task) {
    guarded(|| {
        // Nie warten: Der andere Thread könnte seinerseits auf das Spiel warten. Der nächste Auftrag holt es nach.
        let mut runtime = match RUNTIME.try_lock() {
            Ok(runtime) => runtime,
            Err(TryLockError::Poisoned(error)) => error.into_inner(),
            Err(TryLockError::WouldBlock) => return,
        };
        if let Some(Movable(runtime)) = runtime.as_mut() {
            runtime.tick();
        }
    });
    TICK_WAITING.store(false, Ordering::Release);
}

extern "system" fn dispose_task(_: *const Task) {}

/// Empfänger für ein Ereignis (BSTEventSink).
#[repr(C)]
struct Sink {
    table: &'static SinkTable,
    /// Platz in `EVENTS`.
    event: usize,
}

#[repr(C)]
struct SinkTable {
    destroy: extern "system" fn(*const Sink, u32) -> *const Sink,
    receive: extern "system" fn(*const Sink, *const u8, *mut c_void) -> u32,
}

static SINK_TABLE: SinkTable = SinkTable { destroy: keep_sink, receive };

/// In der Reihenfolge von `EVENTS`.
static SINKS: [Sink; EVENTS.len()] = {
    let mut sinks = [const { Sink { table: &SINK_TABLE, event: 0 } }; EVENTS.len()];
    let mut index = 0;
    while index < sinks.len() {
        sinks[index].event = index;
        index += 1;
    }
    sinks
};

extern "system" fn keep_sink(this: *const Sink, _: u32) -> *const Sink {
    this
}

extern "system" fn receive(this: *const Sink, data: *const u8, _: *mut c_void) -> u32 {
    // SAFETY: Skyrim übergibt den Empfänger, den NordCore angemeldet hat.
    let event = unsafe { (*this).event };
    if !data.is_null() && WANTED.load(Ordering::Acquire) >> event & 1 == 1 {
        guarded(|| {
            // SAFETY: Skyrim übergibt das zu dieser Quelle gehörende Ereignis und hält die Figuren darin fest.
            if let Some(fields) = unsafe { (EVENTS[event].read)(Raw(data)) } {
                push(Incoming::Event(event, fields));
            }
        });
    }
    0
}

fn documents() -> Option<PathBuf> {
    const DOCUMENTS: i32 = 5;
    let mut path = [0u16; 260];
    // SAFETY: Der Puffer hat die verlangte Länge MAX_PATH.
    if unsafe { SHGetFolderPathW(null_mut(), DOCUMENTS, null_mut(), 0, path.as_mut_ptr()) } != 0 {
        return None;
    }
    let length = path.iter().position(|&unit| unit == 0)?;
    Some(PathBuf::from(String::from_utf16(&path[..length]).ok()?))
}

#[link(name = "kernel32")]
unsafe extern "system" {
    fn GetModuleHandleW(name: *const u16) -> *mut c_void;
}

#[link(name = "user32")]
unsafe extern "system" {
    fn GetAsyncKeyState(key: i32) -> i16;
    fn GetForegroundWindow() -> *mut c_void;
    fn GetWindowThreadProcessId(window: *mut c_void, process: *mut u32) -> u32;
}

#[link(name = "shell32")]
unsafe extern "system" {
    fn SHGetFolderPathW(window: *mut c_void, folder: i32, token: *mut c_void, flags: u32, path: *mut u16) -> i32;
}

#[cfg(test)]
mod tests {
    use super::*;

    fn send(kind: u32) {
        on_message(&Message { sender: std::ptr::null(), kind, length: 0, data: std::ptr::null() });
    }

    static FILE: Mutex<Vec<u8>> = Mutex::new(Vec::new());
    static UNREAD: AtomicBool = AtomicBool::new(false);

    extern "system" fn ignore_id(_: u32, _: u32) {}
    extern "system" fn ignore(_: u32, _: SaveCallback) {}

    extern "system" fn write(kind: u32, version: u32, data: *const c_void, length: u32) -> bool {
        assert_eq!((SAVE_RECORD, SAVE_VERSION), (kind, version));
        *FILE.lock().unwrap() = unsafe { std::slice::from_raw_parts(data.cast::<u8>(), length as usize) }.to_vec();
        UNREAD.store(true, Ordering::Release);
        true
    }

    extern "system" fn next(kind: *mut u32, version: *mut u32, length: *mut u32) -> bool {
        unsafe { (*kind, *version, *length) = (SAVE_RECORD, SAVE_VERSION, FILE.lock().unwrap().len() as u32) };
        UNREAD.swap(false, Ordering::AcqRel)
    }

    extern "system" fn read(target: *mut c_void, length: u32) -> u32 {
        unsafe { std::ptr::copy_nonoverlapping(FILE.lock().unwrap().as_ptr(), target.cast(), length as usize) };
        length
    }

    extern "system" fn resolve_form(id: u32, found: *mut u32) -> bool {
        unsafe { *found = id + 0x0100_0000 };
        true
    }

    static SAVES: SaveInterface = SaveInterface {
        version: 4, set_id: ignore_id, on_revert: ignore, on_save: ignore, on_load: ignore, on_form_delete: 0, write, open: 0, write_data: 0,
        next, read, resolve_handle: 0, resolve_form,
    };

    /// So war es im echten Spiel: Geladen wird in einem Thread, gespielt in einem anderen.
    #[test]
    fn scripts_start_whatever_thread_reports() {
        let folder = std::env::temp_dir().join(format!("nordcore-threads-{}", std::process::id()));
        let example = folder.join("mods/a");
        std::fs::create_dir_all(&example).unwrap();
        std::fs::write(example.join("mod.json"), r#"{"skmod":1,"id":"a","name":"A"}"#).unwrap();
        std::fs::write(example.join("main.lua"), r#"print("los") on("death", function() end) on_key("K", function() end)
            saved.count = (saved.count or 0) + 1 saved.item = saved.item or form(0x01000800) print("Stand " .. saved.count .. " " .. tostring(saved.item))"#).unwrap();
        let log = || std::fs::read_to_string(folder.join("NordCore.log")).unwrap();
        let state = || std::fs::read_to_string(folder.join("NordCore.json")).unwrap();

        std::thread::scope(|scope| {
            scope.spawn(|| {
                let game = Rc::new(SkyrimGame { papyrus: None, names: Arc::new(Mutex::new(Names::new(folder.clone()))), report: Report::create(&folder) });
                let host = Host::load(&folder.join("mods"), game.clone());
                let mut runtime = Runtime { host, game, playing: false, round: 0, memory: Arc::new([]), problem: None, saved: Vec::new() };
                runtime.save();
                *RUNTIME.lock().unwrap() = Some(Movable(runtime));
            }).join().unwrap();
            run_task(&TASK);
            assert!(state().contains("ready"));

            scope.spawn(|| send(NEW_GAME)).join().unwrap();
            run_task(&TASK);
            assert!(state().contains("running") && log().contains("a: los"));
            assert_eq!(1, WANTED.load(Ordering::Acquire));
            // Ein Ereignis kommt über seinen Empfänger beim Skript an, ein nicht gewünschtes gar nicht.
            let death = [0u64, 0, 1];
            for sink in &SINKS[..2] {
                (sink.table.receive)(sink, death.as_ptr().cast(), null_mut());
            }
            assert_eq!(1, INCOMING.lock().unwrap().len());
            run_task(&TASK);
            assert_eq!(1 << (b'K' - 64), WANTED_KEYS[1].load(Ordering::Acquire));
            on_save(&SAVES);

            scope.spawn(|| send(BEFORE_LOAD)).join().unwrap();
            assert_eq!(0, WANTED.load(Ordering::Acquire));
            // Der Auftrag dazwischen darf nichts vom alten Spielstand zurückschreiben.
            on_revert(&SAVES);
            run_task(&TASK);
            assert!(with_store(|store| store.data.is_empty()));
            on_load(&SAVES);
            scope.spawn(|| send(AFTER_LOAD)).join().unwrap();
            run_task(&TASK);
            assert_eq!(2, log().matches("a: los").count());
            // Gemerkt, und die Form aus Plugin 1 liegt jetzt an Stelle 2.
            assert!(log().contains("a: Stand 1 Form 01000800") && log().contains("a: Stand 2 Form 02000800"), "{}", log());

            // Ein neues Spiel erbt nichts.
            send(NEW_GAME);
            run_task(&TASK);
            assert_eq!(2, log().matches("a: Stand 1 ").count());
        });
        *RUNTIME.lock().unwrap() = None;
        let _ = std::fs::remove_dir_all(&folder);
    }
}
