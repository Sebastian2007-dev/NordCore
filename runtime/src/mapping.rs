//! Mappings: NordCores Namen für Stellen in SkyrimSE.exe.
//!
//! Skyrim nennt seine Funktionen nicht beim Namen, und mit jedem Update liegen sie woanders. Die Address Library gibt jeder
//! Stelle eine Nummer, die über Updates hinweg gleich bleibt. Für 1.7.104 stehen die Adressen fest hier. In neueren Versionen
//! kommen sie aus der Address Library, gelten aber nur, wenn an jeder Stelle noch derselbe Programmcode steht.

use std::ffi::c_void;
use std::path::Path;

/// Skyrim 1.7.104, so gepackt wie in skse_version.h.
pub const KNOWN_GAME: u32 = 0x0107_0680;

struct Mapping {
    name: &'static str,
    id: usize,
    known: usize,
    /// Der Anfang der Funktion. `??` steht für Verweise, die sich mit jedem Update ändern. Leer bei Daten.
    code: &'static str,
}

macro_rules! mappings {
    ($($field:ident = $id:literal, $known:literal, $code:literal;)*) => {
        /// Fertige Adressen im laufenden Spiel.
        #[derive(Clone, Debug, PartialEq)]
        pub struct Addresses { $(pub $field: usize,)* }

        const MAPPINGS: &[Mapping] = &[$(Mapping { name: stringify!($field), id: $id, known: $known, code: $code },)*];

        impl Addresses {
            fn build(mut find: impl FnMut(&Mapping) -> Result<usize, String>) -> Result<Self, String> {
                let mut next = MAPPINGS.iter();
                Ok(Self { $($field: find(next.next().expect(stringify!($field)))?,)* })
            }
        }
    };
}

mappings! {
    events = 14298, 0x1DA8F0, "40 53 48 83 EC 30 48 C7 44 24 20 FE FF FF FF 8B 0D ?? ?? ?? ?? 65 48 8B 04 25 58 00 00 00";
    lookup_form = 14617, 0x1E5860, "40 57 48 83 EC 30 48 C7 44 24 20 FE FF FF FF 48 89 5C 24 40 48 89 74 24 58 8B F9 48 8D 35";
    add_sink = 35182, 0x5EB480, "48 85 D2 0F 84 ?? ?? ?? ?? 48 89 54 24 10 57 48 83 EC 40 48 C7 44 24 30 FE FF FF FF 48 89 5C 24 50";
    resize_arguments = 53915, 0x9D5630, "41 56 48 83 EC 40 48 C7 44 24 30 FE FF FF FF 48 89 5C 24 50 48 89 6C 24 58 48 89 74 24 60";
    string_create = 69161, 0xEB0F90, "40 53 48 83 EC 20 48 C7 01 00 00 00 00 48 8B D9 48 85 D2 0F 84 ?? ?? ?? ?? 44 0F BE 0A 45 33 C0";
    string_release = 69192, 0xEB2360, "48 89 4C 24 08 55 56 57 41 54 41 55 41 56 41 57 48 83 EC 30 48 C7 44 24 20 FE FF FF FF";
    bind_object = 104184, 0x1489B40, "40 57 48 83 EC 30 48 C7 44 24 20 FE FF FF FF 48 89 5C 24 48 44 8B 0D ?? ?? ?? ?? 65 48 8B 04 25";
    value_destroy = 104296, 0x1491A00, "48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 20 65 48 8B 04 25 58 00 00 00 48 8B F9 8B 15";
    find_static = 104311, 0x1492470, "4C 89 74 24 20 41 57 48 83 EC 20 8B 41 20 4D 8B F0 83 E0 03 4C 8B FA 83 F8 03 0F 84";
    find_method = 104847, 0x14B9750, "48 8B C4 48 89 50 10 48 89 48 08 55 56 57 41 54 41 55 41 56 41 57 48 83 EC 40 48 C7 40 C0";
    vm_table = 252631, 0x1B299E8, "";
    data_handler = 400269, 0x219DED8, "";
    skyrim_vm = 400475, 0x21A36E0, "";
}

