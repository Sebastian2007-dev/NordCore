//! Prüft Skript-Mods ohne Spiel. Papyrus ist hier nachgestellt.

use nordcore::memory::{Memory, Saved};
use nordcore::names::Found;
use nordcore::mods::{Game, Host, Kind, Target, Value};
use std::cell::RefCell;
use std::path::{Path, PathBuf};
use std::rc::Rc;
use std::sync::atomic::{AtomicU32, Ordering};
use std::time::{Duration, Instant};

// Die Tests laufen gleichzeitig, jeder braucht seinen eigenen Ordner.
static NEXT_FOLDER: AtomicU32 = AtomicU32::new(0);

const PLAYER: u32 = 0x14;
const ENEMY: u32 = 0xFF00_0001;

#[derive(Default)]
struct FakeGame {
    calls: RefCell<Vec<(String, Vec<Value>, Option<u64>)>>,
    lines: RefCell<Vec<String>>,
}

impl Game for FakeGame {
    fn call(&self, target: &Target, function: &str, args: Vec<Value>, reply: Option<u64>) -> Result<(), String> {
        if function == "Unknown" {
            return Err("Actor hat keine Funktion Unknown.".into());
        }
        let name = match target {
            Target::Script(script) => format!("{script}.{function}"),
            Target::Form(id) => format!("{id:X}.{function}"),
        };
        self.calls.borrow_mut().push((name, args, reply));
        Ok(())
    }

    fn find(&self, name: &str, plugin: Option<&str>, reply: u64) -> Option<Found> {
        match (name, plugin) {
            ("Slow", _) => {
                self.calls.borrow_mut().push(("find".into(), Vec::new(), Some(reply)));
                None
            }
            ("Nix", _) => Some(Found::Unknown("In Skyrim gibt es nichts mit dem Namen „Nix“.".into())),
            (_, Some("Fehlt.esp")) => Some(Found::NoPlugin),
            (_, Some(plugin)) => Some(Found::Form(0x801, Some(plugin.into()))),
            ("Gold001", _) => Some(Found::Form(0xF, None)),
            ("Lockpick", _) => Some(Found::Form(0xA, None)),
            _ => Some(Found::Form(0x12EB7, None)),
        }
    }

    fn log(&self, line: &str) {
        self.lines.borrow_mut().push(line.into());
    }
}

struct Setup {
    folder: PathBuf,
    game: Rc<FakeGame>,
    host: Host,
}

impl Drop for Setup {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.folder);
    }
}

impl Setup {
    fn new(test: &str, files: &[(&str, &str)]) -> Self {
        let folder = std::env::temp_dir()
            .join(format!("nordcore-{}-{}-{test}", std::process::id(), NEXT_FOLDER.fetch_add(1, Ordering::Relaxed)));
        for (name, text) in files {
            let path = folder.join(name);
            std::fs::create_dir_all(path.parent().unwrap()).unwrap();
            std::fs::write(path, text).unwrap();
        }
        let game = Rc::new(FakeGame::default());
        let host = Host::load(&folder, game.clone());
        Self { folder, game, host }
    }

