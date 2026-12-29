//! Die Brücke zu Skyrims Skriptsprache Papyrus. Über sie sind alle Papyrus-Funktionen erreichbar, deshalb braucht
//! NordCore nur wenige feste Adressen. Alles hier läuft im Hauptthread des Spiels, außer `Reply`.
//!
//! Strukturen: SKSE 2.3.1 und CommonLibSSE, geprüft am Programmcode von SkyrimSE.exe 1.7.104. Adressen: `mapping`.

use crate::events::Event;
use crate::mapping::Addresses;
use crate::mods::{Kind, Target, Value};
use std::ffi::{CStr, CString, c_char, c_void};
use std::ptr::null_mut;
use std::sync::atomic::{AtomicU32, Ordering, fence};

type Ptr = *mut c_void;

/// Plätze in den Funktionstabellen.
mod slot {
    pub const TYPE_BY_NAME: usize = 0x09;
    pub const TYPE_BY_ID: usize = 0x0A;
    pub const ID_OF_TYPE: usize = 0x0D;
    pub const CREATE_OBJECT: usize = 0x15;
    pub const FIND_OBJECT: usize = 0x1C;
    pub const CALL_STATIC: usize = 0x26;
    pub const CALL_METHOD: usize = 0x27;
    pub const HANDLE_POLICY: usize = 0x2D;
    pub const BIND_POLICY: usize = 0x2F;
    pub const PARAMETER_COUNT: usize = 5;
    pub const PARAMETER: usize = 6;
    pub const HANDLE_IS_TYPE: usize = 1;
    pub const HANDLE_IS_AVAILABLE: usize = 2;
    pub const HANDLE_FOR: usize = 4;
}

const TYPE_OBJECT: u64 = 1;
const TYPE_STRING: u64 = 2;
const TYPE_INT: u64 = 3;
const TYPE_FLOAT: u64 = 4;
const TYPE_BOOL: u64 = 5;
const TYPE_ARRAYS_END: u64 = 16;

#[repr(C)]
#[derive(Clone, Copy)]
struct Variable {
    kind: u64,
    data: u64,
}

const EMPTY: Variable = Variable { kind: 0, data: 0 };

/// Ruft Platz `$slot` in der Funktionstabelle des Objekts auf.
macro_rules! virtual_call {
    ($object:expr, $slot:expr, fn($($kind:ty),*) $(-> $result:ty)?, $($arg:expr),*) => {{
        let object: Ptr = $object;
        let table = *(object as *const *const usize);
        let function: extern "system" fn(Ptr, $($kind),*) $(-> $result)? = std::mem::transmute(*table.add($slot));
        function(object, $($arg),*)
    }};
}

/// Eine Zeichenkette aus Skyrims gemeinsamem Vorrat.
struct GameString(*const c_char);

pub struct Papyrus {
    addresses: Addresses,
    vm: Ptr,
}

impl Papyrus {
    /// # Safety
    /// `addresses` müssen zum laufenden Spiel gehören und `vm` muss die Papyrus-VM sein, die SKSE übergeben hat.
    pub unsafe fn new(addresses: Addresses, vm: *mut c_void) -> Self {
        Self { addresses, vm }
    }

    pub fn call(&self, target: &Target, function: &str, args: Vec<Value>, reply: Option<u64>, answer: AnswerFn) -> Result<(), String> {
        // SAFETY: Aufrufe folgen den oben genannten Schnittstellen. Jeder Verweis wird genau einmal freigegeben.
        unsafe {
            let mut packed = Vec::with_capacity(args.len());
            let mut object = EMPTY;
            let result = self.call_packed(target, function, args, reply, answer, &mut packed, &mut object);
            // Was die VM übernommen hat, ist hier schon leer.
            for value in packed.iter_mut().chain([&mut object]) {
                self.destroy(value);
            }
            result
        }
    }

