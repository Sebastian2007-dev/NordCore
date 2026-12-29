//! Eigene Bildeffekte: kleine HLSL-Dateien aus Mods, die Skyrims fertiges 3D-Bild verändern, bevor die Menüs darüberkommen.
//! Hier steht alles, was ohne Spiel auskommt. Wo und wann gezeichnet wird, regelt `picture`.

use serde_json::Value;
use std::path::Path;
use std::sync::{Arc, Mutex, MutexGuard};
use std::time::Instant;
use windows::Win32::Graphics::Direct3D::Fxc::{D3DCOMPILE_ENABLE_BACKWARDS_COMPATIBILITY, D3DCOMPILE_OPTIMIZATION_LEVEL3, D3DCompile};
use windows::Win32::Graphics::Direct3D::{D3D11_SRV_DIMENSION_TEXTURE2D, D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST, ID3DBlob};
use windows::Win32::Graphics::Direct3D11::*;
use windows::Win32::Graphics::Dxgi::Common::{DXGI_FORMAT, DXGI_FORMAT_R24_UNORM_X8_TYPELESS, DXGI_FORMAT_R24G8_TYPELESS, DXGI_FORMAT_R32_FLOAT, DXGI_FORMAT_R32_TYPELESS};
use windows::core::{Interface, PCSTR, s};

pub const FOLDER: &str = "effects";
const HEAD: &str = include_str!("effect.hlsl");
/// Ein Dreieck, das das ganze Bild bedeckt.
const CORNERS: &str = "float4 main(uint id : SV_VertexID) : SV_Position { return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1); }";
const MAX_VALUES: usize = 256;

pub struct Effect {
    pub name: String,
    code: Vec<u8>,
    /// Die Einstellungen der Mod, die der Effekt unter ihrem Namen benutzen kann, mit ihrem Startwert.
    values: Vec<(String, f32)>,
    state: Mutex<State>,
}

struct State {
    on: bool,
    values: Vec<f32>,
}

impl Effect {
    fn state(&self) -> MutexGuard<'_, State> {
        self.state.lock().unwrap_or_else(|error| error.into_inner())
    }

    pub fn is_on(&self) -> bool {
        self.state().on
    }

    pub fn switch(&self, on: bool) {
        self.state().on = on;
    }

    /// Alles wieder wie in der mod.json.
    pub fn reset(&self, on: bool) {
        *self.state() = State { on, values: self.values.iter().map(|(_, value)| *value).collect() };
    }

    pub fn names(&self) -> impl Iterator<Item = &str> {
        self.values.iter().map(|(name, _)| name.as_str())
    }

    pub fn get(&self, name: &str) -> Option<f32> {
        let index = self.values.iter().position(|(own, _)| own == name)?;
        Some(self.state().values[index])
    }

    pub fn set(&self, name: &str, value: f32) -> bool {
        let index = self.values.iter().position(|(own, _)| own == name);
        if let Some(index) = index {
            self.state().values[index] = value;
        }
        index.is_some()
    }
}

/// Liest und übersetzt alle Effekte einer Mod. Der Name eines Effekts ist sein Dateiname.
pub fn load<'a>(folder: &Path, settings: impl Iterator<Item = (&'a String, &'a Value)>) -> Result<Vec<Arc<Effect>>, String> {
    let values: Vec<_> = settings.filter(|(name, _)| is_name(name)).filter_map(|(name, value)| Some((name.clone(), number(value)?))).collect();
    if values.len() > MAX_VALUES {
        return Err(format!("Ein Bildeffekt kann höchstens {MAX_VALUES} Einstellungen benutzen."));
    }
    let mut files: Vec<_> = std::fs::read_dir(folder.join(FOLDER)).into_iter().flatten().flatten().map(|entry| entry.path()).filter(|path| is_effect(path)).collect();
    files.sort();
    files.iter().map(|path| {
        let name = path.file_stem().unwrap_or_default().to_string_lossy().into_owned();
        let text = crate::mods::read(path)?;
        let code = compile(&format!("{}/{name}.hlsl", FOLDER), &text, &values)?;
        Ok(Arc::new(Effect { name, code, state: Mutex::new(State { on: false, values: values.iter().map(|(_, value)| *value).collect() }), values: values.clone() }))
    }).collect()
}