/// Eine Stelle, an der Skyrim eine Funktion aufruft und an der sich NordCore ohne SKSE dazwischenschaltet.
struct Call {
    /// Die Funktion, in der der Aufruf steht, und sein Abstand vom Anfang.
    caller: (usize, usize),
    at: usize,
    target: (usize, usize),
}

impl Call {
    unsafe fn find(&self, base: usize, module: &Module, place: &dyn Fn((usize, usize)) -> Option<usize>) -> Option<CallSite> {
        let (at, target) = (place(self.caller)? + self.at, place(self.target)?);
        // SAFETY: `contains` hält das Lesen innerhalb des Programms.
        (module.contains(at, 5) && unsafe { call_target(base + at) } == Some(base + target)).then_some(CallSite { at: base + at, target: base + target })
    }
}

/// In der Reihenfolge von `engine::HANDLERS`.
const CALLS: [Call; 8] = [
    // Aufträge des Hauptthreads, einmal je Bild und einmal im Ladebildschirm.
    Call { caller: (36564, 0x658870), at: 0xBAE, target: (36891, 0x667270) },
    Call { caller: (36588, 0x65A3C0), at: 0x1C, target: (36891, 0x667270) },
    // Der letzte Schritt nach dem Laden aller Plugins.
    Call { caller: (36553, 0x655580), at: 0x3F7, target: (13766, 0x1C2170) },
    Call { caller: (35727, 0x6227F0), at: 0x2B3, target: (35599, 0x618260) },
    Call { caller: (442580, 0x627DE0), at: 0x34F, target: (35600, 0x618970) },
    Call { caller: (52118, 0x959160), at: 0x59, target: (25003, 0x3D0CB0) },
    // Löschen eines Spielstands, im Menü und von selbst.
    Call { caller: (35533, 0x6145C0), at: 0x77, target: (35726, 0x622780) },
    Call { caller: (35535, 0x614690), at: 0x17, target: (35726, 0x622780) },
];
pub const CALL_COUNT: usize = CALLS.len();

/// Ein geprüfter Aufruf im laufenden Spiel: wo er steht und wohin er führt.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct CallSite {
    pub at: usize,
    pub target: usize,
}

impl CallSite {
    /// Findet alle Aufrufe. Steht an einer Stelle etwas anderes, gibt es gar keinen, denn halb eingebaut wäre schlimmer.
    ///
    /// # Safety
    /// `base` muss das geladene SkyrimSE.exe in dieser Version sein.
    pub unsafe fn find(base: usize, game: u32, plugins: &Path) -> Result<[Self; CALL_COUNT], String> {
        // SAFETY: wie oben.
        let module = unsafe { Module::read(base) }.ok_or(UNREADABLE)?;
        let bytes = if game == KNOWN_GAME { Vec::new() } else { read_library(game, plugins)? };
        let library = if game == KNOWN_GAME { None } else { Some(Library::read(&bytes, game).ok_or(WRONG_LIBRARY)?) };
        let place = |(id, known)| library.as_ref().map_or(Some(known), |library| library.offset(id));
        let mut sites = [Self { at: 0, target: 0 }; CALL_COUNT];
        for (call, site) in CALLS.iter().zip(&mut sites) {
            // SAFETY: `module` ist das Programm bei `base`.
            *site = unsafe { call.find(base, &module, &place) }.ok_or_else(|| unknown(&format!("Aufruf {}", call.caller.0)))?;
        }
        Ok(sites)
    }
}

/// Der letzte Schritt am 3D-Bild. Danach zeichnet Skyrim nur noch Menüs und Anzeigen darüber.
const PICTURE_CALL: Call = Call { caller: (36559, 0x656E60), at: 0xA71, target: (107148, 0x153AC00) };
const RENDERER: (usize, usize) = (411347, 0x3330188);
const CONTEXT: (usize, usize) = (411391, 0x3331F30);
const CAMERA: (usize, usize) = (403513, 0x3230740);

/// Was Bildeffekte vom Spiel brauchen.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Picture {
    pub site: CallSite,
    /// Hier stehen Zeiger auf Skyrims Zeichendaten, auf den ID3D11DeviceContext und auf die Kamera der Welt.
    pub renderer: usize,
    pub context: usize,
    pub camera: usize,
}