    #[allow(clippy::too_many_arguments)]
    unsafe fn call_packed(
        &self, target: &Target, function: &str, args: Vec<Value>, reply: Option<u64>, answer: AnswerFn,
        packed: &mut Vec<Variable>, object: &mut Variable,
    ) -> Result<(), String> {
        unsafe {
            if let Target::Form(id) = target {
                *object = self.bind(*id)?;
            }
            // Skyrim prüft bei statischen Aufrufen nicht, ob es die Funktion gibt, und stürzt sonst ab.
            let kinds = self.parameters(target, function, object)?;
            if kinds.len() != args.len() {
                let expected = if kinds.is_empty() { "keine Werte".into() } else { kinds.iter().map(|(kind, _)| kind.name()).collect::<Vec<_>>().join(", ") };
                return Err(format!("{function} braucht {} Werte ({expected}), bekommen hat es {}.", kinds.len(), args.len()));
            }
            for (index, ((kind, class), arg)) in kinds.into_iter().zip(args).enumerate() {
                let arg = kind.convert(arg).ok_or_else(|| format!("{function}: Der {}. Wert passt nicht, erwartet wird: {}.", index + 1, kind.name()))?;
                packed.push(self.pack(&arg)?);
                if matches!(arg, Value::Form(_)) && !self.cast(packed.last_mut().unwrap(), class) {
                    let name = CStr::from_ptr(*class.cast::<u8>().add(8).cast::<*const c_char>()).to_string_lossy();
                    return Err(format!("{function}: Der {}. Wert ist keine Form der Art {name}.", index + 1));
                }
            }
            let mut arguments = Arguments { table: &ARGUMENTS, values: packed, resize: self.addresses.resize_arguments };
            let arguments = (&raw mut arguments).cast();
            let name = self.string(function)?;
            let mut callback: Ptr = reply.map_or(null_mut(), |id| {
                Box::into_raw(Box::new(Reply {
                    table: &REPLY, references: AtomicU32::new(1), padding: 0, id, answer, destroy: self.addresses.value_destroy,
                })).cast()
            });
            let accepted = match target {
                Target::Script(script) => match self.string(script) {
                    Ok(class) => {
                        let accepted = virtual_call!(self.vm, slot::CALL_STATIC,
                            fn(*const *const c_char, *const *const c_char, Ptr, *mut Ptr) -> bool,
                            &class.0, &name.0, arguments, &mut callback);
                        self.release_string(class);
                        Ok(accepted)
                    }
                    Err(error) => Err(error),
                },
                Target::Form(_) => Ok(virtual_call!(self.vm, slot::CALL_METHOD,
                    fn(*mut u64, *const *const c_char, Ptr, *mut Ptr) -> bool,
                    &mut object.data, &name.0, arguments, &mut callback)),
            };
            self.release_string(name);
            if !callback.is_null() {
                release_reply(callback);
            }
            match accepted {
                Ok(true) => Ok(()),
                Ok(false) => Err(format!("Papyrus hat den Aufruf von {function} nicht angenommen.")),
                Err(error) => Err(error),
            }
        }
    }

    /// Skyrim lehnt eine Figur ab, wo irgendein Objekt erwartet wird, solange die Variable nicht genau diese Klasse nennt.
    /// Das Objekt dahinter bleibt dasselbe. Nur für Skripte von Mods gibt es an derselben Form ein eigenes.
    unsafe fn cast(&self, value: &mut Variable, wanted: Ptr) -> bool {
        unsafe {
            let mut class = value.kind as Ptr;
            while !class.is_null() && class != wanted {
                class = *class.cast::<u8>().add(0x10).cast::<Ptr>();
            }
            if class.is_null() {
                let mut object: Ptr = null_mut();
                let handle = *(value.data as *const u8).add(0x20).cast::<u64>();
                let name = *wanted.cast::<u8>().add(8).cast::<*const c_char>();
                if !virtual_call!(self.vm, slot::FIND_OBJECT, fn(u64, *const c_char, *mut Ptr) -> bool, handle, name, &mut object) || object.is_null() {
                    return false;
                }
                self.destroy(value);
                value.data = object as u64;
            }
            value.kind = wanted as u64;
            true
        }
    }