pub fn exist(folder: &Path) -> bool {
    std::fs::read_dir(folder.join(FOLDER)).into_iter().flatten().flatten().any(|entry| is_effect(&entry.path()))
}

fn is_effect(path: &Path) -> bool {
    path.extension().is_some_and(|extension| extension.eq_ignore_ascii_case("hlsl")) && path.is_file()
}

fn is_name(name: &str) -> bool {
    name.starts_with(|c: char| c.is_ascii_alphabetic()) && name.chars().all(|c| c.is_ascii_alphanumeric() || c == '_')
}

fn number(value: &Value) -> Option<f32> {
    match value {
        Value::Bool(flag) => Some(f32::from(u8::from(*flag))),
        value => value.as_f64().map(|number| number as f32),
    }
}

/// Der fertige Code für die Grafikkarte oder der erste Fehler mit Datei und Zeile.
fn compile(file: &str, text: &str, values: &[(String, f32)]) -> Result<Vec<u8>, String> {
    let names: String = values.iter().map(|(name, _)| format!("float {name};\n")).collect();
    let block = if names.is_empty() { names } else { format!("#line 1 \"settings\"\ncbuffer nc_values : register(b1) {{\n{names}}};\n") };
    let source = format!("{HEAD}\n{block}#line 1 \"{file}\"\n{text}\n#line 1 \"nordcore\"\n\
        float4 nc_main(float4 place : SV_Position) : SV_Target {{ return float4(effect(place.xy * pixel).rgb, 1); }}\n");
    translate(&source, s!("nc_main"), s!("ps_5_0")).map_err(|text| explain(&text, file))
}

pub fn translate(source: &str, entry: PCSTR, target: PCSTR) -> Result<Vec<u8>, String> {
    let (mut code, mut errors) = (None, None);
    // SAFETY: Quelle und Ausgaben sind gültig. Ohne Include-Handler kann eine Mod keine anderen Dateien einlesen.
    let result = unsafe {
        D3DCompile(source.as_ptr().cast(), source.len(), s!("nordcore"), None, None, entry, target,
            D3DCOMPILE_OPTIMIZATION_LEVEL3 | D3DCOMPILE_ENABLE_BACKWARDS_COMPATIBILITY, 0, &mut code, Some(&mut errors))
    };
    match (result, code) {
        (Ok(()), Some(code)) => Ok(content(&code).to_vec()),
        (result, _) => Err(errors.map_or_else(|| format!("{result:?}"), |text| String::from_utf8_lossy(content(&text)).trim_end_matches('\0').to_string())),
    }
}

fn content(blob: &ID3DBlob) -> &[u8] {
    // SAFETY: Der Block gehört `blob` und lebt so lange wie er.
    unsafe { std::slice::from_raw_parts(blob.GetBufferPointer().cast(), blob.GetBufferSize()) }
}

/// Aus „C:\...\effects/a.hlsl(3,8-12): error X3004: undeclared identifier 'x'“ wird „effects/a.hlsl:3: undeclared identifier 'x'“.
pub fn explain(errors: &str, file: &str) -> String {
    let line = errors.lines().find(|line| line.contains(": error")).or(errors.lines().next()).unwrap_or_default();
    let Some((place, text)) = line.split_once(": error") else { return format!("{file}: {line}") };
    let text = text.split_once(": ").map_or(text, |(_, text)| text).trim();
    if text.contains("'effect'") {
        return format!("{file}: Die Funktion fehlt oder passt nicht. Sie muss „float4 effect(float2 uv)“ heißen und eine Farbe zurückgeben. ({text})");
    }
    let number: String = place.rsplit_once('(').map(|(_, numbers)| numbers.chars().take_while(char::is_ascii_digit).collect()).unwrap_or_default();
    match place {
        place if place.contains("settings(") => format!("mod.json: Eine Einstellung heißt wie etwas, das es in Bildeffekten schon gibt. Gib ihr einen anderen Namen. ({text})"),
        _ if number.is_empty() => format!("{file}: {text}"),
        _ => format!("{file}:{number}: {text}"),
    }
}