impl Picture {
    /// # Safety
    /// `base` muss das geladene SkyrimSE.exe in dieser Version sein.
    pub unsafe fn find(base: usize, game: u32, plugins: &Path) -> Result<Self, String> {
        // SAFETY: wie oben.
        let module = unsafe { Module::read(base) }.ok_or(UNREADABLE)?;
        let bytes = if game == KNOWN_GAME { Vec::new() } else { read_library(game, plugins)? };
        let library = if game == KNOWN_GAME { None } else { Some(Library::read(&bytes, game).ok_or(WRONG_LIBRARY)?) };
        let place = |(id, known)| library.as_ref().map_or(Some(known), |library| library.offset(id));
        let data = |found| place(found).filter(|&offset| module.contains(offset, 8)).map(|offset| base + offset);
        // SAFETY: `module` ist das Programm bei `base`.
        let site = unsafe { PICTURE_CALL.find(base, &module, &place) };
        site.zip(data(RENDERER)).zip(data(CONTEXT)).zip(data(CAMERA))
            .map(|(((site, renderer), context), camera)| Self { site, renderer, context, camera })
            .ok_or_else(|| "NordCore kennt diese Skyrim-Version noch nicht und zeigt deshalb keine Bildeffekte.".into())
    }
}

/// Wohin ein Aufruf führt (E8 und der Abstand zur nächsten Anweisung).
pub unsafe fn call_target(at: usize) -> Option<usize> {
    unsafe { (*(at as *const u8) == 0xE8).then(|| (at + 5).wrapping_add_signed((at as *const u8).add(1).cast::<i32>().read_unaligned() as isize)) }
}

const UNREADABLE: &str = "SkyrimSE.exe ist nicht lesbar.";
const WRONG_LIBRARY: &str = "Die Address Library passt nicht zu dieser Skyrim-Version.";

fn unknown(place: &str) -> String {
    format!("NordCore kennt diese Skyrim-Version noch nicht und führt deshalb keine Skripte aus ({place}).")
}

fn read_library(game: u32, plugins: &Path) -> Result<Vec<u8>, String> {
    std::fs::read(plugins.join(library_name(game))).map_err(|_| "Für diese Skyrim-Version braucht NordCore die passende Address Library. Sie fehlt.".to_string())
}

/// Welche Funktion in 1.7.104 an welchem Platz einer Funktionstabelle steht. Verschieben sich Plätze, fällt es hier auf.
const VM_SLOTS: [(usize, usize); 9] =
    [(0x09, 104775), (0x0A, 104774), (0x0D, 104778), (0x15, 104784), (0x1C, 104792), (0x26, 104802), (0x27, 104804), (0x2D, 104810), (0x2F, 104812)];
const HANDLE_POLICY_TABLE: usize = 216935;
const HANDLE_SLOTS: [(usize, usize); 3] = [(1, 53505), (2, 53506), (4, 53508)];
const SCRIPT_FUNCTION_TABLE: usize = 252888;
const SCRIPT_FUNCTION_SLOTS: [(usize, usize); 2] = [(5, 105456), (6, 105457)];
const NATIVE_FUNCTION_TABLE: usize = 252545;
const NATIVE_FUNCTION_SLOTS: [(usize, usize); 2] = [(5, 104636), (6, 104637)];

impl Addresses {
    /// Die Adressen für 1.7.104.
    pub fn known(base: usize) -> Self {
        Self::build(|mapping| Ok(base + mapping.known)).expect("feste Adressen")
    }

    /// Die Adressen für das laufende Spiel.
    ///
    /// # Safety
    /// `base` muss das geladene SkyrimSE.exe in dieser Version sein und `vm` die Papyrus-VM, die SKSE übergeben hat. Ohne SKSE ist sie null.
    pub unsafe fn find(base: usize, game: u32, vm: *const c_void, plugins: &Path) -> Result<Self, String> {
        if game == KNOWN_GAME {
            return Ok(Self::known(base));
        }
        let bytes = read_library(game, plugins)?;
        let library = Library::read(&bytes, game).ok_or(WRONG_LIBRARY)?;
        // SAFETY: Alle Stellen liegen laut `Module` innerhalb des geladenen Programms.
        unsafe { Self::check(&Module::read(base).ok_or(UNREADABLE)?, &library, vm) }.map_err(|name| unknown(&name))
    }

