//! Prüft Skript-Mods ohne Spiel. Papyrus ist hier nachgestellt.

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
        ("dot", "player.GetLevel()", "main.lua:1: Schreibe einen Doppelpunkt"),
        ("setting", "print(settings.gld)", "main.lua:1: In mod.json fehlt"),
        ("change", "player.x = 1", "main.lua:1: An einer Form"),
        ("table", "player:AddItem({})", "main.lua:1: Papyrus kann mit"),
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

/// Jedes Lua-Beispiel der Anleitung läuft an und reagiert auf alle Ereignisse, ohne einen Fehler zu melden.
#[test]
fn documented_examples_work() {
    let guide = std::fs::read_to_string(Path::new(env!("CARGO_MANIFEST_DIR")).join("../docs/skmod.md")).unwrap().replace("\r\n", "\n");
    let examples: Vec<_> = guide.split("```lua\n").skip(1).map(|rest| rest.split("```").next().unwrap()).collect();
    assert!(examples.len() > 5);
    for (index, example) in examples.iter().enumerate() {
        let mut setup = Setup::script(&format!("guide{index}"), example);
        setup.host.tick(after(60));
        for event in nordcore::mods::EVENTS {
            setup.host.event(event, &[("killer", Value::Form(PLAYER)), ("victim", Value::Form(ENEMY)), ("actor", Value::Form(PLAYER)),
                ("target", Value::Form(ENEMY)), ("item", Value::Form(0xF)), ("count", Value::Int(100)), ("to", Value::Form(PLAYER))]);
        }
        let mut answered = 0;
        while answered < setup.game.calls.borrow().len() {
            let (name, _, reply) = setup.game.calls.borrow()[answered].clone();
            let value = match name.split('.').next_back().unwrap() {
                "GetFormFromFile" => Value::Form(0x800),
                "IsInCombat" => Value::Bool(true),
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
        let status = setup.host.status().remove(0);
        assert_eq!(None, status.error, "{example}");
        assert!(!setup.names().is_empty() || !setup.printed().is_empty(), "Beispiel tut nichts: {example}");
    }
}
