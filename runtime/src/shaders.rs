//! Tauscht einzelne Shader von Skyrim gegen eigene aus Mods. Damit lässt sich ein Schritt beim Zeichnen anders oder schneller rechnen.
//!
//! Erkannt wird ein Shader an der Prüfsumme seines fertigen Codes, sie steht im Dateinamen. Gehört sie zu keinem Shader dieser
//! Spielfassung, passiert nichts. So kann eine Mod nie den falschen treffen.

use crate::effects;
use crate::engine;
use std::collections::HashMap;
use std::ffi::c_void;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, AtomicUsize, Ordering};
use std::sync::{Mutex, OnceLock};
use windows::Win32::Graphics::Direct3D11::ID3D11Device;
use windows::core::{HRESULT, Interface, s};

pub const FOLDER: &str = "shaders";
/// Wo `CreatePixelShader` und `CreateComputeShader` in der Funktionstabelle eines `ID3D11Device` stehen.
const CREATE: [usize; 2] = [15, 18];

struct Shader {
    /// Prüfsumme des Shaders, an dessen Stelle dieser tritt.
    replaces: u64,
    /// Zum Beispiel „meine-mod/shaders/nebel.0123456789abcdef.hlsl“, für das Protokoll.
    name: String,
    code: Vec<u8>,
    used: AtomicBool,
}

static SHADERS: OnceLock<Vec<Shader>> = OnceLock::new();
static CREATE_DEVICE: AtomicUsize = AtomicUsize::new(0);
static ORIGINALS: [AtomicUsize; 2] = [const { AtomicUsize::new(0) }; 2];

/// FNV-1a mit 64 Bit.
pub fn checksum(code: &[u8]) -> u64 {
    code.iter().fold(0xcbf2_9ce4_8422_2325, |sum, byte| (sum ^ u64::from(*byte)).wrapping_mul(0x100_0000_01b3))
}

fn files(folder: &Path) -> Vec<PathBuf> {
    let mut files: Vec<_> = std::fs::read_dir(folder.join(FOLDER)).into_iter().flatten().flatten().map(|entry| entry.path())
        .filter(|path| path.extension().is_some_and(|extension| extension.eq_ignore_ascii_case("hlsl")) && path.is_file()).collect();
    files.sort();
    files
}

pub fn exist(folder: &Path) -> bool {
    !files(folder).is_empty()
}

/// Übersetzt alle Shader einer Mod. Ist einer fehlerhaft, gilt keiner davon, denn oft gehören sie zusammen.
fn load(folder: &Path) -> Result<Vec<Shader>, String> {
    let results: Vec<_> = std::thread::scope(|scope| {
        let work: Vec<_> = files(folder).into_iter().map(|path| scope.spawn(move || load_one(&path))).collect();
        work.into_iter().map(|work| work.join().unwrap_or_else(|_| Err("Ein Shader ließ sich nicht übersetzen.".into()))).collect()
    });
    let id = folder.file_name().unwrap_or_default().to_string_lossy();
    results.into_iter().map(|result| result.map(|(file, replaces, code)| Shader { replaces, name: format!("{id}/{file}"), code, used: AtomicBool::new(false) })).collect()
}

fn load_one(path: &Path) -> Result<(String, u64, Vec<u8>), String> {
    let name = path.file_stem().unwrap_or_default().to_string_lossy();
    let file = format!("{FOLDER}/{name}.hlsl");
    let sum = name.rsplit('.').next().filter(|sum| sum.len() == 16).and_then(|sum| u64::from_str_radix(sum, 16).ok())
        .ok_or_else(|| format!("{file}: Vor „.hlsl“ muss die Prüfsumme des Shaders stehen, den die Datei ersetzt, zum Beispiel „nebel.0123456789abcdef.hlsl“."))?;
    let text = crate::mods::read(path)?;
    let target = if text.contains("[numthreads") { s!("cs_5_0") } else { s!("ps_5_0") };
    // Dieselbe Datei wird beim Start und noch einmal für den Spielbericht gebraucht.
    static DONE: Mutex<Option<HashMap<String, Result<Vec<u8>, String>>>> = Mutex::new(None);
    let done = |text: &str| DONE.lock().ok()?.as_ref()?.get(text).cloned();
    let code = done(&text).unwrap_or_else(|| {
        let code = effects::translate(&format!("#line 1 \"{file}\"\n{text}"), s!("main"), target);
        if let Ok(mut done) = DONE.lock() {
            done.get_or_insert_default().insert(text, code.clone());
        }
        code
    });
    code.map(|code| (file.clone(), sum, code)).map_err(|errors| effects::explain(&errors, &file))
}

