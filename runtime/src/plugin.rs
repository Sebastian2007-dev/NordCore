//! Verbindet das Spiel mit den Mods. Hinein geht es über SKSE (nach PluginAPI.h aus SKSE 2.3.1) oder ohne SKSE über `engine`.

use crate::engine;
use crate::events::{self, EVENTS, Fields, Raw};
use crate::mapping::{Addresses, CALL_COUNT, CallSite, KNOWN_GAME, Picture};
use crate::memory::Memory;
use crate::names::{Found, Names};
use crate::mods::{Game, Host, ModStatus, Target, Value};
use crate::papyrus::Papyrus;
use crate::picture;
use crate::report::Report;
use crate::saves::{self, Plugins};
use crate::shaders;
use std::ffi::{c_char, c_void};
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::path::{Path, PathBuf};
use std::ptr::null_mut;
use std::rc::Rc;
use std::sync::{Arc, Mutex, MutexGuard, OnceLock, TryLockError};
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
const TASKS: u32 = 4;
const MESSAGES: u32 = 5;

#[repr(C)]
struct PapyrusInterface {
    version: u32,
    register: extern "system" fn(extern "system" fn(*mut c_void) -> bool) -> bool,
}

#[repr(C)]
struct TaskInterface {
    version: u32,
    add: extern "system" fn(*const Task),
}

#[repr(C)]
struct MessageInterface {
    version: u32,
    listen: extern "system" fn(u32, *const c_char, extern "system" fn(*const SkseMessage)) -> bool,
}

#[repr(C)]
struct SkseMessage {
    sender: *const c_char,
    kind: u32,
    length: u32,
    data: *const c_void,
}

const BEFORE_LOAD: u32 = 2;
const AFTER_LOAD: u32 = 3;
const SAVE: u32 = 4;
const DELETE: u32 = 5;
const NEW_GAME: u32 = 7;
const DATA_LOADED: u32 = 8;

/// Was SKSE oder `engine` über das Spiel meldet. Namen von Spielständen kommen so, wie Skyrim sie führt.
pub enum Message {
    DataLoaded,
    BeforeLoad(Vec<u8>),
    AfterLoad(bool),
    Save(Vec<u8>),
    Delete(Vec<u8>),
    NewGame,
}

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
    /// Etwas ist schiefgegangen, das der Spielbericht nennen soll.
    Problem(String),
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
/// Was der Spielstand enthält, der gerade geladen wird.
static LOADING: Mutex<Option<Result<Arc<[u8]>, String>>> = Mutex::new(None);
static PLUGINS: OnceLock<Plugins> = OnceLock::new();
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