/// Der Abstand jedes Bildpunkts zur Kamera, wie Skyrim ihn beim Zeichnen hinterlässt.
pub struct Depth<'a> {
    pub view: &'a ID3D11DepthStencilView,
    pub near: f32,
    pub far: f32,
}

#[repr(C)]
struct Frame {
    size: [f32; 2],
    pixel: [f32; 2],
    time: f32,
    near: f32,
    far: f32,
    unused: f32,
}

/// Zeichnet Effekte auf das Bild, das im Spiel gerade als Ziel eingestellt ist.
pub struct Painter {
    context: ID3D11DeviceContext1,
    device: ID3D11Device1,
    /// Eigene Einstellungen der Grafikkarte. So bleibt alles, was Skyrim eingestellt hat, unberührt.
    state: ID3DDeviceContextState,
    corners: ID3D11VertexShader,
    shaders: Vec<ID3D11PixelShader>,
    samplers: [Option<ID3D11SamplerState>; 2],
    raster: ID3D11RasterizerState,
    frame: ID3D11Buffer,
    values: ID3D11Buffer,
    /// Ein Effekt kann nicht gleichzeitig aus dem Bild lesen und hineinschreiben, deshalb liest er aus einer Kopie.
    copy: Option<(D3D11_TEXTURE2D_DESC, ID3D11Texture2D, Option<ID3D11ShaderResourceView>)>,
    depth: Option<(ID3D11DepthStencilView, Option<ID3D11ShaderResourceView>)>,
    since: Instant,
}

impl Painter {
    pub fn new(context: &ID3D11DeviceContext, effects: &[Arc<Effect>]) -> windows::core::Result<Self> {
        // SAFETY: Alle Beschreibungen und Ausgaben sind gültig und gehören zum selben Gerät.
        unsafe {
            let device: ID3D11Device1 = context.GetDevice()?.cast()?;
            let single = if device.GetCreationFlags() & D3D11_CREATE_DEVICE_SINGLETHREADED.0 as u32 != 0 { D3D11_1_CREATE_DEVICE_CONTEXT_STATE_SINGLETHREADED.0 as u32 } else { 0 };
            let mut state = None;
            device.CreateDeviceContextState(single, &[device.GetFeatureLevel()], D3D11_SDK_VERSION, &ID3D11Device1::IID, None, Some(&mut state))?;
            let mut corners = None;
            let code = translate(CORNERS, s!("main"), s!("vs_5_0")).map_err(|text| windows::core::Error::new(windows::core::HRESULT(-1), text))?;
            device.CreateVertexShader(&code, None, Some(&mut corners))?;
            let shaders = effects.iter().map(|effect| {
                let mut shader = None;
                device.CreatePixelShader(&effect.code, None, Some(&mut shader))?;
                Ok(shader.expect("nach Erfolg gesetzt"))
            }).collect::<windows::core::Result<_>>()?;
            let sampler = |filter| {
                let mut sampler = None;
                let kind = D3D11_SAMPLER_DESC { Filter: filter, AddressU: D3D11_TEXTURE_ADDRESS_CLAMP, AddressV: D3D11_TEXTURE_ADDRESS_CLAMP,
                    AddressW: D3D11_TEXTURE_ADDRESS_CLAMP, MaxAnisotropy: 1, MaxLOD: f32::MAX, ..Default::default() };
                device.CreateSamplerState(&kind, Some(&mut sampler)).map(|()| sampler)
            };
            let mut raster = None;
            device.CreateRasterizerState(&D3D11_RASTERIZER_DESC { FillMode: D3D11_FILL_SOLID, CullMode: D3D11_CULL_NONE, ..Default::default() }, Some(&mut raster))?;
            let buffer = |size: usize| {
                let mut buffer = None;
                let kind = D3D11_BUFFER_DESC { ByteWidth: size as u32, BindFlags: D3D11_BIND_CONSTANT_BUFFER.0 as u32, ..Default::default() };
                device.CreateBuffer(&kind, None, Some(&mut buffer)).map(|()| buffer.expect("nach Erfolg gesetzt"))
            };
            Ok(Self {
                context: context.cast()?, state: state.expect("nach Erfolg gesetzt"), corners: corners.expect("nach Erfolg gesetzt"), shaders,
                samplers: [sampler(D3D11_FILTER_MIN_MAG_LINEAR_MIP_POINT)?, sampler(D3D11_FILTER_MIN_MAG_MIP_POINT)?], raster: raster.expect("nach Erfolg gesetzt"),
                frame: buffer(size_of::<Frame>())?, values: buffer(MAX_VALUES * 4)?, copy: None, depth: None, since: Instant::now(), device,
            })
        }
    }