    fn script(test: &str, script: &str) -> Self {
        let mut setup = Self::new(test, &[
            ("a/mod.json", r#"{"skmod":1,"id":"a","name":"A","version":"1.0","settings":{"gold":10}}"#), ("a/main.lua", script)]);
        setup.host.start();
        setup
    }

    fn names(&self) -> Vec<String> {
        self.game.calls.borrow().iter().map(|call| call.0.clone()).collect()
    }

    fn printed(&self) -> Vec<String> {
        self.game.lines.borrow().iter().filter_map(|line| line.strip_prefix("a: ")).filter(|line| *line != "bereit").map(String::from).collect()
    }

    /// Beantwortet den letzten Aufruf.
    fn answer(&mut self, value: Value) {
        let id = self.game.calls.borrow().last().unwrap().2.unwrap();
        self.host.reply(id, value);
    }

    fn error(&self) -> String {
        let status = self.host.status().remove(0);
        assert_eq!("failed", status.state);
        status.error.unwrap()
    }

    fn assert_running(&self) {
        let status = self.host.status().remove(0);
        assert_eq!((&None, "running"), (&status.error, status.state));
    }
}

fn after(seconds: u64) -> Instant {
    Instant::now() + Duration::from_secs(seconds)
}

#[test]
fn bounty_hunter_pays_only_for_own_kills() {
    let example = Path::new(env!("CARGO_MANIFEST_DIR")).join("../examples/BountyHunter");
    let read = |name: &str| std::fs::read_to_string(example.join(name)).unwrap();
    let mut setup = Setup::new("bounty", &[("bounty-hunter/mod.json", &read("mod.json")), ("bounty-hunter/main.lua", &read("scripts/main.lua"))]);
    setup.host.start();
    assert_eq!(["Debug.Notification"], *setup.names());
    assert!(setup.host.listens("death") && !setup.host.listens("item"));

    setup.host.event("death", &[("victim", Value::Form(ENEMY)), ("killer", Value::Form(0x99))]);
    setup.host.event("death", &[("victim", Value::Form(ENEMY)), ("killer", Value::None)]);
    assert_eq!(1, setup.names().len());

    setup.host.event("death", &[("victim", Value::Form(ENEMY)), ("killer", Value::Form(PLAYER))]);
    assert_eq!("FF000001.GetLevel", setup.names()[1]);
    setup.answer(Value::Int(12));
    assert_eq!("14.AddItem", setup.names()[2]);
    assert_eq!(vec![Value::Form(0xF), Value::Int(34), Value::Bool(true)], setup.game.calls.borrow()[2].1);
    setup.answer(Value::None);
    assert_eq!(vec![Value::Text("Kopfgeld: 34 Gold".into())], setup.game.calls.borrow()[3].1);

    // Nach dem nächsten Laden kennt die Mod die Summe noch.
    let memory = setup.host.memory().unwrap().clone();
    setup.host.restore(memory);
    setup.host.start();
    setup.host.key(b'K', Instant::now());
    setup.answer(Value::Bool(false));
    assert_eq!(vec![Value::Text("Bisher 34 Gold für 1 Gegner".into())], setup.game.calls.borrow().last().unwrap().1);
    setup.assert_running();
}

#[test]
fn god_mode_refills_and_gives_the_spell_once() {
    let example = Path::new(env!("CARGO_MANIFEST_DIR")).join("../examples/GodMode");
    let read = |name: &str| std::fs::read_to_string(example.join(name)).unwrap();
    let files = [("god-mode/mod.json", &*read("mod.json")), ("god-mode/main.lua", &*read("scripts/main.lua"))];
    let spell = Value::Form(0xFE00_0801);
    // Zauber neu, schon bekannt, Plugin nicht aktiv
    for (found, known) in [(spell.clone(), false), (spell.clone(), true), (Value::None, false)] {
        let mut setup = Setup::new("god", &files);
        setup.host.start();
        assert_eq!(("Debug.SetGodMode".to_string(), vec![Value::Bool(true)]), { let call = &setup.game.calls.borrow()[0]; (call.0.clone(), call.1.clone()) });
        setup.answer(Value::None);
        setup.answer(found.clone());
        if found != Value::None {
            assert_eq!("14.HasSpell", setup.names()[2]);
            setup.answer(Value::Bool(known));
        }
        let given = found != Value::None && !known;
        assert_eq!(given, setup.names().contains(&"14.AddSpell".to_string()));
        if given {
            assert_eq!(vec![spell.clone(), Value::Bool(false)], setup.game.calls.borrow()[3].1);
            setup.answer(Value::None);
        }

        setup.host.tick(after(2));
        for value in ["Health", "Stamina", "Magicka"] {
            assert_eq!(vec![Value::Text(value.into()), Value::Int(100_000)], setup.game.calls.borrow().last().unwrap().1);
            setup.answer(Value::None);
        }
        setup.assert_running();
    }
}

#[test]
fn api_check_notices_every_event() {
    let example = Path::new(env!("CARGO_MANIFEST_DIR")).join("../examples/ApiCheck");
    let read = |name: &str| std::fs::read_to_string(example.join(name)).unwrap();
    let mut setup = Setup::new("check", &[("api-check/mod.json", &read("mod.json")), ("api-check/main.lua", &read("scripts/main.lua"))]);
    setup.host.start();
    let shown = |setup: &Setup| setup.game.calls.borrow().iter().filter(|call| call.0 == "Debug.Notification")
        .map(|call| match &call.1[0] { Value::Text(text) => text.clone(), _ => panic!() }).collect::<Vec<_>>();
    assert!(shown(&setup).contains(&"Geht: Namen".to_string()));
    for event in nordcore::events::names() {
        assert!(setup.host.listens(event), "{event}");
        setup.host.event(event, &[]);
        assert!(shown(&setup).contains(&format!("Geht: {event}")));
    }
    setup.host.tick(Instant::now());
    assert!(shown(&setup).contains(&"Geht: send".to_string()));
    setup.host.key(b'J', Instant::now());
    setup.answer(Value::Bool(false));
    assert_eq!("Alle Ereignisse sind angekommen.", shown(&setup).last().unwrap());
    setup.assert_running();
}

#[test]
fn time_functions_wait() {
    let mut setup = Setup::script("time", r#"
        after(5, function() print("after") end)
        every(5, function() print("every") end)
        print("start") wait(20) print("end")"#);
    assert_eq!(["start"], *setup.printed());
    setup.host.tick(after(6));
    assert_eq!(["start", "after", "every"], *setup.printed());
    setup.host.tick(after(12));
    assert_eq!("every", setup.printed()[3]);
    setup.host.tick(after(21));
    assert!(setup.printed().contains(&"end".to_string()));
    assert_eq!(1, setup.printed().iter().filter(|line| *line == "after").count());
}

#[test]
fn values_keep_their_kind() {
    let mut setup = Setup::script("values", r#"
        local value = papyrus.Game.GetSomething(1, 1.5, "x", true, nil, player)
        print(value == player, form(0x14) == player, value.id, settings.gold)
        local thing = form(0x800, "Mod.esp")
        print(thing)"#);
    assert_eq!(vec![Value::Int(1), Value::Float(1.5), Value::Text("x".into()), Value::Bool(true), Value::None, Value::Form(PLAYER)],
        setup.game.calls.borrow()[0].1);
    setup.answer(Value::Form(PLAYER));
    assert_eq!("Game.GetFormFromFile", setup.names()[1]);
    setup.answer(Value::None);
    // `value.id` ist ein echtes Feld, alles andere eine Papyrus-Funktion.
    assert_eq!(["true true 20 10", "nil"], *setup.printed());
}

#[test]
fn forms_have_names() {
    let mut setup = Setup::script("names", r#"
        print(form("Gold001") == form(0xF), form("X", "Fehlt.esp"))
        print(form("Slow") == form(0x99))
        print(form("Blitz", "Mod.esp"))"#);
    assert_eq!(["true nil"], *setup.printed());
    let id = setup.game.calls.borrow()[0].2.unwrap();
    setup.host.found(id, Found::Form(0x99, None));
    // Die Nummer im Plugin übersetzt erst Skyrim in eine FormID.
    assert_eq!(vec![Value::Int(0x801), Value::Text("Mod.esp".into())], setup.game.calls.borrow()[1].1);
    setup.answer(Value::Form(0x0500_0801));
    assert_eq!(["true nil", "true", "Form 05000801"], *setup.printed());
    setup.assert_running();
}

#[test]
fn mods_send_each_other_messages() {
    let manifest = r#"{"skmod":1,"id":"x","name":"X"}"#;
    let mut setup = Setup::new("send", &[
        ("a/mod.json", manifest), ("a/main.lua", r#"
            on("b:pong", function(data) print("pong", data.count) send("ping", { who = player, count = data.count }) end)
            send("ping", { who = player, list = { 1, 2 } }) send("leer")"#),
        ("b/mod.json", manifest), ("b/main.lua", r#"
            on("a:leer", function(data) print(next(data)) end)
            on("a:ping", function(data) data.count = (data.count or 0) + 1 print(data.who == player, data.count) send("pong", data) end)
            on("a:ping", function(data) print("zweiter", data.count) end)"#)]);
    setup.host.start();
    let lines = |setup: &Setup| setup.game.lines.borrow().iter().filter(|line| !line.ends_with("bereit")).cloned().collect::<Vec<_>>();
    assert!(lines(&setup).is_empty(), "Zugestellt wird erst, wenn alle Mods laufen");
    setup.host.tick(Instant::now());
    // Der zweite Empfänger sieht nicht, was der erste geändert hat.
    assert_eq!(["b: true 1", "b: zweiter nil", "b: nil"], *lines(&setup));
    setup.host.tick(Instant::now());
    setup.host.tick(Instant::now());
    assert_eq!(["a: pong 1", "b: true 2", "b: zweiter 1"], lines(&setup)[3..]);
    // Nach dem Laden ist nichts Altes mehr unterwegs.
    setup.host.stop();
    setup.host.tick(Instant::now());
    assert_eq!(6, lines(&setup).len());
}

#[test]
fn saved_survives_and_keeps_its_kinds() {
    let mut setup = Setup::script("saved", r#"
        if saved.list then
            print(saved.list[1], saved.list[2].name, saved.flag, saved.half, math.type(saved.count), saved.seen[player], saved.who == player)
        else
            saved = { list = { "ä", { name = "x" } }, flag = false, half = 0.5, count = 3, seen = { [player] = "ja" }, who = player }
        end"#);
    let memory = setup.host.memory().unwrap().clone();
    assert!(setup.host.memory().is_none());
    let text = serde_json::to_string(&memory).unwrap();
    setup.host.restore(serde_json::from_str(&text).unwrap());
    setup.host.start();
    assert_eq!(["ä x false 0.5 integer ja true"], *setup.printed());
    setup.assert_running();
    assert!(setup.host.memory().is_none(), "Gleiche Werte ergeben denselben Stand");
}

#[test]
fn other_mods_and_failed_mods_keep_what_they_saved() {
    let mut setup = Setup::script("kept", r#"saved.x = (saved.x or 0) + 1 on("death", function() saved.x = 99 error("aus") end)"#);
    setup.host.restore(Memory::from([("fremd".to_string(), Saved::Int(5))]));
    setup.host.start();
    let good = setup.host.memory().unwrap().clone();
    assert_eq!(2, good.len());
    setup.host.event("death", &[]);
    assert!(setup.error().contains("aus"));
    assert!(setup.host.memory().is_none());
    setup.host.start();
    let Saved::Table(entries) = &setup.host.memory().unwrap()["a"] else { panic!() };
    assert_eq!([(Saved::Text("x".into()), Saved::Int(2))], **entries);
}

#[test]
fn what_cannot_be_saved_is_named() {
    for (script, expected) in [
        ("saved.a = { b = print }", "saved.a.b lässt sich nicht merken"),
        ("saved.me = saved", "zu tief verschachtelt"),
        ("saved.x = 0/0", "saved.x ist keine gültige Zahl"),
        ("saved = nil", "saved muss eine Tabelle bleiben"),
        ("saved[{}] = 1", "eine Tabelle der Schlüssel"),
        ("for i = 1, 30000 do saved[i] = i end", "zu viel"),
        ("saved.x = string.rep('x', 2000000)", "zu viel"),
    ] {
        let mut setup = Setup::script("unsaved", script);
        assert!(setup.host.memory().is_none());
        assert!(setup.error().contains(expected), "{script}: {}", setup.error());
    }
}

#[test]
fn vanished_forms_leave_no_gaps() {
    let list = |items: &[Saved]| Saved::Table(items.iter().enumerate().map(|(index, item)| (Saved::Int(index as i64 + 1), item.clone())).collect());
    let find = |id: u32| (id != 2).then_some(id + 10);
    assert_eq!(Some(list(&[Saved::Form(11), Saved::Form(13)])), list(&[Saved::Form(1), Saved::Form(2), Saved::Form(3)]).resolve(&find));
    assert_eq!(Some(Saved::Table(vec![])), Saved::Table(vec![(Saved::Form(2), Saved::Int(1))]).resolve(&find));
}

#[test]
fn keys_only_count_outside_menus() {
    let mut setup = Setup::script("keys", r#"on_key("k", function() print("k") end) on_key("F6", function() player:GetLevel() print("f6") end)"#);
    assert_eq!(vec![b'K', 0x75], setup.host.keys());
    setup.host.key(b'X', Instant::now());
    assert!(setup.names().is_empty());

    setup.host.key(b'K', Instant::now());
    assert_eq!(["Utility.IsInMenuMode"], *setup.names());
    setup.answer(Value::Bool(true));
    assert!(setup.printed().is_empty());
    setup.host.key(b'K', Instant::now());
    setup.answer(Value::Bool(false));
    assert_eq!(["k"], *setup.printed());

    // Kommt die Antwort erst nach dem Schließen eines Menüs, war die Taste nicht für die Mod gedacht.
    setup.host.key(b'K', Instant::now().checked_sub(Duration::from_secs(5)).unwrap());
    setup.answer(Value::Bool(false));
    assert_eq!(["k"], *setup.printed());

    setup.host.key(0x75, Instant::now());
    setup.answer(Value::Bool(false));
    setup.answer(Value::Int(1));
    assert_eq!(["k", "f6"], *setup.printed());
    setup.assert_running();
}

#[test]
fn players_change_settings() {
    let manifest = r#"{"skmod":1,"id":"a","name":"A","settings":{
        "plain":10, "flag":{"value":true,"name":"Schalter"}, "part":{"value":1.5,"step":0.5,"max":3}, "text":"alt",
        "mode":{"value":"leise","options":["leise","laut"]}, "key":{"value":"K","key":true}, "kept":7}}"#;
    let script = "print(settings.plain, settings.flag, settings.part, settings.text, settings.mode, settings.key, settings.kept)";
    let run = |test: &str, changed: &str| {
        let mut setup = Setup::new(test, &[("a/mod.json", manifest), ("a/main.lua", script), ("settings.json", changed)]);
        setup.host.start();
        setup.assert_running();
        setup.printed().last().unwrap().clone()
    };
    assert_eq!("50 false 3.0 neu laut F6 7", run("changed",
        r#"{"a":{"plain":50,"flag":false,"part":3.0,"text":"neu","mode":"laut","key":"F6","gone":1},"other":{"kept":1}}"#));
    // Was nicht zur mod.json passt, zählt nicht. Eine kaputte Datei hält keine Mod auf.
    let defaults = "10 true 1.5 alt leise K 7";
    assert_eq!(defaults, run("refused", r#"{"a":{"plain":2.5,"flag":1,"part":3.5,"text":true,"mode":"egal","key":"Escape"}}"#));
    assert_eq!(defaults, run("broken", "{"));
}

#[test]
fn numbers_fit_where_nothing_is_lost() {
    assert_eq!(Some(Value::Float(5.0)), Kind::Float.convert(Value::Int(5)));
    assert_eq!(Some(Value::Int(5)), Kind::Int.convert(Value::Float(5.0)));
    assert_eq!(None, Kind::Int.convert(Value::Float(5.5)));
    assert_eq!(None, Kind::Int.convert(Value::Text("5".into())));
    assert_eq!(Some(Value::None), Kind::Object.convert(Value::None));
}

#[test]
fn errors_name_place_and_stop_only_this_mod() {
    let manifest = r#"{"skmod":1,"id":"x","name":"X"}"#;
    let mut setup = Setup::new("errors", &[
        ("a/mod.json", manifest), ("a/main.lua", "on(\"death\", function(event)\n  local x = event.nothing.here\nend)"),
        ("b/mod.json", manifest), ("b/main.lua", "on(\"death\", function() print(\"b\") end)")]);
    setup.host.start();
    setup.host.event("death", &[]);
    assert!(setup.error().starts_with("main.lua:2: "), "{}", setup.error());
    assert_eq!("running", setup.host.status()[1].state);
    assert!(setup.game.lines.borrow().contains(&"b: b".to_string()));
    setup.host.start();
    setup.assert_running();
}

#[test]
fn mistakes_get_helpful_messages() {
    for (test, script, expected) in [
        ("unknown", "\nplayer:Unknown()", "main.lua:2: Actor hat keine Funktion Unknown."),
        ("event", "on(\"deaht\", print)", "main.lua:1: Das Ereignis „deaht“ gibt es nicht."),
        ("key", "on_key(\"Ä\", print)", "main.lua:1: Die Taste „Ä“ kennt"),
        ("dot", "player.GetLevel()", "main.lua:1: Schreibe einen Doppelpunkt"),
        ("setting", "print(settings.gld)", "main.lua:1: In mod.json fehlt"),
        ("change", "player.x = 1", "main.lua:1: An einer Form"),
        ("table", "player:AddItem({})", "main.lua:1: Papyrus kann mit"),
        ("name", "\nform(\"Nix\")", "main.lua:2: In Skyrim gibt es nichts mit dem Namen „Nix“."),
        ("nothing", "form(nil)", "main.lua:1: form braucht einen Namen"),
        ("plugin", "form(1, 2)", "main.lua:1: Das Plugin ist ein Text"),
        ("send", "send(\"a:b\")", "main.lua:1: send braucht einen Namen ohne Doppelpunkt"),
        ("sendform", "send(\"a\", player)", "main.lua:1: send braucht eine Tabelle"),
        ("senddata", "send(\"a\", { x = print })", "main.lua:1: data.x lässt sich nicht"),
        ("time", "wait(-1)", "main.lua:1: Die Zeit muss"),
        ("require", "require(\"../b/main\")", "main.lua:1: require braucht"),
        ("missing", "require(\"nix\")", "main.lua:1: nix.lua fehlt."),
    ] {
        let setup = Setup::script(test, script);
        assert!(setup.error().starts_with(expected), "{test}: {}", setup.error());
    }
}

#[test]
fn endless_scripts_are_stopped() {
    for (test, script) in [
        ("loop", "while true do end"),
        ("caught", "while true do pcall(function() while true do end end) end"),
        ("nested", "while true do xpcall(function() pcall(function() while true do end end) end, print) end"),
    ] {
        let setup = Setup::script(test, script);
        assert!(setup.error().contains("rechnet zu lange"), "{test}: {}", setup.error());
    }
    let setup = Setup::script("memory", "local t = {} while true do t[#t + 1] = string.rep(\"x\", 1000000) .. #t end");
    assert!(setup.error().contains("memory"), "{}", setup.error());
}

#[test]
fn pcall_still_waits_for_papyrus() {
    let mut setup = Setup::script("pcall", "print(pcall(function() return player:GetLevel() end)) print(pcall(error, \"x\"))");
    setup.answer(Value::Int(3));
    assert_eq!(["true 3", "false x"], *setup.printed());
}

#[test]
fn scripts_cannot_leave_their_sandbox() {
    let setup = Setup::script("sandbox", "print(io, os, debug, load, loadfile, dofile, package, coroutine)");
    assert_eq!(["nil nil nil nil nil nil nil nil"], *setup.printed());
}

#[test]
fn require_loads_own_scripts_once() {
    let mut setup = Setup::new("parts", &[("a/mod.json", r#"{"skmod":1,"id":"a","name":"A"}"#),
        ("a/main.lua", "print(require(\"parts/one\").value, require(\"parts.one\") ~= nil, require(\"parts/one\") == require(\"parts/one\"))"),
        ("a/parts/one.lua", "print(\"loaded\") return { value = 7 }")]);
    setup.host.start();
    setup.assert_running();
    assert_eq!("7 true true", setup.printed().last().unwrap());
}

#[test]
fn broken_mods_are_reported_before_playing() {
    let setup = Setup::new("broken", &[
        ("a/mod.json", r#"{"skmod":1,"id":"a","name":"A"}"#), ("a/main.lua", "on("),
        ("b/mod.json", r#"{"skmod":99,"id":"b","name":"B"}"#), ("b/main.lua", ""),
        ("c/main.lua", ""), ("d/mod.json", "{}")]);
    let status = setup.host.status();
    assert_eq!(3, status.len());
    assert!(status[0].error.as_ref().unwrap().starts_with("main.lua:1:"));
    assert!(status[1].error.as_ref().unwrap().contains("neuere Ausgabe"));
    assert!(status[2].error.as_ref().unwrap().contains("mod.json fehlt"));
}

#[test]
fn answers_from_an_earlier_save_are_ignored() {
    let mut setup = Setup::script("late", "print(player:GetLevel())");
    let old = setup.game.calls.borrow()[0].2.unwrap();
    setup.host.start();
    setup.host.reply(old, Value::Int(1));
    assert!(setup.printed().is_empty());
    setup.answer(Value::Int(2));
    assert_eq!(["2"], *setup.printed());
}

#[test]
fn crystal_workshop_places_objects_and_plays_its_own_moves() {
    let example = Path::new(env!("CARGO_MANIFEST_DIR")).join("../examples/CrystalWorkshop");
    let read = |name: &str| std::fs::read_to_string(example.join(name)).unwrap();
    let mut setup = Setup::new("crystal", &[("crystal-workshop/mod.json", &read("mod.json")), ("crystal-workshop/animations.json", &read("animations.json")),
        ("crystal-workshop/main.lua", &read("scripts/main.lua"))]);
    setup.host.start();
    let spire = 0xFF00_0010;
    let mut answered = 0;
    let mut settle = |setup: &mut Setup| while answered < setup.game.calls.borrow().len() {
        let (name, _, reply) = setup.game.calls.borrow()[answered].clone();
        answered += 1;
        let value = match name.split('.').next_back().unwrap() {
            "GetFormFromFile" => Value::Form(0x800),
            "IsInMenuMode" => Value::Bool(false),
            "GetAngleZ" => Value::Float(90.0),
            "PlaceAtMe" => Value::Form(spire),
            _ => Value::None,
        };
        if let Some(id) = reply {
            setup.host.reply(id, value);
        }
    };
    settle(&mut setup);
    setup.host.key(b'H', Instant::now());
    settle(&mut setup);
    assert_eq!(3, setup.names().iter().filter(|name| name.ends_with(".PlaceAtMe")).count());
    assert!(!setup.names().iter().any(|name| name.ends_with(".Delete")));

    setup.host.event("activate", &[("actor", Value::Form(PLAYER)), ("target", Value::Form(spire))]);
    setup.host.key(b'J', Instant::now());
    settle(&mut setup);
    let played: Vec<_> = setup.game.calls.borrow().iter().filter(|call| call.0 == "Debug.SendAnimationEvent").map(|call| call.1.clone()).collect();
    assert_eq!(vec![vec![Value::Form(PLAYER), Value::Text("crystal-workshop_Cheer".into())], vec![Value::Form(PLAYER), Value::Text("crystal-workshop_Bow".into())]], played);

    // Beim zweiten Mal bleibt das Fass stehen.
    setup.host.key(b'H', Instant::now());
    settle(&mut setup);
    assert_eq!(5, setup.names().iter().filter(|name| name.ends_with(".PlaceAtMe")).count());
    setup.assert_running();
}

#[test]
fn moves_have_own_and_original_names() {
    let mut setup = Setup::new("moves", &[("a/mod.json", r#"{"skmod":1,"id":"a","name":"A"}"#), ("a/animations.json", r#"[{"id":"Nod","like":"IdleWave"}]"#),
        ("a/main.lua", r#"play(player, "nod") play(player, "IdleWave") stop(player) print(pcall(play, "nod")) print(pcall(play, player))"#)]);
    setup.host.start();
    let sent: Vec<_> = setup.game.calls.borrow().iter().map(|call| call.1[1].clone()).collect();
    assert_eq!(["a_Nod", "IdleWave", "IdleForceDefaultState"].map(|name| Value::Text(name.into())).to_vec(), sent);
    assert!(setup.printed().iter().all(|line| line.contains("false") && line.contains("play")), "{:?}", setup.printed());
    setup.assert_running();
}

#[test]
fn travel_leads_to_own_worlds_and_back() {
    let worlds = r#"[{"id":"Isle","map":"a.png"},{"id":"Cave","map":"b.png"}]"#;
    let mut setup = Setup::new("travel", &[("a/mod.json", r#"{"skmod":1,"id":"a","name":"A"}"#), ("a/worlds.json", worlds),
        ("a/main.lua", r#"travel("cave") travel() print(pcall(travel, "Berg")) print(pcall(travel, "1"))"#)]);
    setup.host.start();
    for _ in 0..3 {
        for _ in 0..2 {
            if setup.game.calls.borrow().last().is_some_and(|call| call.2.is_some()) {
                setup.answer(Value::Form(0x0200_0801));
            }
        }
    }
    setup.assert_running();
    let calls = setup.game.calls.borrow();
    let moves: Vec<_> = calls.iter().filter(|call| call.0.ends_with(".MoveTo")).map(|call| (call.0.as_str(), call.1[0].clone())).collect();
    assert_eq!([("2000801.MoveTo", Value::Form(PLAYER)), ("14.MoveTo", Value::Form(0x0200_0801)), ("14.MoveTo", Value::Form(0x0200_0801))], moves[..]);
    assert!(setup.printed().iter().all(|line| line.starts_with("false") && line.contains("steht nicht in der worlds.json")), "{:?}", setup.printed());
    assert_eq!(2, setup.printed().len());
}

/// Jeder Bildeffekt der Anleitung und der mitgelieferten Mod lässt sich übersetzen.
#[test]
fn documented_effects_work() {
    let root = Path::new(env!("CARGO_MANIFEST_DIR")).join("..");
    let guide = std::fs::read_to_string(root.join("docs/skmod.md")).unwrap().replace("\r\n", "\n");
    let examples: Vec<_> = guide.split("```hlsl\n").skip(1).map(|rest| rest.split("```").next().unwrap()).collect();
    assert_eq!(3, examples.len());
    for example in examples {
        let setup = Setup::new("effect-guide", &[("a/mod.json", r#"{"skmod":1,"id":"a","name":"A","settings":{"strength":{"value":0.5},"amount":0.0}}"#), ("a/effects/x.hlsl", example)]);
        assert_eq!(None, setup.host.status()[0].error, "{example}");
    }
    let example = |file: &str| std::fs::read_to_string(root.join("examples/ComicSight").join(file)).unwrap();
    let files = [("a/mod.json", example("mod.json")), ("a/main.lua", example("scripts/main.lua")),
        ("a/effects/colors.hlsl", example("effects/colors.hlsl")), ("a/effects/ink.hlsl", example("effects/ink.hlsl"))];
    let mut setup = Setup::new("comic", &files.each_ref().map(|(name, text)| (*name, text.as_str())));
    setup.host.start();
    setup.assert_running();
    let on = |setup: &Setup| setup.host.effects().iter().map(|effect| effect.is_on()).collect::<Vec<_>>();
    assert_eq!(vec![true, true], on(&setup));
    setup.host.key(setup.host.keys()[0], Instant::now());
    setup.answer(Value::Bool(false));
    assert_eq!(vec![false, false], on(&setup));
}

#[test]
fn delivered_shaders_work_and_mistakes_are_reported() {
    let folder = Path::new(env!("CARGO_MANIFEST_DIR")).join("../examples/SwiftSkyrim");
    let mut files = vec![("a/mod.json".to_string(), std::fs::read_to_string(folder.join("mod.json")).unwrap())];
    for file in std::fs::read_dir(folder.join("shaders")).unwrap().flatten() {
        files.push((format!("a/shaders/{}", file.file_name().to_string_lossy()), std::fs::read_to_string(file.path()).unwrap()));
    }
    files.push(("b/mod.json".into(), r#"{"skmod":1,"id":"b","name":"B"}"#.into()));
    files.push(("b/shaders/0123456789abcdef.hlsl".into(), "float4 main() : SV_Target\n{ return x; }".into()));
    let mut setup = Setup::new("shaders", &files.iter().map(|(name, text)| (name.as_str(), text.as_str())).collect::<Vec<_>>());
    setup.host.start();
    let status = setup.host.status();
    assert_eq!(("running", None), (status[0].state, status[0].error.clone()));
    assert!(status[1].error.as_ref().unwrap().starts_with("shaders/0123456789abcdef.hlsl:2: "));
}

#[test]
fn effects_need_no_script_and_follow_the_game() {
    let mut setup = Setup::new("effects", &[
        ("a/mod.json", r#"{"skmod":1,"id":"a","name":"A","settings":{"strength":{"value":0.5,"min":0.0,"max":1.0},"größe":3,"art":"x"}}"#),
        ("a/effects/b.hlsl", "float4 effect(float2 uv) { return color(uv) * strength; }"), ("a/effects/liesmich.txt", "nichts"),
        ("b/mod.json", r#"{"skmod":1,"id":"b","name":"B","settings":{"level":1,"lit":true}}"#),
        ("b/effects/x.hlsl", "float4 effect(float2 uv) { return lit ? level : 0; }"),
        ("b/main.lua", r#"print(effects.x.on, effects.x.level) effects.x.level = 3 effects.x.lit = false after(1, function() effects.x.levl = 1 end)"#),
        ("c/mod.json", r#"{"skmod":1,"id":"c","name":"C"}"#), ("c/effects/x.hlsl", "float4 effect(float2 uv)\n{ return x; }"),
        ("settings.json", r#"{"a":{"strength":0.75}}"#)]);
    let effects = setup.host.effects();
    assert_eq!(2, effects.len());
    assert!(!effects[0].is_on());
    setup.host.start();
    assert_eq!(None, setup.host.status()[1].error);
    assert_eq!((true, Some(0.75), Some(3.0), Some(0.0)), (effects[0].is_on(), effects[0].get("strength"), effects[1].get("level"), effects[1].get("lit")));
    assert!(setup.game.lines.borrow().iter().any(|line| line == "b: true\t1.0" || line == "b: true 1.0"));
    let status = setup.host.status();
    assert_eq!(["running", "running", "failed"], [status[0].state, status[1].state, status[2].state]);
    assert!(status[2].error.as_ref().unwrap().starts_with("effects/x.hlsl:2: "));

    setup.host.tick(after(2));
    let error = setup.host.status()[1].error.clone().unwrap();
    assert!(error.starts_with("main.lua:1: ") && error.contains("on, level, lit"), "{error}");
    // Eine angehaltene Mod lässt keinen Effekt zurück, die andere läuft weiter.
    assert!(effects[0].is_on() && !effects[1].is_on());
    setup.host.stop();
    assert!(!effects[0].is_on());
    setup.host.start();
    assert_eq!(Some(3.0), effects[1].get("level"));
}

/// Jedes Lua-Beispiel der Anleitung läuft an und reagiert auf alle Ereignisse, ohne einen Fehler zu melden.
#[test]
fn documented_examples_work() {
    let guide = std::fs::read_to_string(Path::new(env!("CARGO_MANIFEST_DIR")).join("../docs/skmod.md")).unwrap().replace("\r\n", "\n");
    let examples: Vec<_> = guide.split("```lua\n").skip(1).map(|rest| rest.split("```").next().unwrap()).collect();
    assert!(examples.len() > 5);
    for (index, example) in examples.iter().enumerate() {
        // Eine zweite Mod hört zu und antwortet, so wirken auch Beispiele, die nur Nachrichten verschicken oder erwarten.
        let mut setup = Setup::new(&format!("guide{index}"), &[
            ("a/mod.json", r#"{"skmod":1,"id":"a","name":"A","settings":{"gold":10,"strength":0.5,"amount":0.0}}"#), ("a/main.lua", example),
            ("a/effects/fading.hlsl", "float4 effect(float2 uv) { return amount; }"),
            ("a/worlds.json", r#"[{"id":"MistIsle","name":"Nebelinsel","map":"isle.png"}]"#),
            ("meine-erste-mod/mod.json", r#"{"skmod":1,"id":"meine-erste-mod","name":"B"}"#),
            ("meine-erste-mod/main.lua", r#"on("a:level", function(data) papyrus.Game.Received(data.level) end) after(1, function() send("level", { level = 5 }) end)"#)]);
        setup.host.start();
        setup.host.tick(after(60));
        for event in nordcore::events::names() {
            setup.host.event(event, &[("killer", Value::Form(PLAYER)), ("victim", Value::Form(ENEMY)), ("actor", Value::Form(PLAYER)),
                ("target", Value::Form(ENEMY)), ("item", Value::Form(0xF)), ("count", Value::Int(100)), ("to", Value::Form(PLAYER)), ("attacker", Value::Form(PLAYER)),
                ("name", Value::Text("Level Increases".into())), ("value", Value::Int(5)), ("hours", Value::Float(8.0)), ("sneak", Value::Bool(true))]);
        }
        setup.host.tick(after(61));
        for key in setup.host.keys() {
            setup.host.key(key, Instant::now());
        }
        let mut answered = 0;
        while answered < setup.game.calls.borrow().len() {
            let (name, _, reply) = setup.game.calls.borrow()[answered].clone();
            let value = match name.split('.').next_back().unwrap() {
                "GetFormFromFile" => Value::Form(0x800),
                "GetActorValuePercentage" => Value::Float(0.25),
                "IsInCombat" => Value::Bool(true),
                "IsInMenuMode" => Value::Bool(false),
                "HasSpell" => Value::Bool(false),
                "GetCurrentGameTime" => Value::Float(1.5),
                "GetLevel" | "GetItemCount" => Value::Int(0),
                _ => Value::None,
            };
            if let Some(id) = reply {
                setup.host.reply(id, value);
            }
            answered += 1;
        }
        setup.host.memory();
        let status = setup.host.status().remove(0);
        assert_eq!(None, status.error, "{example}");
        assert!(!setup.names().is_empty() || !setup.printed().is_empty(), "Beispiel tut nichts: {example}");
    }
}
