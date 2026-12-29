//! Prüft die Brücke gegen eine nachgebaute VM, die an denselben Adressen und Plätzen liegt wie in Skyrim.
//! Zählt dabei Verweise mit, denn ein fehlender oder doppelter führt im Spiel erst viel später zum Absturz.

use super::*;
use std::collections::HashMap;
use std::sync::Mutex;

const FORM: u32 = 0x14;
const HANDLE: u64 = 0xFFFF_0000_0014;
const REGION: usize = 0x21A_5000;

#[derive(Default)]
struct Fake {
    strings: HashMap<usize, i32>,
    calls: Vec<String>,
    sinks: Vec<usize>,
}

static FAKE: Mutex<Option<Fake>> = Mutex::new(None);
static ANSWERS: Mutex<Vec<(u64, Value)>> = Mutex::new(Vec::new());

fn fake<T>(action: impl FnOnce(&mut Fake) -> T) -> T {
    action(FAKE.lock().unwrap().get_or_insert_default())
}

#[link(name = "kernel32")]
unsafe extern "system" {
    fn VirtualAlloc(address: Ptr, size: usize, kind: u32, protection: u32) -> Ptr;
}

unsafe fn text(value: *const *const c_char) -> String {
    unsafe { CStr::from_ptr(*value).to_str().unwrap().into() }
}

extern "system" fn string_create(output: *mut *const c_char, value: *const c_char) -> Ptr {
    let copy = unsafe { CStr::from_ptr(value) }.to_owned().into_raw();
    fake(|fake| fake.strings.insert(copy as usize, 1));
    unsafe { *output = copy };
    output.cast()
}

extern "system" fn string_release(value: *mut *const c_char) {
    unsafe {
        if !(*value).is_null() {
            fake(|fake| *fake.strings.get_mut(&(*value as usize)).unwrap() -= 1);
            *value = std::ptr::null();
        }
    }
}

extern "system" fn value_destroy(value: *mut Variable) {
    unsafe {
        match (*value).kind {
            TYPE_STRING => string_release((&raw mut (*value).data).cast()),
            kind if kind > TYPE_ARRAYS_END => {
                (*((*value).data as *const AtomicU32)).fetch_sub(1, Ordering::AcqRel);
            }
            _ => {}
        }
        *value = EMPTY;
    }
}

extern "system" fn lookup(id: u32) -> Ptr {
    if id == FORM { world().form.as_ptr() as Ptr } else { null_mut() }
}

extern "system" fn resize(output: *mut u8, count: u32) -> bool {
    let values = vec![EMPTY; count as usize].leak().as_mut_ptr();
    unsafe { *output.add(8).cast::<*mut Variable>() = values };
    true
}

extern "system" fn events() -> *mut u8 {
    world().events as *mut u8
}

extern "system" fn add_sink(_: *mut u8, sink: Ptr) {
    fake(|fake| fake.sinks.push(sink as usize));
}

fn add_reference(target: usize) {
    unsafe { (*(target as *const AtomicU32)).fetch_add(1, Ordering::AcqRel) };
}

extern "system" fn type_by_name(_: Ptr, name: *const *const c_char, output: *mut Ptr) -> bool {
    if unsafe { text(name) } != "Game" {
        return false;
    }
    add_reference(world().class);
    unsafe { *output = world().class as Ptr };
    true
}

extern "system" fn type_by_id(_: Ptr, id: u32, output: *mut Ptr) -> bool {
    assert_eq!(62, id);
    add_reference(world().class);
    unsafe { *output = world().class as Ptr };
    true
}

extern "system" fn id_of_type(_: Ptr, _: *const *const c_char, output: *mut u32) -> bool {
    unsafe { *output = 62 };
    true
}

extern "system" fn create_object(_: Ptr, name: *const *const c_char, output: *mut Ptr) -> bool {
    assert_eq!("Actor", unsafe { text(name) });
    add_reference(world().object);
    unsafe { *output = world().object as Ptr };
    true
}