    unsafe fn check(module: &Module, library: &Library, vm: *const c_void) -> Result<Self, String> {
        unsafe {
            let result = Self::build(|mapping| {
                let offset = library.offset(mapping.id).filter(|&offset| module.has_code(offset, mapping.code));
                offset.map(|offset| module.base + offset).ok_or_else(|| mapping.name.into())
            })?;
            let table = |id: usize| library.offset(id).filter(|&offset| module.contains(offset, 0x40)).map(|offset| (module.base + offset) as *const usize);
            for (name, table, slots) in [
                ("vm", if vm.is_null() { Some(result.vm_table as *const usize) } else { Some(*vm.cast::<*const usize>()) }, &VM_SLOTS[..]),
                ("handle_policy", table(HANDLE_POLICY_TABLE), &HANDLE_SLOTS),
                ("script_function", table(SCRIPT_FUNCTION_TABLE), &SCRIPT_FUNCTION_SLOTS),
                ("native_function", table(NATIVE_FUNCTION_TABLE), &NATIVE_FUNCTION_SLOTS),
            ] {
                let table = table.ok_or(name)?;
                for &(slot, id) in slots {
                    let target = *table.add(slot);
                    // Zeigt der Platz aus Skyrim heraus, hat ihn eine andere Erweiterung umgeleitet. Das ist erlaubt.
                    let inside = (module.base..module.base + module.size).contains(&target);
                    if inside && library.offset(id) != Some(target - module.base) {
                        return Err(format!("{name} {slot:#x}"));
                    }
                }
            }
            Ok(result)
        }
    }
}

fn library_name(game: u32) -> String {
    format!("versionlib-{}-{}-{}-{}.bin", game >> 24, game >> 16 & 0xFF, game >> 4 & 0xFFF, game & 0xF)
}

/// Eine Datei der Address Library im Format 5: Kopf, dann zu jeder Nummer der Abstand vom Anfang des Programms.
struct Library<'a>(&'a [u8]);

impl<'a> Library<'a> {
    const HEAD: usize = 96;

    fn read(bytes: &'a [u8], game: u32) -> Option<Self> {
        let number = |at: usize| Some(u32::from_le_bytes(bytes.get(at..at + 4)?.try_into().ok()?));
        let version = [game >> 24, game >> 16 & 0xFF, game >> 4 & 0xFFF, game & 0xF];
        let fits = number(0)? == 5 && (0..4).all(|part| number(4 + part * 4) == Some(version[part]))
            && number(92)? as usize == (bytes.len() - Self::HEAD) / 4;
        fits.then(|| Self(&bytes[Self::HEAD..]))
    }

    fn offset(&self, id: usize) -> Option<usize> {
        let entry = self.0.get(id * 4..id * 4 + 4)?;
        Some(u32::from_le_bytes(entry.try_into().ok()?) as usize).filter(|&offset| offset != 0)
    }
}

struct Module {
    base: usize,
    size: usize,
}

impl Module {
    /// Liest die Größe aus dem Kopf des geladenen Programms.
    unsafe fn read(base: usize) -> Option<Self> {
        unsafe {
            let head = base + ((base + 0x3C) as *const u32).read_unaligned() as usize;
            ((head as *const u32).read_unaligned() == u32::from_le_bytes(*b"PE\0\0"))
                .then(|| Self { base, size: ((head + 0x50) as *const u32).read_unaligned() as usize })
        }
    }

    fn contains(&self, offset: usize, length: usize) -> bool {
        offset.checked_add(length).is_some_and(|end| end <= self.size)
    }