    /// Schlägt eine Funktion nach und liefert, welche Werte sie erwartet, bei Formen samt ihrer Klasse. Beide Suchen sind die, mit denen auch
    /// `DispatchStaticCall` und `DispatchMethodCall1` arbeiten.
    unsafe fn parameters(&self, target: &Target, function: &str, object: &Variable) -> Result<Vec<(Kind, Ptr)>, String> {
        unsafe {
            let mut class: Ptr = null_mut();
            let mut found: Ptr = null_mut();
            let name = self.string(function)?;
            let missing = match target {
                Target::Script(script) => {
                    let script_name = match self.string(script) {
                        Ok(text) => text,
                        Err(error) => {
                            self.release_string(name);
                            return Err(error);
                        }
                    };
                    let known = virtual_call!(self.vm, slot::TYPE_BY_NAME, fn(*const *const c_char, *mut Ptr) -> bool, &script_name.0, &mut class) && !class.is_null();
                    self.release_string(script_name);
                    if known {
                        let find: extern "system" fn(Ptr, *const *const c_char, *mut Ptr, bool) -> bool = std::mem::transmute(self.addresses.find_static);
                        find(class, &name.0, &mut found, true);
                        format!("Die Funktion {script}.{function} gibt es nicht.")
                    } else {
                        format!("Das Papyrus-Skript {script} gibt es nicht. Fehlt eine Mod?")
                    }
                }
                Target::Form(_) => {
                    let instance = object.data as *mut u8;
                    let own: Ptr = *instance.add(8).cast();
                    let find: extern "system" fn(Ptr, *const Ptr, *const *const c_char, *const u8, *mut Ptr, *mut Ptr) -> bool =
                        std::mem::transmute(self.addresses.find_method);
                    find(self.vm, &own, &name.0, instance.add(0x10), &mut class, &mut found);
                    let class_name = *own.cast::<u8>().add(8).cast::<*const c_char>();
                    format!("{} hat keine Funktion {function}.", if class_name.is_null() { "Die Form".into() } else { CStr::from_ptr(class_name).to_string_lossy() })
                }
            };
            self.release_string(name);
            if !class.is_null() {
                (*class.cast::<AtomicU32>()).fetch_sub(1, Ordering::AcqRel);
            }
            if found.is_null() {
                return Err(missing);
            }
            let count = virtual_call!(found, slot::PARAMETER_COUNT, fn() -> u32,);
            let mut kinds = Vec::new();
            for index in 0..count {
                let mut parameter = GameString(std::ptr::null());
                let mut kind = 0u64;
                virtual_call!(found, slot::PARAMETER, fn(u32, *mut *const c_char, *mut u64), index, &mut parameter.0, &mut kind);
                self.release_string(parameter);
                let class = kind as Ptr;
                let kind = match kind {
                    TYPE_STRING => Kind::Text,
                    TYPE_INT => Kind::Int,
                    TYPE_FLOAT => Kind::Float,
                    TYPE_BOOL => Kind::Bool,
                    TYPE_OBJECT => Kind::Object,
                    kind if kind > TYPE_ARRAYS_END && kind & TYPE_OBJECT == 0 => Kind::Object,
                    _ => Kind::Array,
                };
                kinds.push((kind, class));
            }
            // Die Klasse behält ihre Funktionen, unser Verweis ist nie der letzte.
            (*found.cast::<u8>().add(8).cast::<AtomicU32>()).fetch_sub(1, Ordering::AcqRel);
            Ok(kinds)
        }
    }

    unsafe fn pack(&self, value: &Value) -> Result<Variable, String> {
        Ok(match value {
            Value::None => EMPTY,
            Value::Bool(flag) => Variable { kind: TYPE_BOOL, data: u64::from(*flag) },
            Value::Int(number) => Variable { kind: TYPE_INT, data: u64::from(*number as u32) },
            Value::Float(number) => Variable { kind: TYPE_FLOAT, data: u64::from(number.to_bits()) },
            // Der Verweis geht mit in die Variable über.
            Value::Text(text) => unsafe { Variable { kind: TYPE_STRING, data: self.string(text)?.0 as u64 } },
            Value::Form(id) => unsafe { self.bind(*id)? },
        })
    }

