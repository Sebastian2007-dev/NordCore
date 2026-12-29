//! Der eigene Weg ins Spiel, ohne SKSE.
//!
//! NordCore startet Skyrim angehalten, lädt diese DLL hinein und lässt es dann weiterlaufen. Bevor Skyrims eigener Code
//! beginnt, schaltet sich NordCore an acht Aufrufen dazwischen (`mapping::CALLS`). Mehr am Programm ändert es nicht.
//! Mit SKSE bleibt das alles aus, dann meldet SKSE dieselben Dinge.

use crate::mapping::{CALL_COUNT, CallSite};
use crate::plugin::{self, Message};
use std::ffi::{CStr, c_char, c_void};
use std::sync::atomic::{AtomicBool, AtomicUsize, Ordering};

/// Setzt NordCore beim Start des Spiels. Ohne sie tut die DLL beim Laden nichts.
const START: &str = "NORDCORE_START";

static ACTIVE: AtomicBool = AtomicBool::new(false);
static STARTED: AtomicBool = AtomicBool::new(false);
static FIRST: AtomicUsize = AtomicUsize::new(0);
static TARGETS: [AtomicUsize; CALL_COUNT] = [const { AtomicUsize::new(0) }; CALL_COUNT];

/// Ob NordCore das Spiel selbst gestartet hat.
pub fn is_active() -> bool {
    ACTIVE.load(Ordering::Acquire)
}

const ATTACH: u32 = 1;

/// # Safety
/// Wird nur von Windows aufgerufen.
#[unsafe(no_mangle)]
#[allow(non_snake_case)]
pub unsafe extern "system" fn DllMain(_: *mut c_void, reason: u32, _: *mut c_void) -> i32 {
    if reason == ATTACH && std::env::var_os(START).is_some_and(|value| value == "1") {
        // SAFETY: Das Programm selbst ist hier geladen, sein Code läuft noch nicht. Scheitert es, startet NordCore das Spiel nicht.
        return i32::from(std::panic::catch_unwind(|| unsafe { arm() }).unwrap_or(false));
    }
    1
}

/// Das Programm von Steam packt sich beim Start erst selbst aus. Deshalb wartet NordCore, bis Skyrim seine Laufzeitumgebung vorbereitet.
unsafe fn arm() -> bool {
    unsafe {
        let Some(slot) = import(plugin::program_base(), "_initterm_e") else { return false };
        FIRST.store(*slot, Ordering::Release);
        ACTIVE.store(true, Ordering::Release);
        write(slot as usize, &(on_first_code as *const () as usize).to_le_bytes())
    }
}

extern "system" fn on_first_code(first: *const c_void, last: *const c_void) -> i32 {
    if !STARTED.swap(true, Ordering::AcqRel) {
        plugin::guarded(|| plugin::start_without_skse(install));
    }
    // SAFETY: Die Funktion, die hier vorher eingetragen war.
    unsafe {
        let original: extern "system" fn(*const c_void, *const c_void) -> i32 = std::mem::transmute(FIRST.load(Ordering::Acquire));
        original(first, last)
    }
}

/// Die eigenen Funktionen, in der Reihenfolge von `mapping::CALLS`.
static HANDLERS: [fn() -> usize; CALL_COUNT] = [
    || tasks::<0> as *const () as usize, || tasks::<1> as *const () as usize, || data as *const () as usize, || save as *const () as usize,
    || load as *const () as usize, || new_game as *const () as usize, || delete::<6> as *const () as usize, || delete::<7> as *const () as usize,
];

const FAILED: &str = "NordCore konnte sich nicht in Skyrim einklinken. Skripte laufen deshalb nicht.";

/// # Safety
/// Die Stellen müssen geprüfte Aufrufe sein, die gerade niemand ausführt.
unsafe fn install(sites: &[CallSite; CALL_COUNT]) -> Result<(), String> {
    unsafe {
        sites.iter().zip(&TARGETS).for_each(|(site, target)| target.store(site.target, Ordering::Release));
        let jumps = jumps(sites[0].at, &HANDLERS.map(|handler| handler())).ok_or(FAILED)?;
        for (index, site) in sites.iter().enumerate() {
            if !redirect(site.at, jumps + index * JUMP) {
                // Alles oder nichts: Was schon umgeleitet ist, zeigt wieder auf das Original.
                sites[..index].iter().for_each(|site| _ = redirect(site.at, site.target));
                return Err(FAILED.into());
            }
        }
        Ok(())
    }
}

