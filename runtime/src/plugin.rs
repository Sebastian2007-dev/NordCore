//! Einstieg für SKSE. Nach PluginAPI.h aus SKSE 2.3.1.

use crate::mods::{EVENTS, Game, Host, ModStatus, Target, Value};
use crate::papyrus::Papyrus;
use crate::report::Report;
use std::ffi::{c_char, c_void};
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::path::{Path, PathBuf};
use std::ptr::null_mut;
use std::rc::Rc;
use std::sync::{Mutex, TryLockError};
use std::sync::atomic::{AtomicBool, AtomicPtr, AtomicU32, Ordering};
use std::time::{Duration, Instant};

/// Skyrim 1.7.104, so gepackt wie in skse_version.h.
const GAME_VERSION: u32 = 0x0107_0680;
const TICK: Duration = Duration::from_millis(100);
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

/// Bewusst nur diese eine Spielversion: Für andere stimmen die Adressen in papyrus.rs nicht.
#[unsafe(no_mangle)]
#[allow(non_upper_case_globals)]
pub static SKSEPlugin_Version: VersionData = VersionData {
    data_version: 1,
    plugin_version: 1,
    name: text("NordCore"),
    author: text("NordCore"),
    support: text(""),
    independence_ex: 0,
    independence: 0,
    games: { let mut games = [0; 16]; games[0] = GAME_VERSION; games },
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
    /// Ein Spielstand ist geladen oder ein neues Spiel beginnt.
    Start,
    /// Gleich wird ein anderer Spielstand geladen.
    Stop,
    Event(usize, Vec<(&'static str, Value)>),
    Reply(u64, Value),
}

static VM: AtomicPtr<c_void> = AtomicPtr::new(null_mut());
static TASK_INTERFACE: AtomicPtr<TaskInterface> = AtomicPtr::new(null_mut());
static TICK_WAITING: AtomicBool = AtomicBool::new(false);
/// Ein Bit je Ereignis, auf das gerade ein Skript wartet.
static WANTED: AtomicU32 = AtomicU32::new(0);
static INCOMING: Mutex<Vec<Incoming>> = Mutex::new(Vec::new());

struct Runtime {
    host: Host,
    game: Rc<SkyrimGame>,
    playing: bool,
    problem: Option<&'static str>,
    saved: Vec<ModStatus>,
}

/// Skyrim meldet „Daten geladen“ aus einem Ladethread, die Aufträge laufen danach im Hauptthread.
struct Movable(Runtime);

// SAFETY: Nichts darin hängt an einem bestimmten Thread, und alle Verweise darauf liegen hinter derselben Sperre.
unsafe impl Send for Movable {}

static RUNTIME: Mutex<Option<Movable>> = Mutex::new(None);

struct SkyrimGame {
    papyrus: Papyrus,
    report: Report,
}

impl Game for SkyrimGame {
    fn call(&self, target: &Target, function: &str, args: Vec<Value>, reply: Option<u64>) -> Result<(), String> {
        self.papyrus.call(target, function, args, reply, |id, value| push(Incoming::Reply(id, value)))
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
fn restart(item: Incoming) {
    WANTED.store(0, Ordering::Release);
    let mut queue = INCOMING.lock().unwrap_or_else(|error| error.into_inner());
    queue.clear();
    queue.push(item);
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
        if skse.is_null() || (*skse).game_version != GAME_VERSION || (*skse).is_editor != 0 {
            return false;
        }
        let papyrus = ((*skse).query)(PAPYRUS).cast::<PapyrusInterface>();
        let tasks = ((*skse).query)(TASKS).cast::<TaskInterface>();
        let messages = ((*skse).query)(MESSAGES).cast::<MessageInterface>();
        if papyrus.is_null() || tasks.is_null() || messages.is_null() {
            return false;
        }
        std::panic::set_hook(Box::new(|_| {}));
        TASK_INTERFACE.store(tasks, Ordering::Release);
        ((*messages).listen)(((*skse).handle)(), c"SKSE".as_ptr(), on_message) && ((*papyrus).register)(on_papyrus)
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
        BEFORE_LOAD => restart(Incoming::Stop),
        // Nach einem misslungenen Laden geht das alte Spiel weiter, die Mods beginnen auch dann neu.
        AFTER_LOAD | NEW_GAME => restart(Incoming::Start),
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
    // SAFETY: SKSEPlugin_Load hat die Spielversion geprüft, die VM stammt von SKSE.
    let game = Rc::new(SkyrimGame { papyrus: unsafe { Papyrus::new(base, vm) }, report });
    let folder = program.parent().unwrap_or(Path::new("")).join(r"Data\NordCore\Mods");
    let host = Host::load(&folder, game.clone());
    let has_mods = !host.status().is_empty();
    let mut problem = None;
    if has_mods {
        for (index, name) in EVENTS.iter().enumerate() {
            // SAFETY: SINKS ist statisch.
            if !unsafe { game.papyrus.listen(index, (&raw const SINKS[index]).cast_mut().cast()) } {
                game.log(&format!("Ereignis nicht verfügbar: {name}"));
                problem = Some("Einige Ereignisse kann NordCore in diesem Spiel nicht erkennen.");
            }
        }
    }
    let mut runtime = Runtime { host, game, playing: false, problem, saved: Vec::new() };
    runtime.save();
    *RUNTIME.lock().unwrap_or_else(|error| error.into_inner()) = Some(Movable(runtime));
    if has_mods {
        std::thread::spawn(|| loop {
            std::thread::sleep(TICK);
            // Hält das Spiel an, sammelt sich so höchstens ein Auftrag an.
            if !TICK_WAITING.swap(true, Ordering::AcqRel) {
                // SAFETY: SKSEPlugin_Load hat die Schnittstelle gesetzt, sie besteht bis zum Spielende.
                unsafe { ((*TASK_INTERFACE.load(Ordering::Acquire)).add)(&TASK) };
            }
        });
    }
}

impl Runtime {
    fn tick(&mut self) {
        for item in take() {
            match item {
                Incoming::Start => {
                    self.playing = true;
                    self.host.start();
                }
                Incoming::Stop => {
                    self.playing = false;
                    self.host.stop();
                }
                Incoming::Event(event, fields) => self.host.event(EVENTS[event], &fields),
                Incoming::Reply(id, value) => self.host.reply(id, value),
            }
        }
        if self.playing {
            self.host.tick(Instant::now());
            self.update();
        }
    }

    fn update(&mut self) {
        let wanted = EVENTS.iter().enumerate().fold(0, |bits, (index, name)| bits | u32::from(self.host.listens(name)) << index);
        WANTED.store(wanted, Ordering::Release);
        self.save();
    }

    fn save(&mut self) {
        let status = self.host.status();
        if status != self.saved || status.is_empty() {
            self.game.report.save(self.problem, &status);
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
}

#[repr(C)]
struct SinkTable {
    destroy: extern "system" fn(*const Sink, u32) -> *const Sink,
    receive: extern "system" fn(*const Sink, *const u8, *mut c_void) -> u32,
}

/// In der Reihenfolge von `mods::EVENTS`.
static SINKS: [Sink; EVENTS.len()] = [
    Sink { table: &SinkTable { destroy: keep_sink, receive: receive::<0> } },
    Sink { table: &SinkTable { destroy: keep_sink, receive: receive::<1> } },
    Sink { table: &SinkTable { destroy: keep_sink, receive: receive::<2> } },
    Sink { table: &SinkTable { destroy: keep_sink, receive: receive::<3> } },
];

extern "system" fn keep_sink(this: *const Sink, _: u32) -> *const Sink {
    this
}

extern "system" fn receive<const EVENT: usize>(_: *const Sink, event: *const u8, _: *mut c_void) -> u32 {
    if !event.is_null() && WANTED.load(Ordering::Acquire) >> EVENT & 1 == 1 {
        guarded(|| {
            // SAFETY: Skyrim übergibt das zu dieser Quelle gehörende Ereignis und hält die Figuren darin fest.
            if let Some(fields) = unsafe { read_event(EVENT, event) } {
                push(Incoming::Event(EVENT, fields));
            }
        });
    }
    0
}

/// Liest die Felder nach den Strukturen TESDeathEvent, TESContainerChangedEvent, TESEquipEvent und TESActivateEvent.
unsafe fn read_event(event: usize, data: *const u8) -> Option<Vec<(&'static str, Value)>> {
    unsafe {
        let id = |offset: usize| match *data.add(offset).cast::<u32>() {
            0 => Value::None,
            id => Value::Form(id),
        };
        let reference = |offset: usize| match *data.add(offset).cast::<*const u8>() {
            form if form.is_null() => Value::None,
            form => Value::Form(*form.add(0x14).cast::<u32>()),
        };
        Some(match event {
            // Das Ereignis kommt zweimal: beim Sterben und danach. Gemeldet wird nur das zweite.
            0 if *data.add(0x10) == 0 => return None,
            0 => vec![("victim", reference(0)), ("killer", reference(8))],
            1 => vec![("from", id(0)), ("to", id(4)), ("item", id(8)), ("count", Value::Int(*data.add(0xC).cast::<i32>()))],
            2 => vec![("actor", reference(0)), ("item", id(8)), ("equipped", Value::Bool(*data.add(0x12) != 0))],
            _ => vec![("target", reference(0)), ("actor", reference(8))],
        })
    }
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

    /// So war es im echten Spiel: Geladen wird in einem Thread, gespielt in einem anderen.
    #[test]
    fn scripts_start_whatever_thread_reports() {
        let folder = std::env::temp_dir().join(format!("nordcore-threads-{}", std::process::id()));
        let example = folder.join("mods/a");
        std::fs::create_dir_all(&example).unwrap();
        std::fs::write(example.join("mod.json"), r#"{"skmod":1,"id":"a","name":"A"}"#).unwrap();
        std::fs::write(example.join("main.lua"), r#"print("los") on("death", function() end)"#).unwrap();
        let log = || std::fs::read_to_string(folder.join("NordCore.log")).unwrap();
        let state = || std::fs::read_to_string(folder.join("NordCore.json")).unwrap();

        std::thread::scope(|scope| {
            scope.spawn(|| {
                let game = Rc::new(SkyrimGame { papyrus: unsafe { Papyrus::new(0, null_mut()) }, report: Report::create(&folder) });
                let host = Host::load(&folder.join("mods"), game.clone());
                let mut runtime = Runtime { host, game, playing: false, problem: None, saved: Vec::new() };
                runtime.save();
                *RUNTIME.lock().unwrap() = Some(Movable(runtime));
            }).join().unwrap();
            run_task(&TASK);
            assert!(state().contains("ready"));

            scope.spawn(|| send(NEW_GAME)).join().unwrap();
            run_task(&TASK);
            assert!(state().contains("running") && log().contains("a: los"));
            assert_eq!(1, WANTED.load(Ordering::Acquire));

            scope.spawn(|| send(BEFORE_LOAD)).join().unwrap();
            assert_eq!(0, WANTED.load(Ordering::Acquire));
            run_task(&TASK);
            scope.spawn(|| send(AFTER_LOAD)).join().unwrap();
            run_task(&TASK);
            assert_eq!(2, log().matches("a: los").count());
        });
        *RUNTIME.lock().unwrap() = None;
        let _ = std::fs::remove_dir_all(&folder);
    }
}