    /// Verbindet eine Form mit einem Papyrus-Objekt, genau wie `PackHandle` in SKSE.
    unsafe fn bind(&self, id: u32) -> Result<Variable, String> {
        unsafe {
            let lookup: extern "system" fn(u32) -> Ptr = std::mem::transmute(self.addresses.lookup_form);
            let form = lookup(id);
            if form.is_null() {
                return Err(format!("{id:08X} gibt es im Spiel nicht oder nicht mehr."));
            }
            let form_type = u32::from(*form.cast::<u8>().add(0x1A));
            let mut class: Ptr = null_mut();
            if !virtual_call!(self.vm, slot::TYPE_BY_ID, fn(u32, *mut Ptr) -> bool, form_type, &mut class) || class.is_null() {
                return Err(format!("Papyrus kennt die Art von {id:08X} nicht."));
            }
            // Die VM behält ihre Typen immer, unser Verweis ist nie der letzte.
            (*class.cast::<AtomicU32>()).fetch_sub(1, Ordering::AcqRel);
            let class_name = class.cast::<u8>().add(8).cast::<*const c_char>();

            let handles = virtual_call!(self.vm, slot::HANDLE_POLICY, fn() -> Ptr,);
            let handle = virtual_call!(handles, slot::HANDLE_FOR, fn(u32, Ptr) -> u64, form_type, form);
            let mut object: Ptr = null_mut();
            if !virtual_call!(self.vm, slot::FIND_OBJECT, fn(u64, *const c_char, *mut Ptr) -> bool, handle, *class_name, &mut object)
                && virtual_call!(self.vm, slot::CREATE_OBJECT, fn(*const *const c_char, *mut Ptr) -> bool, class_name, &mut object)
                && !object.is_null()
            {
                let mut type_id = 0u32;
                if virtual_call!(self.vm, slot::ID_OF_TYPE, fn(*const *const c_char, *mut u32) -> bool, class_name, &mut type_id)
                    && virtual_call!(handles, slot::HANDLE_IS_TYPE, fn(u32, u64) -> bool, type_id, handle)
                    && virtual_call!(handles, slot::HANDLE_IS_AVAILABLE, fn(u64) -> bool, handle)
                {
                    let bind: extern "system" fn(Ptr, *mut Ptr, u64) = std::mem::transmute(self.addresses.bind_object);
                    bind(virtual_call!(self.vm, slot::BIND_POLICY, fn() -> Ptr,), &mut object, handle);
                }
            }
            if object.is_null() {
                return Err(format!("Papyrus kann mit {id:08X} gerade nichts anfangen."));
            }
            Ok(Variable { kind: class as u64, data: object as u64 })
        }
    }

    unsafe fn string(&self, text: &str) -> Result<GameString, String> {
        let text = CString::new(text).map_err(|_| "Der Text enthält ein ungültiges Zeichen.".to_string())?;
        let mut string = GameString(std::ptr::null());
        unsafe {
            let create: extern "system" fn(*mut *const c_char, *const c_char) -> Ptr = std::mem::transmute(self.addresses.string_create);
            create(&mut string.0, text.as_ptr());
        }
        Ok(string)
    }

    unsafe fn release_string(&self, mut string: GameString) {
        unsafe {
            let release: extern "system" fn(*mut *const c_char) = std::mem::transmute(self.addresses.string_release);
            release(&mut string.0);
        }
    }

    unsafe fn destroy(&self, value: &mut Variable) {
        unsafe { destroy(self.addresses.value_destroy, value) }
    }

    /// Meldet einen Empfänger für ein Ereignis an. Vorher muss an der Stelle auch Skyrims eigene Papyrus-VM angemeldet
    /// sein, sonst ist es nicht das erwartete Ereignis.
    ///
    /// # Safety
    /// `sink` muss bis zum Ende des Spiels gültig bleiben.
    pub unsafe fn listen(&self, event: &Event, sink: *mut c_void) -> bool {
        unsafe {
            let events: extern "system" fn() -> *mut u8 = std::mem::transmute(self.addresses.events);
            let source = events().add(event.source);
            let game_vm = *(self.addresses.skyrim_vm as *const usize);
            let sinks = *source.cast::<*const usize>();
            let count = *source.add(0x10).cast::<u32>() as usize;
            if sinks.is_null() || count > 4096 || game_vm == 0
                || !(0..count).any(|index| *sinks.add(index) == game_vm + event.receiver)
            {
                return false;
            }
            let add: extern "system" fn(*mut u8, Ptr) = std::mem::transmute(self.addresses.add_sink);
            add(source, sink);
            true
        }
    }
}

unsafe fn destroy(function: usize, value: *mut Variable) {
    unsafe {
        let destroy: extern "system" fn(*mut Variable) = std::mem::transmute(function);
        destroy(value);
        *value = EMPTY;
    }
}

/// Die Argumente eines Aufrufs. Die VM kopiert sie, bevor der Aufruf zurückkehrt, und gibt das Objekt nicht frei.
#[repr(C)]
struct Arguments {
    table: *const ArgumentsTable,
    values: *mut Vec<Variable>,
    resize: usize,
}