    /// `effects` muss dieselbe Liste sein wie bei `new`.
    pub fn paint(&mut self, effects: &[Arc<Effect>], depth: Option<Depth>) -> windows::core::Result<()> {
        if !effects.iter().any(|effect| effect.is_on()) {
            return Ok(());
        }
        // SAFETY: Alle Objekte gehören zum selben Gerät. Am Ende gilt wieder, was Skyrim eingestellt hatte.
        unsafe {
            let mut target = [None];
            self.context.OMGetRenderTargets(Some(&mut target), None);
            let Some(view) = &target[0] else { return Ok(()) };
            let picture: ID3D11Texture2D = view.GetResource()?.cast()?;
            let (mut kind, mut view_kind) = Default::default();
            picture.GetDesc(&mut kind);
            view.GetDesc(&mut view_kind);
            if kind.SampleDesc.Count != 1 || kind.ArraySize != 1 {
                return Ok(());
            }
            self.prepare_copy(kind, view_kind.Format)?;
            let (near, far) = match &depth {
                Some(depth) if self.prepare_depth(depth.view) => (depth.near, depth.far),
                // Ohne Abstände gilt alles als weit weg.
                _ => {
                    self.depth = None;
                    (1e6, 1e6)
                }
            };
            let Some((_, copy, copy_view)) = &self.copy else { return Ok(()) };

            let mut before = None;
            self.context.SwapDeviceContextState(&self.state, Some(&mut before));
            let context = &self.context;
            let (width, height) = (kind.Width as f32, kind.Height as f32);
            let frame = Frame { size: [width, height], pixel: [1.0 / width, 1.0 / height], time: self.since.elapsed().as_secs_f32(), near, far, unused: 0.0 };
            context.UpdateSubresource(&self.frame, 0, None, (&raw const frame).cast(), 0, 0);
            context.IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
            context.VSSetShader(&self.corners, None);
            context.RSSetState(&self.raster);
            context.RSSetViewports(Some(&[D3D11_VIEWPORT { Width: width, Height: height, MaxDepth: 1.0, ..Default::default() }]));
            context.PSSetSamplers(0, Some(&self.samplers));
            context.PSSetConstantBuffers(0, Some(&[Some(self.frame.clone()), Some(self.values.clone())]));
            context.PSSetShaderResources(0, Some(&[copy_view.clone(), self.depth.as_ref().and_then(|(_, view)| view.clone())]));
            context.OMSetRenderTargets(Some(&target), None);
            for (effect, shader) in effects.iter().zip(&self.shaders) {
                let mut values = [0f32; MAX_VALUES];
                {
                    let state = effect.state();
                    if !state.on {
                        continue;
                    }
                    values[..state.values.len()].copy_from_slice(&state.values);
                }
                context.UpdateSubresource(&self.values, 0, None, values.as_ptr().cast(), 0, 0);
                context.CopyResource(copy, &picture);
                context.PSSetShader(shader, None);
                context.Draw(3, 0);
            }
            // Sonst bliebe das Bild hier in Benutzung und Skyrim könnte die Auflösung nicht mehr ändern.
            context.ClearState();
            context.SwapDeviceContextState(before.as_ref(), None);
        }
        Ok(())
    }