/// Leitet einen einzelnen Aufruf um, auch während das Spiel läuft.
///
/// # Safety
/// `site` muss ein geprüfter Aufruf sein und `handler` zu ihm passen. Der Abstand darin darf keine 8-Byte-Grenze überschreiten.
pub unsafe fn hook(site: CallSite, handler: usize) -> bool {
    unsafe { jumps(site.at, &[handler]).is_some_and(|jump| redirect(site.at, jump)) }
}

/// Ein Aufruf reicht nur 2 GB weit, die DLL liegt oft weiter weg. Dazwischen steht deshalb je ein Sprung: jmp [rip+0].
unsafe fn jumps(place: usize, handlers: &[usize]) -> Option<usize> {
    unsafe {
        let jumps = near(place)?;
        for (index, handler) in handlers.iter().enumerate() {
            let jump = jumps + index * JUMP;
            (jump as *mut [u8; 6]).write([0xFF, 0x25, 0, 0, 0, 0]);
            ((jump + 6) as *mut usize).write_unaligned(*handler);
        }
        (VirtualProtect(jumps as *mut c_void, JUMP * handlers.len(), EXECUTE_READ, &mut 0) != 0).then_some(jumps)
    }
}

const JUMP: usize = 16;

unsafe fn redirect(at: usize, target: usize) -> bool {
    let Ok(distance) = i32::try_from(target as isize - (at as isize + 5)) else { return false };
    unsafe {
        let (place, mut before) = ((at + 1) as *mut i32, 0);
        if VirtualProtect(place.cast(), 4, EXECUTE_READ_WRITE, &mut before) == 0 {
            return false;
        }
        // In einem Zug, damit ein anderer Thread nie einen halben Abstand sieht.
        place.write_unaligned(distance);
        VirtualProtect(place.cast(), 4, before, &mut before);
        FlushInstructionCache(GetCurrentProcess(), place.cast(), 4);
        true
    }
}

pub unsafe fn write(at: usize, bytes: &[u8]) -> bool {
    unsafe {
        let mut before = 0;
        if VirtualProtect(at as *mut c_void, bytes.len(), EXECUTE_READ_WRITE, &mut before) == 0 {
            return false;
        }
        std::ptr::copy_nonoverlapping(bytes.as_ptr(), at as *mut u8, bytes.len());
        VirtualProtect(at as *mut c_void, bytes.len(), before, &mut before);
        FlushInstructionCache(GetCurrentProcess(), at as *const c_void, bytes.len());
        true
    }
}

/// Eine freie Speicherseite, die von `place` aus erreichbar ist.
unsafe fn near(place: usize) -> Option<usize> {
    const STEP: usize = 0x1_0000;
    const REACH: usize = 0x7000_0000;
    let place = place & !(STEP - 1);
    (1..REACH / STEP).flat_map(|step| [place.checked_sub(step * STEP), place.checked_add(step * STEP)]).flatten().find_map(|at| {
        // SAFETY: Windows vergibt nur, was frei ist.
        let page = unsafe { VirtualAlloc(at as *mut c_void, 0x1000, COMMIT_RESERVE, READ_WRITE) };
        (!page.is_null()).then_some(page as usize)
    })
}

/// Wo im Programm die Adresse einer Funktion aus einer anderen DLL steht.
pub unsafe fn import(base: usize, name: &str) -> Option<*mut usize> {
    unsafe {
        let number = |at: usize| (at as *const u32).read_unaligned() as usize;
        let head = base + number(base + 0x3C);
        let mut library = base + Some(number(head + 0x90)).filter(|&table| table != 0)?;
        while number(library + 0x10) != 0 {
            let mut names = (base + Some(number(library)).filter(|&names| names != 0)?) as *const usize;
            let mut slot = (base + number(library + 0x10)) as *mut usize;
            while *names != 0 {
                // Das oberste Bit steht für eine Nummer statt eines Namens.
                if *names >> 63 == 0 && CStr::from_ptr((base + *names + 2) as *const c_char).to_bytes() == name.as_bytes() {
                    return Some(slot);
                }
                (names, slot) = (names.add(1), slot.add(1));
            }
            library += 0x14;
        }
        None
    }
}

macro_rules! original {
    ($index:expr, fn($($kind:ty),*) -> $result:ty, $($arg:expr),*) => {{
        // SAFETY: Das Ziel des ersetzten Aufrufs, mit genau den Werten, die Skyrim übergeben hat.
        let function: extern "system" fn($($kind),*) -> $result = unsafe { std::mem::transmute(TARGETS[$index].load(Ordering::Acquire)) };
        function($($arg),*)
    }};
}

extern "system" fn tasks<const INDEX: usize>(this: *mut c_void) -> usize {
    let result = original!(INDEX, fn(*mut c_void) -> usize, this);
    plugin::run_waiting();
    result
}