#[repr(C)]
struct ArgumentsTable {
    destroy: extern "system" fn(Ptr, u32) -> Ptr,
    copy: extern "system" fn(*mut Arguments, *mut u8) -> bool,
}

static ARGUMENTS: ArgumentsTable = ArgumentsTable { destroy: keep, copy: copy_arguments };

extern "system" fn keep(this: Ptr, _: u32) -> Ptr {
    this
}

extern "system" fn copy_arguments(this: *mut Arguments, output: *mut u8) -> bool {
    // SAFETY: `this` liegt während des Aufrufs auf unserem Stapel, `output` ist Skyrims Liste von Variablen.
    unsafe {
        let values = &mut *(*this).values;
        let resize: extern "system" fn(*mut u8, u32) -> bool = std::mem::transmute((*this).resize);
        if !resize(output, values.len() as u32) {
            return false;
        }
        let target = *output.add(8).cast::<*mut Variable>();
        for (index, value) in values.iter_mut().enumerate() {
            *target.add(index) = std::mem::replace(value, EMPTY);
        }
        true
    }
}

/// Bekommt das Ergebnis eines Aufrufs. Läuft in einem Thread der VM.
pub type AnswerFn = fn(u64, Value);

#[repr(C)]
struct Reply {
    table: *const ReplyTable,
    references: AtomicU32,
    padding: u32,
    id: u64,
    answer: AnswerFn,
    destroy: usize,
}

#[repr(C)]
struct ReplyTable {
    destroy: extern "system" fn(*mut Reply, u32) -> *mut Reply,
    receive: extern "system" fn(*mut Reply, *mut Variable),
    can_save: extern "system" fn(*mut Reply) -> bool,
    set_object: extern "system" fn(*mut Reply, Ptr),
}

static REPLY: ReplyTable = ReplyTable { destroy: destroy_reply, receive: receive_reply, can_save: never, set_object: ignore };

extern "system" fn destroy_reply(this: *mut Reply, _: u32) -> *mut Reply {
    // SAFETY: Die VM ruft das nur für den letzten Verweis auf, das Objekt stammt aus Box::into_raw.
    unsafe { drop(Box::from_raw(this)) };
    this
}

unsafe fn release_reply(reply: Ptr) {
    let reply = reply.cast::<Reply>();
    unsafe {
        if (*reply).references.fetch_sub(1, Ordering::Release) == 1 {
            fence(Ordering::Acquire);
            destroy_reply(reply, 1);
        }
    }
}

extern "system" fn receive_reply(this: *mut Reply, value: *mut Variable) {
    // SAFETY: Die VM übergibt eine eigene Kopie, die der Empfänger freigeben muss.
    unsafe {
        let _ = std::panic::catch_unwind(|| ((*this).answer)((*this).id, unpack(&*value)));
        destroy((*this).destroy, value);
    }
}

extern "system" fn never(_: *mut Reply) -> bool {
    false
}

extern "system" fn ignore(_: *mut Reply, _: Ptr) {}

unsafe fn unpack(value: &Variable) -> Value {
    match value.kind {
        TYPE_INT => Value::Int(value.data as u32 as i32),
        TYPE_FLOAT => Value::Float(f32::from_bits(value.data as u32)),
        TYPE_BOOL => Value::Bool(value.data as u8 != 0),
        TYPE_STRING if value.data == 0 => Value::Text(String::new()),
        TYPE_STRING => Value::Text(unsafe { CStr::from_ptr(value.data as *const c_char) }.to_string_lossy().into_owned()),
        // Bei Objekten steht hier die Adresse ihres Typs, bei Listen ist zusätzlich das erste Bit gesetzt.
        kind if kind > TYPE_ARRAYS_END && kind & TYPE_OBJECT == 0 && value.data != 0 => {
            let handle = unsafe { std::ptr::read_volatile((value.data as *const u8).add(0x20).cast::<u64>()) };
            // Nur einfache Formen. Andere Kennungen gehören zu Aliasen und Effekten.
            if handle >> 32 == 0xFFFF && handle as u32 != 0 { Value::Form(handle as u32) } else { Value::None }
        }
        _ => Value::None,
    }
}

#[cfg(test)]
#[path = "papyrus_tests.rs"]
mod tests;