    unsafe fn prepare_copy(&mut self, kind: D3D11_TEXTURE2D_DESC, format: DXGI_FORMAT) -> windows::core::Result<()> {
        let kind = D3D11_TEXTURE2D_DESC { MipLevels: 1, Usage: D3D11_USAGE_DEFAULT, BindFlags: D3D11_BIND_SHADER_RESOURCE.0 as u32, CPUAccessFlags: 0, MiscFlags: 0, ..kind };
        if self.copy.as_ref().is_some_and(|(own, ..)| *own == kind) {
            return Ok(());
        }
        self.copy = None;
        let (mut copy, mut view) = (None, None);
        unsafe {
            self.device.CreateTexture2D(&kind, None, Some(&mut copy))?;
            let copy = copy.expect("nach Erfolg gesetzt");
            self.device.CreateShaderResourceView(&copy, Some(&view_of(format)), Some(&mut view))?;
            self.copy = Some((kind, copy, view));
        }
        Ok(())
    }

    /// Skyrim behält seinen Abstandspuffer, deshalb genügt eine Ansicht darauf, solange er derselbe bleibt.
    unsafe fn prepare_depth(&mut self, view: &ID3D11DepthStencilView) -> bool {
        if self.depth.as_ref().is_some_and(|(own, _)| own == view) {
            return true;
        }
        unsafe {
            let Some(texture) = view.GetResource().ok().and_then(|resource| resource.cast::<ID3D11Texture2D>().ok()) else { return false };
            let mut kind = Default::default();
            texture.GetDesc(&mut kind);
            let format = match kind.Format {
                DXGI_FORMAT_R24G8_TYPELESS => DXGI_FORMAT_R24_UNORM_X8_TYPELESS,
                DXGI_FORMAT_R32_TYPELESS => DXGI_FORMAT_R32_FLOAT,
                _ => return false,
            };
            let mut readable = None;
            if kind.SampleDesc.Count != 1 || self.device.CreateShaderResourceView(&texture, Some(&view_of(format)), Some(&mut readable)).is_err() {
                return false;
            }
            self.depth = Some((view.clone(), readable));
        }
        true
    }
}