extern "system" fn find_object(_: Ptr, handle: u64, name: *const c_char, output: *mut Ptr) -> bool {
    assert_eq!(HANDLE, handle);
    if unsafe { CStr::from_ptr(name) } != c"MyScript" {
        return false;
    }
    add_reference(world().object);
    unsafe { *output = world().object as Ptr };
    true
}

extern "system" fn bind_object(policy: Ptr, object: *mut Ptr, handle: u64) {
    assert_eq!(world().policy, policy as usize);
    unsafe { *(*object).cast::<u8>().add(0x20).cast::<u64>() = handle };
}

extern "system" fn policy(_: Ptr) -> Ptr {
    world().policy as Ptr
}

extern "system" fn handle_is_type(_: Ptr, id: u32, handle: u64) -> bool {
    id == 62 && handle == HANDLE
}

extern "system" fn handle_is_available(_: Ptr, _: u64) -> bool {
    true
}

extern "system" fn handle_for(_: Ptr, id: u32, form: Ptr) -> u64 {
    assert_eq!((62, world().form.as_ptr() as usize), (id, form as usize));
    HANDLE
}

fn find(name: *const *const c_char, output: *mut Ptr) -> bool {
    if unsafe { text(name) } != "Work" {
        return false;
    }
    add_reference(world().function + 8);
    unsafe { *output = world().function as Ptr };
    true
}

extern "system" fn find_static(class: Ptr, name: *const *const c_char, output: *mut Ptr, _: bool) -> bool {
    assert_eq!(world().class, class as usize);
    find(name, output)
}

extern "system" fn find_method(_: Ptr, class: *const Ptr, name: *const *const c_char, state: *const u8, info: *mut Ptr, output: *mut Ptr) -> bool {
    unsafe { assert_eq!((world().class, world().object + 0x10), (*class as usize, state as usize)) };
    if !find(name, output) {
        return false;
    }
    add_reference(world().class);
    unsafe { *info = world().class as Ptr };
    true
}

static WANTED: std::sync::atomic::AtomicUsize = std::sync::atomic::AtomicUsize::new(0);

extern "system" fn parameter_count(_: Ptr) -> u32 {
    3
}

extern "system" fn parameter(_: Ptr, index: u32, name: *mut *const c_char, kind: *mut u64) {
    string_create(name, c"parameter".as_ptr());
    // Erwartet wird die Klasse über „Actor“, so wie bei vielen Funktionen in Skyrim.
    unsafe { *kind = [WANTED.load(Ordering::Acquire) as u64, TYPE_FLOAT, TYPE_STRING][index as usize] };
}

unsafe fn run(name: String, arguments: Ptr, callback: *mut Ptr) -> bool {
    unsafe {
        let mut output = [0usize; 4];
        assert!(virtual_call!(arguments, 1, fn(*mut u8) -> bool, output.as_mut_ptr().cast()));
        let values = std::slice::from_raw_parts_mut(output[1] as *mut Variable, 3);
        // Skyrim vergleicht die Klassen genau.
        assert!(values[0].kind == 0 || values[0].kind == WANTED.load(Ordering::Acquire) as u64, "Type mismatch");
        let shown: Vec<_> = values.iter().map(|value| unpack(value)).collect();
        fake(|fake| fake.calls.push(format!("{name} {shown:?}")));
        values.iter_mut().for_each(|value| value_destroy(value));
        if !(*callback).is_null() {
            // Die VM hält einen eigenen Verweis und meldet das Ergebnis später.
            let reply = *callback;
            add_reference(reply as usize + 8);
            let mut result = Variable { kind: TYPE_STRING, data: 0 };
            string_create((&raw mut result.data).cast(), c"done".as_ptr());
            virtual_call!(reply, 1, fn(*mut Variable), &mut result);
            assert_eq!(0, result.kind);
            assert_eq!(2, (*reply.cast::<Reply>()).references.load(Ordering::Acquire));
            release_reply(reply);
        }
        true
    }
}

extern "system" fn call_static(_: Ptr, class: *const *const c_char, name: *const *const c_char, arguments: Ptr, callback: *mut Ptr) -> bool {
    unsafe { run(format!("{}.{}", text(class), text(name)), arguments, callback) }
}