/// Der erste Fehler in den Shadern dieser Mod.
pub fn check(folder: &Path) -> Result<(), String> {
    load(folder).map(drop)
}

/// Eine Zeile für das Protokoll je Shader, sobald das Spiel seine angelegt hat.
pub fn summary() -> Vec<String> {
    SHADERS.get().into_iter().flatten().map(|shader| {
        format!("{}: {}", shader.name, if shader.used.load(Ordering::Acquire) { "ersetzt Skyrims Shader" } else { "wird nicht gebraucht, diesen Shader hat Skyrim nicht angelegt" })
    }).collect()
}

/// Muss laufen, bevor Skyrim die Grafikkarte anspricht. Ohne Mods mit Shadern bleibt alles, wie es ist.
///
/// # Safety
/// `base` muss das geladene Spiel sein.
pub unsafe fn install(base: usize, mods: &Path) {
    let mut folders: Vec<_> = std::fs::read_dir(mods).into_iter().flatten().flatten().map(|entry| entry.path()).filter(|path| exist(path)).collect();
    folders.sort();
    // Fehler meldet später der Host, der jede Mod noch einmal prüft.
    let mut shaders: Vec<Shader> = Vec::new();
    for shader in folders.iter().filter_map(|folder| load(folder).ok()).flatten() {
        if !shaders.iter().any(|own| own.replaces == shader.replaces) {
            shaders.push(shader);
        }
    }
    if shaders.is_empty() || SHADERS.set(shaders).is_err() {
        return;
    }
    // SAFETY: Die Stelle gehört zur Importtabelle des Spiels und wird erst danach benutzt.
    unsafe {
        if let Some(slot) = engine::import(base, "D3D11CreateDeviceAndSwapChain") {
            CREATE_DEVICE.store(*slot, Ordering::Release);
            engine::write(slot as usize, &(create_device as *const () as usize).to_le_bytes());
        }
    }
}

type Pointer = *mut c_void;
type CreateDevice = extern "system" fn(Pointer, i32, Pointer, u32, Pointer, u32, u32, Pointer, *mut Pointer, *mut Pointer, Pointer, *mut Pointer) -> HRESULT;
type CreateShader = extern "system" fn(Pointer, *const u8, usize, Pointer, *mut Pointer) -> HRESULT;

#[allow(clippy::too_many_arguments)]
extern "system" fn create_device(adapter: Pointer, driver: i32, software: Pointer, flags: u32, levels: Pointer, count: u32, sdk: u32, kind: Pointer,
    chain: *mut Pointer, device: *mut Pointer, level: Pointer, context: *mut Pointer) -> HRESULT {
    // SAFETY: Die Funktion, die vorher eingetragen war, mit genau den Werten, die Skyrim übergeben hat.
    unsafe {
        let original: CreateDevice = std::mem::transmute(CREATE_DEVICE.load(Ordering::Acquire));
        let result = original(adapter, driver, software, flags, levels, count, sdk, kind, chain, device, level, context);
        if result.is_ok() && !device.is_null() && let Some(device) = ID3D11Device::from_raw_borrowed(&*device) {
            watch(device);
        }
        result
    }
}

/// Schaltet sich vor das Anlegen von Shadern.
unsafe fn watch(device: &ID3D11Device) {
    let table = Interface::vtable(device) as *const _ as *const usize;
    for (index, own) in [create::<0> as *const () as usize, create::<1> as *const () as usize].into_iter().enumerate() {
        // SAFETY: Jedes Gerät hat diese Einträge.
        unsafe {
            let slot = table.add(CREATE[index]);
            if *slot != own {
                ORIGINALS[index].store(*slot, Ordering::Release);
                engine::write(slot as usize, &own.to_le_bytes());
            }
        }
    }
}