fn view_of(format: DXGI_FORMAT) -> D3D11_SHADER_RESOURCE_VIEW_DESC {
    D3D11_SHADER_RESOURCE_VIEW_DESC {
        Format: format, ViewDimension: D3D11_SRV_DIMENSION_TEXTURE2D,
        Anonymous: D3D11_SHADER_RESOURCE_VIEW_DESC_0 { Texture2D: D3D11_TEX2D_SRV { MostDetailedMip: 0, MipLevels: 1 } },
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use windows::Win32::Graphics::Direct3D::D3D_DRIVER_TYPE_WARP;
    use windows::Win32::Graphics::Dxgi::Common::{DXGI_FORMAT_D24_UNORM_S8_UINT, DXGI_FORMAT_R8G8B8A8_UNORM, DXGI_SAMPLE_DESC};

    const SIZE: u32 = 8;

    fn effect(name: &str, text: &str, values: &[(&str, f32)]) -> Arc<Effect> {
        let values: Vec<_> = values.iter().map(|(name, value)| (name.to_string(), *value)).collect();
        let code = compile("effects/a.hlsl", text, &values).unwrap();
        let effect = Effect { name: name.into(), code, values, state: Mutex::new(State { on: false, values: Vec::new() }) };
        effect.reset(true);
        Arc::new(effect)
    }

    fn texture(device: &ID3D11Device, format: DXGI_FORMAT, bind: i32, data: &[u32]) -> ID3D11Texture2D {
        let kind = D3D11_TEXTURE2D_DESC { Width: SIZE, Height: SIZE, MipLevels: 1, ArraySize: 1, Format: format,
            SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 }, Usage: if bind == 0 { D3D11_USAGE_STAGING } else { D3D11_USAGE_DEFAULT },
            BindFlags: bind as u32, CPUAccessFlags: if bind == 0 { D3D11_CPU_ACCESS_READ.0 as u32 } else { 0 }, MiscFlags: 0 };
        let start = D3D11_SUBRESOURCE_DATA { pSysMem: data.as_ptr().cast(), SysMemPitch: SIZE * 4, SysMemSlicePitch: 0 };
        let mut texture = None;
        unsafe { device.CreateTexture2D(&kind, (!data.is_empty()).then_some(&raw const start), Some(&mut texture)) }.unwrap();
        texture.unwrap()
    }

    /// Ein nachgestelltes Bild auf einer Grafikkarte, die Windows nur berechnet: links dunkelrot, rechts dunkelgrün, unten nah und oben fern.
    struct Scene {
        device: ID3D11Device,
        context: ID3D11DeviceContext,
        picture: ID3D11Texture2D,
        target: Option<ID3D11RenderTargetView>,
        depth: ID3D11DepthStencilView,
    }

    impl Scene {
        fn new() -> Self {
            let (mut device, mut context, mut target, mut depth) = (None, None, None, None);
            unsafe {
                D3D11CreateDevice(None, D3D_DRIVER_TYPE_WARP, Default::default(), Default::default(), None, D3D11_SDK_VERSION, Some(&mut device), None, Some(&mut context)).unwrap();
                let (device, context) = (device.unwrap(), context.unwrap());
                let pixels: Vec<u32> = (0..SIZE * SIZE).map(|at| if at % SIZE < SIZE / 2 { 0xFF00_0064 } else { 0xFF00_6400 }).collect();
                let picture = texture(&device, DXGI_FORMAT_R8G8B8A8_UNORM, D3D11_BIND_RENDER_TARGET.0, &pixels);
                device.CreateRenderTargetView(&picture, None, Some(&mut target)).unwrap();
                // Bei 10 bis 1000 Einheiten liegt die Hälfte des Zahlenbereichs bei rund 20 Einheiten.
                let far: Vec<u32> = (0..SIZE * SIZE).map(|at| if at / SIZE < SIZE / 2 { 0xFF_FFFF } else { 0x7F_FFFF }).collect();
                let buffer = texture(&device, DXGI_FORMAT_R24G8_TYPELESS, D3D11_BIND_DEPTH_STENCIL.0 | D3D11_BIND_SHADER_RESOURCE.0, &far);
                let kind = D3D11_DEPTH_STENCIL_VIEW_DESC { Format: DXGI_FORMAT_D24_UNORM_S8_UINT, ViewDimension: D3D11_DSV_DIMENSION_TEXTURE2D, ..Default::default() };
                device.CreateDepthStencilView(&buffer, Some(&kind), Some(&mut depth)).unwrap();
                let depth = depth.unwrap();
                context.OMSetRenderTargets(Some(&[target.clone()]), &depth);
                context.IASetPrimitiveTopology(windows::Win32::Graphics::Direct3D::D3D_PRIMITIVE_TOPOLOGY_LINELIST);
                Self { device, context, picture, target, depth }
            }
        }

        fn paint(&self, painter: &mut Painter, effects: &[Arc<Effect>], depth: bool) {
            painter.paint(effects, depth.then_some(Depth { view: &self.depth, near: 10.0, far: 1000.0 })).unwrap();
        }

        /// Rot, Grün und Blau an dieser Stelle.
        fn at(&self, x: u32, y: u32) -> [u8; 3] {
            let copy = texture(&self.device, DXGI_FORMAT_R8G8B8A8_UNORM, 0, &[]);
            unsafe {
                self.context.CopyResource(&copy, &self.picture);
                let mut data = Default::default();
                self.context.Map(&copy, 0, D3D11_MAP_READ, 0, Some(&mut data)).unwrap();
                *data.pData.cast::<u8>().add((y * data.RowPitch + x * 4) as usize).cast()
            }
        }
    }

    #[test]
    fn effects_change_the_picture_one_after_the_other() {
        let scene = Scene::new();
        let effects = [
            effect("swap", "float4 effect(float2 uv) { return color(float2(1 - uv.x, uv.y)); }", &[]),
            effect("blue", "float4 effect(float2 uv) { return color(uv) + float4(0, 0, strength, 0) * lit; }", &[("lit", 1.0), ("strength", 0.2)]),
        ];
        let mut painter = Painter::new(&scene.context, &effects).unwrap();
        scene.paint(&mut painter, &effects, false);
        assert_eq!(([0, 100, 51], [100, 0, 51]), (scene.at(1, 1), scene.at(6, 1)));

        effects[0].switch(false);
        assert!(effects[1].set("strength", 0.4) && !effects[1].set("other", 1.0));
        scene.paint(&mut painter, &effects, false);
        assert_eq!([0, 100, 153], scene.at(1, 1));
        effects[1].switch(false);
        scene.paint(&mut painter, &effects, false);
        assert_eq!([0, 100, 153], scene.at(1, 1));
        effects[1].reset(true);
        assert_eq!(Some(0.2), effects[1].get("strength"));
    }

    #[test]
    fn distance_is_in_game_units_and_nothing_else_changes() {
        let scene = Scene::new();
        let effects = [effect("near", "float4 effect(float2 uv) { float d = depth(uv); return float4(d > 19 && d < 21, d > 990, d > 500000, 1); }", &[])];
        let mut painter = Painter::new(&scene.context, &effects).unwrap();
        scene.paint(&mut painter, &effects, true);
        assert_eq!(([0, 255, 0], [255, 0, 0]), (scene.at(1, 1), scene.at(1, 6)));
        unsafe {
            let (mut target, mut depth) = ([None], None);
            scene.context.OMGetRenderTargets(Some(&mut target), Some(&mut depth));
            assert_eq!((&scene.target, Some(&scene.depth)), (&target[0], depth.as_ref()));
            assert_eq!(windows::Win32::Graphics::Direct3D::D3D_PRIMITIVE_TOPOLOGY_LINELIST, scene.context.IAGetPrimitiveTopology());
        }
        // Ohne Abstände ist alles weit weg.
        scene.paint(&mut painter, &effects, false);
        assert_eq!([0, 255, 255], scene.at(1, 6));
    }

    #[test]
    fn mistakes_name_the_line() {
        let error = |text: &str, values: &[(String, f32)]| compile("effects/a.hlsl", text, values).unwrap_err();
        let text = error("float4 effect(float2 uv)\n{\n    return colr(uv);\n}", &[("strength".into(), 1.0)]);
        assert!(text.starts_with("effects/a.hlsl:3: ") && text.contains("colr"), "{text}");
        assert!(error("float4 efect(float2 uv) { return 1; }", &[]).contains("float4 effect(float2 uv)"));
        assert!(error("#include \"C:/Windows/win.ini\"\nfloat4 effect(float2 uv) { return 1; }", &[]).starts_with("effects/a.hlsl:1: "));
        let text = error("float4 effect(float2 uv) { return 1; }", &[("time".into(), 1.0)]);
        assert!(text.starts_with("mod.json: "), "{text}");
    }
}