extern "system" fn call_method(_: Ptr, object: *mut u64, name: *const *const c_char, arguments: Ptr, callback: *mut Ptr) -> bool {
    unsafe {
        assert_eq!(world().object as u64, *object);
        run(format!("Actor:{}", text(name)), arguments, callback)
    }
}

struct World {
    base: usize,
    vm: usize,
    class: usize,
    parent: usize,
    object: usize,
    function: usize,
    policy: usize,
    events: usize,
    form: [u8; 0x20],
}

fn leak(size: usize) -> *mut usize {
    vec![0usize; size].leak().as_mut_ptr()
}

fn world() -> &'static World {
    static WORLD: std::sync::OnceLock<World> = std::sync::OnceLock::new();
    WORLD.get_or_init(|| unsafe {
        // Reservieren und belegen, beschreibbar und ausführbar.
        let base = VirtualAlloc(null_mut(), REGION, 0x3000, 0x40) as usize;
        assert_ne!(0, base);
        let addresses = Addresses::known(base);
        for (address, function) in [
            (addresses.events, events as *const () as usize), (addresses.lookup_form, lookup as *const () as usize),
            (addresses.add_sink, add_sink as *const () as usize), (addresses.resize_arguments, resize as *const () as usize),
            (addresses.string_create, string_create as *const () as usize), (addresses.string_release, string_release as *const () as usize),
            (addresses.bind_object, bind_object as *const () as usize), (addresses.value_destroy, value_destroy as *const () as usize),
            (addresses.find_static, find_static as *const () as usize), (addresses.find_method, find_method as *const () as usize),
        ] {
            // mov rax, Funktion; jmp rax
            let code = address as *mut u8;
            code.cast::<[u8; 2]>().write([0x48, 0xB8]);
            code.add(2).cast::<usize>().write_unaligned(function);
            code.add(10).cast::<[u8; 2]>().write([0xFF, 0xE0]);
        }

        let object_with = |functions: &[(usize, usize)], size: usize| {
            let table = leak(0x40);
            functions.iter().for_each(|&(slot, function)| *table.add(slot) = function);
            let object = leak(size);
            *object = table as usize;
            object
        };
        let vm = object_with(&[
            (slot::TYPE_BY_NAME, type_by_name as *const () as usize), (slot::TYPE_BY_ID, type_by_id as *const () as usize),
            (slot::ID_OF_TYPE, id_of_type as *const () as usize), (slot::CREATE_OBJECT, create_object as *const () as usize),
            (slot::FIND_OBJECT, find_object as *const () as usize), (slot::CALL_STATIC, call_static as *const () as usize),
            (slot::CALL_METHOD, call_method as *const () as usize), (slot::HANDLE_POLICY, policy as *const () as usize),
            (slot::BIND_POLICY, policy as *const () as usize)], 8);
        let policy = object_with(&[
            (slot::HANDLE_IS_TYPE, handle_is_type as *const () as usize), (slot::HANDLE_IS_AVAILABLE, handle_is_available as *const () as usize),
            (slot::HANDLE_FOR, handle_for as *const () as usize)], 8);
        let function = object_with(&[
            (slot::PARAMETER_COUNT, parameter_count as *const () as usize), (slot::PARAMETER, parameter as *const () as usize)], 8);
        *function.add(1) = 1;
        let class = leak(8);
        *class = 1;
        *class.add(1) = c"Actor".as_ptr() as usize;
        let parent = leak(8);
        *parent = 1;
        *parent.add(1) = c"ObjectReference".as_ptr() as usize;
        *class.add(2) = parent as usize;
        WANTED.store(parent as usize, Ordering::Release);
        let object = leak(8);
        *object = 1;
        *object.add(1) = class as usize;
        let mut form = [0; 0x20];
        form[0x14] = FORM as u8;
        form[0x1A] = 62;
        World {
            base, vm: vm as usize, class: class as usize, parent: parent as usize, object: object as usize, function: function as usize,
            policy: policy as usize, events: leak(0x200) as usize, form,
        }
    })
}