/// Meldet etwas, das der Spielbericht nennen soll.
pub fn warn(problem: String) {
    push(Incoming::Problem(problem));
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

/// Der Ordner mit Einstellungen und Protokollen.
fn game_folder() -> Option<PathBuf> {
    #[cfg(test)]
    if let Some(folder) = tests::FOLDER.get() {
        return Some(folder.clone());
    }
    // GOG kennzeichnet seine Ausgabe in der letzten Stelle der Version.
    let name = if GAME_VERSION.load(Ordering::Acquire) & 0xF == 1 { "Skyrim Special Edition GOG" } else { "Skyrim Special Edition" };
    Some(documents()?.join("My Games").join(name))
}

/// Die eigene Datei zu einem Spielstand. Den Ordner kann jedes Profil selbst festlegen.
fn save_file(name: &[u8]) -> Option<PathBuf> {
    let folder = game_folder()?;
    let place = ["SkyrimCustom.ini", "Skyrim.ini"].iter().find_map(|ini| setting(&folder.join(ini))).unwrap_or_else(|| r"Saves\".into());
    saves::file_of(&folder.join(place), &from_ansi(name))
}

fn save(name: &[u8]) {
    let data = with_store(|store| store.data.clone());
    let (Some(plugins), Some(file)) = (PLUGINS.get(), save_file(name)) else { return };
    if let Err(error) = saves::write(&file, plugins, &data) {
        push(Incoming::Problem(format!("Was sich Mods merken, ließ sich beim Speichern nicht ablegen: {error}")));
    }
}

fn load(name: &[u8]) -> Result<Arc<[u8]>, String> {
    let (Some(plugins), Some(file)) = (PLUGINS.get(), save_file(name)) else { return Ok(Arc::new([])) };
    saves::read(&file, plugins).map(|memory| pack(&memory)).map_err(|error| format!("Was sich Mods in diesem Spielstand gemerkt haben, ist nicht lesbar: {error}"))
}

fn pack(memory: &Memory) -> Arc<[u8]> {
    if memory.is_empty() { Arc::new([]) } else { serde_json::to_vec(memory).unwrap_or_default().into() }
}

fn take() -> Vec<Incoming> {
    std::mem::take(&mut *INCOMING.lock().unwrap_or_else(|error| error.into_inner()))
}

/// Fehler im eigenen Code dürfen nie in das Spiel durchschlagen.
pub fn guarded(action: impl FnOnce()) {
    let _ = catch_unwind(AssertUnwindSafe(action));
}

/// # Safety
/// Wird nur von SKSE mit seiner eigenen Schnittstelle aufgerufen.
#[unsafe(no_mangle)]
#[allow(non_snake_case)]
pub unsafe extern "system" fn SKSEPlugin_Load(skse: *const Skse) -> bool {
    // SAFETY: SKSE übergibt gültige Schnittstellen, die bis zum Spielende bestehen.
    unsafe {
        if skse.is_null() || engine::is_active() || (*skse).game_version < KNOWN_GAME || (*skse).is_editor != 0 {
            return false;
        }
        let papyrus = ((*skse).query)(PAPYRUS).cast::<PapyrusInterface>();
        let tasks = ((*skse).query)(TASKS).cast::<TaskInterface>();
        let messages = ((*skse).query)(MESSAGES).cast::<MessageInterface>();
        if papyrus.is_null() || tasks.is_null() || messages.is_null() {
            return false;
        }
        std::panic::set_hook(Box::new(|_| {}));
        GAME_VERSION.store((*skse).game_version, Ordering::Release);
        TASK_INTERFACE.store(tasks, Ordering::Release);
        guarded(|| replace_shaders());
        let handle = ((*skse).handle)();
        ((*messages).listen)(handle, c"SKSE".as_ptr(), on_message) && ((*papyrus).register)(on_papyrus)
    }
}

extern "system" fn on_papyrus(vm: *mut c_void) -> bool {
    VM.store(vm, Ordering::Release);
    true
}

extern "system" fn on_message(message: *const SkseMessage) {
    // SAFETY: SKSE übergibt eine gültige Nachricht. Bei `AFTER_LOAD` ist der Zeiger selbst die Antwort, sonst zeigt er auf den Namen.
    let (kind, data, length) = unsafe { ((*message).kind, (*message).data, (*message).length as usize) };
    let name = || if data.is_null() { Vec::new() } else { unsafe { std::slice::from_raw_parts(data.cast::<u8>(), length) }.to_vec() };
    tell(match kind {
        DATA_LOADED => Message::DataLoaded,
        BEFORE_LOAD => Message::BeforeLoad(name()),
        AFTER_LOAD => Message::AfterLoad(!data.is_null()),
        SAVE => Message::Save(name()),
        DELETE => Message::Delete(name()),
        NEW_GAME => Message::NewGame,
        _ => return,
    });
}

/// Nimmt eine Meldung des Spiels entgegen, aus welchem Thread auch immer.
pub fn tell(message: Message) {
    guarded(|| match message {
        Message::DataLoaded => prepare(),
        Message::BeforeLoad(name) => {
            let loaded = load(&name);
            *LOADING.lock().unwrap_or_else(|error| error.into_inner()) = Some(loaded);
            restart(|_| Incoming::Stop);
        }
        // Nach einem misslungenen Laden geht das alte Spiel weiter, die Mods beginnen auch dann neu.
        Message::AfterLoad(loaded) => {
            let data = LOADING.lock().unwrap_or_else(|error| error.into_inner()).take().unwrap_or_else(|| Ok(Arc::new([])));
            let problem = data.as_ref().err().filter(|_| loaded).cloned();
            if loaded {
                with_store(|store| store.data = data.unwrap_or_else(|_| Arc::new([])));
            }
            restart(Incoming::Start);
            if let Some(problem) = problem {
                push(Incoming::Problem(problem));
            }
        }
        Message::Save(name) => save(&name),
        Message::Delete(name) => {
            if let Some(file) = save_file(&name) {
                let _ = saves::remove(&file);
            }
        }
        Message::NewGame => {
            with_store(|store| store.data = Arc::new([]));
            restart(Incoming::Start);
        }
    });
}

/// Der erste Schritt ohne SKSE. `install` baut die geprüften Aufrufe um.
pub fn start_without_skse(install: unsafe fn(&[CallSite; CALL_COUNT]) -> Result<(), String>) {
    std::panic::set_hook(Box::new(|_| {}));
    let Some(program) = std::env::current_exe().ok() else { return };
    let game = version_of(&program).unwrap_or(0);
    GAME_VERSION.store(game, Ordering::Release);
    // SAFETY: Das Spiel ist geladen, sein eigener Code läuft noch nicht.
    let result = if game < KNOWN_GAME {
        Err("Für diese Skyrim-Version ist NordCores Spielteil nicht gemacht.".into())
    } else {
        unsafe { CallSite::find(program_base(), game, &plugin_folder(&program)).and_then(|sites| install(&sites)) }
    };
    if result.is_ok() {
        guarded(|| replace_shaders());
    }
    if let (Err(problem), Some(folder)) = (result, game_folder()) {
        let report = Report::create(&folder.join("SKSE"));
        report.log(&problem);
        report.save(Some(&problem), &[]);
    }
}

fn replace_shaders() {
    if let Ok(program) = std::env::current_exe() {
        // SAFETY: Das Spiel ist geladen und hat die Grafikkarte noch nicht angesprochen.
        unsafe { shaders::install(program_base(), &mods_folder(&program)) };
    }
}

fn mods_folder(program: &Path) -> PathBuf {
    program.parent().unwrap_or(Path::new("")).join(r"Data\NordCore\Mods")
}

fn plugin_folder(program: &Path) -> PathBuf {
    program.parent().unwrap_or(Path::new("")).join(r"Data\SKSE\Plugins")
}

pub fn program_base() -> usize {
    // SAFETY: Ohne Namen meint Windows das Programm selbst.
    unsafe { GetModuleHandleW(std::ptr::null()) as usize }
}

fn prepare() {
    let (vm, base) = (VM.load(Ordering::Acquire), program_base());
    let (Some(program), Some(folder)) = (std::env::current_exe().ok(), game_folder()) else { return };
    if (vm.is_null() && !engine::is_active()) || base == 0 {
        return;
    }
    let report = Report::create(&folder.join("SKSE"));
    report.log(&format!("NordCore {}, {}", env!("CARGO_PKG_VERSION"), if engine::is_active() { "ohne SKSE" } else { "mit SKSE" }));
    let data = program.parent().unwrap_or(Path::new("")).join("Data");
    // SAFETY: Version und VM stammen von SKSE oder aus dem Programm selbst, alle Plugins sind geladen.
    let papyrus = unsafe {
        Addresses::find(base, GAME_VERSION.load(Ordering::Acquire), vm, &plugin_folder(&program)).and_then(|addresses| {
            PLUGINS.get_or_init(|| Plugins::read(*(addresses.data_handler as *const *const u8)));
            let vm = if vm.is_null() { find_vm(&addresses).ok_or("Papyrus ist nicht erreichbar, Skripte laufen deshalb nicht.")? } else { vm };
            Ok(Papyrus::new(addresses, vm))
        })
    };
    let mut problem = None;
    let papyrus = papyrus.inspect_err(|text| {
        report.log(text);
        problem = Some(text.clone());
    }).ok();
    let can_run = papyrus.is_some();
    let game = Rc::new(SkyrimGame { papyrus, names: Arc::new(Mutex::new(Names::new(data.clone()))), report });
    let host = Host::load(&mods_folder(&program), game.clone());
    shaders::summary().iter().for_each(|line| game.log(line));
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
    let effects = host.effects();
    if can_run && !effects.is_empty() {
        // SAFETY: Das Programm ist geladen, `find` prüft die Stelle.
        let shown = unsafe {
            Picture::find(base, GAME_VERSION.load(Ordering::Acquire), &plugin_folder(&program)).and_then(|places| picture::show(places, effects))
        };
        if let Err(text) = shown {
            game.log(&text);
            problem = Some(text);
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
                    // Ohne SKSE schaut `engine` in jedem Bild selbst nach.
                    if let Some(tasks) = unsafe { TASK_INTERFACE.load(Ordering::Acquire).as_ref() } {
                        (tasks.add)(&TASK);
                    }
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
                Incoming::Problem(problem) => {
                    self.game.report.log(&problem);
                    self.problem = Some(problem);
                    self.saved.clear();
                    self.save();
                }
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

/// Führt einen wartenden Auftrag aus. Nur im Hauptthread.
pub fn run_waiting() {
    if TICK_WAITING.load(Ordering::Acquire) {
        run_task(&TASK);
    }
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

/// Skyrims eigene VM enthält die von Papyrus. Der Abstand ändert sich mit manchen Updates, deshalb wird sie an ihrer Funktionstabelle erkannt.
unsafe fn find_vm(addresses: &Addresses) -> Option<*mut c_void> {
    let read = |at: usize| {
        let (mut value, mut length) = (0usize, 0usize);
        // SAFETY: Windows prüft selbst, ob die Stelle lesbar ist.
        (unsafe { ReadProcessMemory(-1isize as *mut c_void, at as *const c_void, (&raw mut value).cast(), 8, &mut length) } != 0).then_some(value)
    };
    let game_vm = read(addresses.skyrim_vm).filter(|&vm| vm != 0)?;
    (0x180..0x300).step_by(8).filter_map(|at| read(game_vm + at)).find(|&vm| vm != 0 && read(vm) == Some(addresses.vm_table)).map(|vm| vm as *mut c_void)
}

/// Die Version des Programms, so gepackt wie in skse_version.h.
fn version_of(program: &Path) -> Option<u32> {
    let path = wide(program.as_os_str());
    // SAFETY: Alle Puffer haben die genannte Länge. Windows liefert einen Zeiger in `data`.
    unsafe {
        let size = GetFileVersionInfoSizeW(path.as_ptr(), null_mut());
        let mut data = vec![0u8; size as usize];
        let (mut found, mut length) = (std::ptr::null_mut::<u32>(), 0);
        if size == 0 || GetFileVersionInfoW(path.as_ptr(), 0, size, data.as_mut_ptr().cast()) == 0
            || VerQueryValueW(data.as_ptr().cast(), [u16::from(b'\\'), 0].as_ptr(), (&raw mut found).cast(), &mut length) == 0 || length < 16 {
            return None;
        }
        let (high, low) = (found.add(2).read_unaligned(), found.add(3).read_unaligned());
        Some((high >> 16 & 0xFF) << 24 | (high & 0xFF) << 16 | (low >> 16 & 0xFFF) << 4 | low & 0xF)
    }
}

/// `sLocalSavePath` aus einer INI-Datei des Spiels.
fn setting(ini: &Path) -> Option<String> {
    let mut value = [0u16; 512];
    let path = wide(ini.as_os_str());
    let (section, key) = (wide("General".as_ref()), wide("sLocalSavePath".as_ref()));
    // SAFETY: Alle Texte enden mit 0, der Puffer hat die genannte Länge.
    let length = unsafe { GetPrivateProfileStringW(section.as_ptr(), key.as_ptr(), [0].as_ptr(), value.as_mut_ptr(), value.len() as u32, path.as_ptr()) };
    let value = String::from_utf16_lossy(&value[..length as usize]);
    (!value.trim().is_empty()).then(|| value.trim().into())
}

fn wide(text: &std::ffi::OsStr) -> Vec<u16> {
    use std::os::windows::ffi::OsStrExt;
    text.encode_wide().chain([0]).collect()
}

/// Skyrim führt Dateinamen in der Zeichentabelle von Windows, nicht in UTF-8.
fn from_ansi(text: &[u8]) -> String {
    const ANSI: u32 = 0;
    let mut result = vec![0u16; text.len()];
    // SAFETY: Aus einem Byte wird höchstens ein Zeichen, der Puffer reicht also immer.
    let length = unsafe { MultiByteToWideChar(ANSI, 0, text.as_ptr(), text.len() as i32, result.as_mut_ptr(), result.len() as i32) };
    String::from_utf16_lossy(&result[..length.max(0) as usize])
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
    fn ReadProcessMemory(process: *mut c_void, place: *const c_void, target: *mut c_void, length: usize, read: *mut usize) -> i32;
    fn GetPrivateProfileStringW(section: *const u16, key: *const u16, default: *const u16, value: *mut u16, length: u32, file: *const u16) -> u32;
    fn MultiByteToWideChar(page: u32, flags: u32, text: *const u8, length: i32, result: *mut u16, size: i32) -> i32;
}

#[link(name = "version")]
unsafe extern "system" {
    fn GetFileVersionInfoSizeW(file: *const u16, unused: *mut u32) -> u32;
    fn GetFileVersionInfoW(file: *const u16, unused: u32, length: u32, data: *mut c_void) -> i32;
    fn VerQueryValueW(data: *const c_void, name: *const u16, found: *mut *mut c_void, length: *mut u32) -> i32;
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

    pub static FOLDER: OnceLock<PathBuf> = OnceLock::new();
    const SAVED: &[u8] = b"Save1_ABC";

    fn send(kind: u32, data: &[u8]) {
        on_message(&SkseMessage { sender: std::ptr::null(), kind, length: data.len() as u32, data: if data.is_empty() { std::ptr::null() } else { data.as_ptr().cast() } });
    }

    /// Liest das installierte Spiel, falls NORDCORE_GAME auf seinen Ordner zeigt.
    #[test]
    fn version_comes_from_the_program() {
        assert_eq!(None, version_of(Path::new("gibt-es-nicht.exe")));
        let Some(game) = std::env::var_os("NORDCORE_GAME") else { return };
        assert_eq!(Some(KNOWN_GAME), version_of(&Path::new(&game).join("SkyrimSE.exe")));
    }

    /// So war es im echten Spiel: Geladen wird in einem Thread, gespielt in einem anderen.
    #[test]
    fn scripts_start_whatever_thread_reports() {
        let folder = std::env::temp_dir().join(format!("nordcore-threads-{}", std::process::id()));
        let example = folder.join("mods/a");
        std::fs::create_dir_all(&example).unwrap();
        std::fs::create_dir_all(folder.join("Eigene")).unwrap();
        std::fs::write(folder.join("Skyrim.ini"), "[General]\r\nsLanguage=GERMAN\r\nsLocalSavePath=Eigene\\\r\n").unwrap();
        FOLDER.set(folder.clone()).unwrap();
        PLUGINS.set(serde_json::from_str(r#"[[1,"A.esp"],[2,"B.esp"]]"#).unwrap()).unwrap();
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

            scope.spawn(|| send(NEW_GAME, &[])).join().unwrap();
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
            send(SAVE, SAVED);
            let file = folder.join("Eigene/Save1_ABC.nordcore");
            let content = std::fs::read_to_string(&file).unwrap();
            // Seit dem Speichern ist ein Plugin dazugekommen, B.esp ist dadurch von 1 auf 2 gerückt.
            std::fs::write(&file, content.replacen(r#"[1,"A.esp"],[2,"B.esp"]"#, r#"[1,"B.esp"]"#, 1)).unwrap();

            // Misslingt das Laden, bleibt es beim bisherigen Stand.
            send(BEFORE_LOAD, b"GibtEsNicht.ess");
            assert_eq!(0, WANTED.load(Ordering::Acquire));
            send(AFTER_LOAD, &[]);
            assert!(with_store(|store| !store.data.is_empty()));

            scope.spawn(|| send(BEFORE_LOAD, SAVED)).join().unwrap();
            // Der Auftrag dazwischen darf nichts vom alten Spielstand zurückschreiben.
            run_task(&TASK);
            scope.spawn(|| send(AFTER_LOAD, &[1])).join().unwrap();
            run_task(&TASK);
            assert_eq!(2, log().matches("a: los").count());
            // Gemerkt, und die Form aus Plugin 1 liegt jetzt an Stelle 2.
            assert!(log().contains("a: Stand 1 Form 01000800") && log().contains("a: Stand 2 Form 02000800"), "{}", log());

            // Ein neues Spiel erbt nichts.
            send(NEW_GAME, &[]);
            run_task(&TASK);
            assert_eq!(2, log().matches("a: Stand 1 ").count());

            // Eine beschädigte Datei hält nichts auf, steht aber im Bericht.
            std::fs::write(&file, "kaputt").unwrap();
            send(BEFORE_LOAD, SAVED);
            send(AFTER_LOAD, &[1]);
            run_task(&TASK);
            assert!(state().contains("nicht lesbar"));
            send(DELETE, SAVED);
            assert!(!file.exists());
        });
        *RUNTIME.lock().unwrap() = None;
        let _ = std::fs::remove_dir_all(&folder);
    }
}