extern "system" fn data(this: *mut c_void) -> usize {
    let result = original!(2, fn(*mut c_void) -> usize, this);
    plugin::tell(Message::DataLoaded);
    result
}

extern "system" fn save(this: *mut c_void, state: *const u8) -> usize {
    plugin::tell(Message::Save(unsafe { name_in(state) }));
    original!(3, fn(*mut c_void, *const u8) -> usize, this, state)
}

extern "system" fn load(this: *mut c_void, state: *const u8, a: u32, b: u32, c: *mut c_void, d: u8) -> u8 {
    plugin::tell(Message::BeforeLoad(unsafe { name_in(state) }));
    let loaded = original!(4, fn(*mut c_void, *const u8, u32, u32, *mut c_void, u8) -> u8, this, state, a, b, c, d);
    plugin::tell(Message::AfterLoad(loaded != 0));
    loaded
}

extern "system" fn new_game(quest: *mut c_void, a: *mut u8, b: u8) -> u8 {
    let result = original!(5, fn(*mut c_void, *mut u8, u8) -> u8, quest, a, b);
    plugin::tell(Message::NewGame);
    result
}

extern "system" fn delete<const INDEX: usize>(this: *mut c_void, name: *const c_char, kind: u32) -> usize {
    plugin::tell(Message::Delete(unsafe { text(name) }));
    original!(INDEX, fn(*mut c_void, *const c_char, u32) -> usize, this, name, kind)
}

/// Der Name des Spielstands, um den es gerade geht.
unsafe fn name_in(state: *const u8) -> Vec<u8> {
    if state.is_null() { Vec::new() } else { unsafe { text(*state.add(0xBB0).cast()) } }
}

unsafe fn text(text: *const c_char) -> Vec<u8> {
    if text.is_null() { Vec::new() } else { unsafe { CStr::from_ptr(text) }.to_bytes().to_vec() }
}

const EXECUTE_READ: u32 = 0x20;
const EXECUTE_READ_WRITE: u32 = 0x40;
const READ_WRITE: u32 = 4;
const COMMIT_RESERVE: u32 = 0x3000;

#[link(name = "kernel32")]
unsafe extern "system" {
    fn VirtualProtect(place: *mut c_void, length: usize, protection: u32, before: *mut u32) -> i32;
    fn VirtualAlloc(place: *mut c_void, length: usize, kind: u32, protection: u32) -> *mut c_void;
    fn FlushInstructionCache(process: *mut c_void, place: *const c_void, length: usize) -> i32;
    fn GetCurrentProcess() -> *mut c_void;
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Ein Aufruf in frisch angelegtem Code. Sein Ziel liefert den ersten Wert um 40 erhöht zurück.
    #[test]
    fn redirected_call_reaches_our_function_and_the_original() {
        extern "system" fn own(this: *mut c_void) -> usize {
            original!(0, fn(*mut c_void) -> usize, this) + 2
        }
        unsafe {
            let code = near(own as *const () as usize).unwrap();
            // sub rsp,28h; call Ziel; add rsp,28h; ret
            assert!(write(code, &[0x48, 0x83, 0xEC, 0x28, 0xE8, 0x17, 0, 0, 0, 0x48, 0x83, 0xC4, 0x28, 0xC3]));
            // Ziel: lea rax,[rcx+28h]; ret
            let (call, target) = (code + 4, code + 0x20);
            assert!(write(target, &[0x48, 0x8D, 0x41, 40, 0xC3]));
            let mut before = 0;
            assert_ne!(0, VirtualProtect(code as *mut c_void, 0x1000, EXECUTE_READ, &mut before));
            let run: extern "system" fn(usize) -> usize = std::mem::transmute(code);
            assert_eq!(41, run(1));
            assert_eq!(Some(target), crate::mapping::call_target(call));

            TARGETS[0].store(target, Ordering::Release);
            assert!(hook(CallSite { at: call, target }, own as *const () as usize));
            assert_eq!(43, run(1));
            assert!(redirect(call, target));
            assert_eq!(41, run(1));
            assert!(!redirect(call, call.wrapping_add(0x1_0000_0000)));
        }
    }

    #[test]
    fn imports_are_found_by_name() {
        extern "system" fn unused() {}
        let base = plugin::program_base();
        let slot = unsafe { import(base, "VirtualProtect") }.expect("steht in jedem Programm mit dieser DLL");
        assert_ne!(unused as *const () as usize, unsafe { *slot });
        assert!(unsafe { *slot } != 0);
        assert!(unsafe { import(base, "GibtEsNicht") }.is_none());
    }
}