/// Ein Test für alles, denn die nachgebaute Welt gibt es nur einmal.
#[test]
fn bridge_follows_skyrims_rules() {
    let world = world();
    let papyrus = unsafe { Papyrus::new(Addresses::known(world.base), world.vm as Ptr) };
    let answer: AnswerFn = |id, value| ANSWERS.lock().unwrap().push((id, value));
    let args = || vec![Value::Form(FORM), Value::Int(5), Value::Text("Hallo".into())];
    let game = Target::Script("Game".into());

    papyrus.call(&game, "Work", args(), Some(7), answer).unwrap();
    papyrus.call(&Target::Form(FORM), "Work", args(), None, answer).unwrap();
    papyrus.call(&Target::Form(FORM), "Work", vec![Value::None, Value::Float(1.5), Value::Text(String::new())], Some(8), answer).unwrap();
    assert_eq!([
        "Game.Work [Form(20), Float(5.0), Text(\"Hallo\")]", "Actor:Work [Form(20), Float(5.0), Text(\"Hallo\")]",
        "Actor:Work [None, Float(1.5), Text(\"\")]",
    ], *fake(|fake| fake.calls.clone()));
    assert_eq!([(7, Value::Text("done".into())), (8, Value::Text("done".into()))], **ANSWERS.lock().unwrap());

    let error = |target: &Target, function: &str, args| papyrus.call(target, function, args, Some(9), answer).unwrap_err();
    assert_eq!("Die Funktion Game.Wrok gibt es nicht.", error(&game, "Wrok", args()));
    assert_eq!("Das Papyrus-Skript Gmae gibt es nicht. Fehlt eine Mod?", error(&Target::Script("Gmae".into()), "Work", args()));
    assert_eq!("Actor hat keine Funktion Wrok.", error(&Target::Form(FORM), "Wrok", args()));
    assert_eq!("00000099 gibt es im Spiel nicht oder nicht mehr.", error(&Target::Form(0x99), "Work", args()));
    assert_eq!("Work braucht 3 Werte (Form, Zahl, Text), bekommen hat es 0.", error(&game, "Work", vec![]));
    assert_eq!("Work: Der 2. Wert passt nicht, erwartet wird: Zahl.",
        error(&game, "Work", vec![Value::Form(FORM), Value::Bool(true), Value::None]));
    // Eine fremde Klasse passt nur, wenn ihr Skript an der Form hängt.
    let other = leak(8);
    unsafe { [*other, *other.add(1)] = [1, c"Weapon".as_ptr() as usize] };
    WANTED.store(other as usize, Ordering::Release);
    assert_eq!("Work: Der 1. Wert ist keine Form der Art Weapon.", error(&game, "Work", args()));
    assert_eq!(3, fake(|fake| fake.calls.len()), "Fehlerhafte Aufrufe dürfen Papyrus nie erreichen");

    unsafe { *other.add(1) = c"MyScript".as_ptr() as usize };
    papyrus.call(&game, "Work", args(), None, answer).unwrap();
    assert_eq!(1, unsafe { *(world.parent as *const usize) });

    let count = |address: usize| unsafe { (*(address as *const AtomicU32)).load(Ordering::Acquire) };
    assert_eq!((1, 1, 1), (count(world.class), count(world.object), count(world.function + 8)));
    fake(|fake| assert!(fake.strings.values().all(|&references| references == 0)));

    // Ohne Skyrims eigene VM in der Liste ist es nicht das erwartete Ereignis.
    let sink = 0x1234 as Ptr;
    unsafe {
        let events = &crate::events::EVENTS;
        *(Addresses::known(world.base).skyrim_vm as *mut usize) = 0x5000;
        assert!(!papyrus.listen(&events[0], sink));
        let list = leak(2);
        *list.add(1) = 0x5000 + events[0].receiver;
        let source = (world.events as *mut u8).add(0x370);
        *source.cast::<*mut usize>() = list;
        *source.add(0x10).cast::<u32>() = 2;
        assert!(papyrus.listen(&events[0], sink));
        assert!(!papyrus.listen(&events[1], sink));
    }
    assert_eq!([0x1234], *fake(|fake| fake.sinks.clone()));
}