    unsafe fn has_code(&self, offset: usize, code: &str) -> bool {
        self.contains(offset, 0x40) && code.split_whitespace().enumerate().all(|(index, part)| {
            u8::from_str_radix(part, 16).map_or(part == "??", |byte| byte == unsafe { *((self.base + offset + index) as *const u8) })
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const NEXT_GAME: u32 = 0x0107_0690;
    const SIZE: usize = 0x20_0000;
    const MOVED: usize = 0x100;

    /// Ein nachgebautes Update: gleicher Code, aber alles an anderen Stellen.
    struct Update {
        image: Vec<u8>,
        offsets: Vec<u32>,
        vm: Box<usize>,
    }

    impl Update {
        fn new() -> Self {
            let mut update = Self { image: vec![0; SIZE], offsets: vec![0; 400_500], vm: Box::new(0) };
            update.image[0x3C] = 0x80;
            update.image[0x80..0x84].copy_from_slice(b"PE\0\0");
            update.image[0xD0..0xD4].copy_from_slice(&(SIZE as u32).to_le_bytes());
            for (index, mapping) in MAPPINGS.iter().enumerate() {
                let offset = place_of(index);
                update.offsets[mapping.id] = offset as u32;
                for (at, part) in mapping.code.split_whitespace().enumerate() {
                    update.image[offset + at] = u8::from_str_radix(part, 16).unwrap_or(0x77);
                }
            }
            let mut next = 0x10_0000;
            for (table, slots) in [(1, &VM_SLOTS[..]), (HANDLE_POLICY_TABLE, &HANDLE_SLOTS), (SCRIPT_FUNCTION_TABLE, &SCRIPT_FUNCTION_SLOTS),
                (NATIVE_FUNCTION_TABLE, &NATIVE_FUNCTION_SLOTS)] {
                update.offsets[table] = next as u32;
                for &(slot, id) in slots {
                    update.offsets[id] = (0x8000 + id % 0x1000 * 0x10) as u32;
                    update.set_slot(table, slot, update.offsets[id] as usize + update.base());
                }
                next += 0x1000;
            }
            *update.vm = update.base() + update.offsets[1] as usize;
            update
        }

        fn base(&self) -> usize {
            self.image.as_ptr() as usize
        }

        fn set_slot(&mut self, table: usize, slot: usize, target: usize) {
            let at = self.offsets[table] as usize + slot * 8;
            self.image[at..at + 8].copy_from_slice(&target.to_le_bytes());
        }

        fn library(&self, game: u32) -> Vec<u8> {
            let mut bytes = vec![0; Library::HEAD];
            for (at, value) in [(0, 5), (4, game >> 24), (8, game >> 16 & 0xFF), (12, game >> 4 & 0xFFF), (16, game & 0xF), (92, self.offsets.len() as u32)] {
                bytes[at..at + 4].copy_from_slice(&value.to_le_bytes());
            }
            bytes.extend(self.offsets.iter().flat_map(|offset| offset.to_le_bytes()));
            bytes
        }

        fn calls(&mut self) {
            for (index, call) in CALLS.iter().enumerate() {
                let (caller, target) = (0x4_0000 + index * 0x1000, 0x5_0000 + call.target.0 % 0x1000 * 0x10);
                (self.offsets[call.caller.0], self.offsets[call.target.0]) = (caller as u32, target as u32);
                let at = caller + call.at;
                self.image[at] = 0xE8;
                self.image[at + 1..at + 5].copy_from_slice(&((target as i32) - (at as i32 + 5)).to_le_bytes());
            }
        }

        fn check(&self) -> Result<Addresses, String> {
            let bytes = self.library(NEXT_GAME);
            let library = Library::read(&bytes, NEXT_GAME).unwrap();
            unsafe { Addresses::check(&Module::read(self.base()).unwrap(), &library, (&raw const *self.vm).cast()) }
        }
    }

    fn place_of(index: usize) -> usize {
        0x1000 + index * MOVED
    }

    #[test]
    fn calls_are_found_after_an_update_or_refused_together() {
        let folder = std::env::temp_dir().join(format!("nordcore-calls-{}", std::process::id()));
        std::fs::create_dir_all(&folder).unwrap();
        let mut update = Update { image: vec![0; SIZE], offsets: vec![0; 442_600], vm: Box::new(0) };
        update.image[0x3C] = 0x80;
        update.image[0x80..0x84].copy_from_slice(b"PE\0\0");
        update.image[0xD0..0xD4].copy_from_slice(&(SIZE as u32).to_le_bytes());
        update.calls();
        std::fs::write(folder.join(library_name(NEXT_GAME)), update.library(NEXT_GAME)).unwrap();
        let sites = unsafe { CallSite::find(update.base(), NEXT_GAME, &folder) }.unwrap();
        assert_eq!(update.base() + 0x4_0000 + 0xBAE, sites[0].at);
        assert_eq!(sites[0].target, sites[1].target);
        assert_ne!(sites[0].target, sites[2].target);

        update.image[0x4_7000 + 0x17] = 0xE9;
        assert!(unsafe { CallSite::find(update.base(), NEXT_GAME, &folder) }.unwrap_err().contains("35535"));
        std::fs::remove_dir_all(&folder).unwrap();
    }

    #[test]
    fn update_that_only_moves_code_keeps_working() {
        let mut update = Update::new();
        let found = update.check().unwrap();
        assert_eq!((update.base() + 0x1000, update.base() + 0x1000 + MOVED), (found.events, found.lookup_form));
        // Eine andere Erweiterung darf Plätze umleiten.
        update.set_slot(1, 0x26, 0x10);
        assert_eq!(Ok(found), update.check());
    }

    #[test]
    fn changed_code_or_slots_are_refused() {
        let mut update = Update::new();
        update.image[0x1000 + MOVED] ^= 1;
        assert_eq!(Err("lookup_form".to_string()), update.check());

        let mut update = Update::new();
        let other = update.base() + 0x9000;
        update.set_slot(1, 0x26, other);
        assert_eq!(Err("vm 0x26".to_string()), update.check());

        let mut update = Update::new();
        update.offsets[14298] = 0;
        assert_eq!(Err("events".to_string()), update.check());
        update.offsets[14298] = u32::MAX;
        assert_eq!(Err("events".to_string()), update.check());
    }

    #[test]
    fn only_the_right_library_counts() {
        let update = Update::new();
        let bytes = update.library(NEXT_GAME);
        assert!(Library::read(&bytes, KNOWN_GAME).is_none());
        assert!(Library::read(&bytes[..bytes.len() - 4], NEXT_GAME).is_none());
        assert!(Library::read(&bytes[..10], NEXT_GAME).is_none());
        assert_eq!("versionlib-1-7-104-0.bin", library_name(KNOWN_GAME));
        let missing = unsafe { Addresses::find(update.base(), NEXT_GAME, std::ptr::null(), Path::new("gibt-es-nicht")) };
        assert!(missing.unwrap_err().contains("Address Library"));
    }

    /// Vergleicht die Tabelle mit dem installierten Spiel, falls NORDCORE_GAME auf seinen Ordner zeigt.
    #[test]
    fn table_matches_the_installed_game() {
        let Some(game) = std::env::var_os("NORDCORE_GAME") else { return };
        let bytes = std::fs::read(Path::new(&game).join("Data/SKSE/Plugins").join(library_name(KNOWN_GAME))).unwrap();
        let program = std::fs::read(Path::new(&game).join("SkyrimSE.exe")).unwrap();
        let library = Library::read(&bytes, KNOWN_GAME).unwrap();
        for mapping in MAPPINGS {
            assert_eq!(Some(mapping.known), library.offset(mapping.id), "{}", mapping.name);
            // In der Datei liegt der Programmcode 0xC00 Bytes weiter vorn als im Speicher.
            let module = Module { base: program.as_ptr() as usize, size: program.len() };
            assert!(mapping.code.is_empty() || unsafe { module.has_code(mapping.known - 0xC00, mapping.code) }, "{}", mapping.name);
        }
        for (id, known) in [RENDERER, CONTEXT, CAMERA] {
            assert_eq!(Some(known), library.offset(id));
        }
        for Call { caller, at, target } in CALLS.into_iter().chain([PICTURE_CALL]) {
            assert_eq!((Some(caller.1), Some(target.1)), (library.offset(caller.0), library.offset(target.0)));
            let found = unsafe { call_target(program.as_ptr() as usize + caller.1 + at - 0xC00) };
            assert_eq!(Some(program.as_ptr() as usize + target.1 - 0xC00), found, "{}", caller.0);
        }
    }
}