extern "system" fn create<const KIND: usize>(device: Pointer, code: *const u8, length: usize, linkage: Pointer, result: *mut Pointer) -> HRESULT {
    // SAFETY: Die Funktion, die vorher eingetragen war. Skyrim übergibt gültigen Code mit passender Länge.
    unsafe {
        let original: CreateShader = std::mem::transmute(ORIGINALS[KIND].load(Ordering::Acquire));
        if !code.is_null() && !result.is_null() && let Some(shaders) = SHADERS.get() {
            let sum = checksum(std::slice::from_raw_parts(code, length));
            if let Some(shader) = shaders.iter().find(|shader| shader.replaces == sum)
                && original(device, shader.code.as_ptr(), shader.code.len(), linkage, result).is_ok() {
                shader.used.store(true, Ordering::Release);
                return HRESULT(0);
            }
        }
        original(device, code, length, linkage, result)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use windows::Win32::Graphics::Direct3D::D3D_DRIVER_TYPE_WARP;
    use windows::Win32::Graphics::Direct3D11::*;

    const RED: &str = "float4 main() : SV_Target { return float4(1, 0, 0, 1); }";

    fn folder(name: &str, files: &[(&str, &str)]) -> PathBuf {
        let folder = std::env::temp_dir().join(format!("nordcore-shaders-{name}-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&folder);
        for (file, text) in files {
            let file = folder.join(file);
            std::fs::create_dir_all(file.parent().unwrap()).unwrap();
            std::fs::write(file, text).unwrap();
        }
        folder
    }

    #[test]
    fn only_the_named_shader_is_replaced() {
        assert_eq!(0xaf63_dc4c_8601_ec8c, checksum(b"a"));
        let known = effects::translate(RED, s!("main"), s!("ps_5_0")).unwrap();
        let other = effects::translate("float4 main() : SV_Target { return 0.5; }", s!("main"), s!("ps_5_0")).unwrap();
        let blue = "float4 main() : SV_Target { return float4(0, 0, 1, 1); }";
        let mods = folder("swap", &[(&format!("a/shaders/rot.{:016x}.hlsl", checksum(&known)), blue), ("a/shaders/fremd.0000000000000001.hlsl", RED), ("b/shaders/falsch.hlsl", RED)]);
        assert!(check(&mods.join("b")).unwrap_err().starts_with("shaders/falsch.hlsl: Vor"));
        unsafe {
            install(crate::plugin::program_base(), &mods);
            let mut device = None;
            D3D11CreateDevice(None, D3D_DRIVER_TYPE_WARP, Default::default(), Default::default(), None, D3D11_SDK_VERSION, Some(&mut device), None, None).unwrap();
            let device = device.unwrap();
            watch(&device);
            let (mut first, mut second) = (None, None);
            device.CreatePixelShader(&known, None, Some(&mut first)).unwrap();
            assert_eq!(1, summary().iter().filter(|line| line.contains("rot.") && line.ends_with("ersetzt Skyrims Shader")).count());
            device.CreatePixelShader(&other, None, Some(&mut second)).unwrap();
            assert!(first.is_some() && second.is_some());
            assert!(device.CreatePixelShader(&[1, 2, 3], None, Some(&mut second)).is_err());
        }
        assert!(summary().iter().any(|line| line.starts_with("a/shaders/fremd.") && line.contains("nicht gebraucht")));
        let _ = std::fs::remove_dir_all(mods);
    }

    #[test]
    fn mistakes_name_the_line_and_compute_shaders_are_recognised() {
        let mods = folder("check", &[("a/shaders/x.0123456789abcdef.hlsl", "float4 main() : SV_Target\n{ return x; }"),
            ("b/shaders/0123456789abcdef.hlsl", "RWTexture2D<float4> o : register(u0);\n[numthreads(8, 8, 1)]\nvoid main(uint3 at : SV_DispatchThreadID) { o[at.xy] = 0; }")]);
        assert!(check(&mods.join("a")).unwrap_err().starts_with("shaders/x.0123456789abcdef.hlsl:2: "));
        assert_eq!(Ok(()), check(&mods.join("b")));
        let _ = std::fs::remove_dir_all(mods);
    }
}
