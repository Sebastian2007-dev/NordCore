//! Zeichnet die Bildeffekte im Spiel, gleich nach Skyrims letztem Schritt am 3D-Bild. Menüs und Anzeigen bleiben deshalb unverändert.

use crate::effects::{Depth, Effect, Painter};
use crate::engine;
use crate::mapping::Picture;
use crate::plugin::{guarded, warn};
use std::ffi::c_void;
use std::sync::{Arc, Mutex, OnceLock};
use windows::Win32::Graphics::Direct3D11::{ID3D11DepthStencilView, ID3D11DeviceContext};
use windows::core::Interface;

/// Skyrims Zeiger auf die Ansicht seines Abstandspuffers, in den Zeichendaten.
const DEPTH_VIEW: usize = 0x2010;
/// Die sichtbare Kamera in `camera` und ihr Sichtfeld darin: links, rechts, oben, unten, nah, fern.
const CAMERA: usize = 0x128;
const NEAR: usize = 0x160;
const FAR: usize = 0x164;

struct Stage {
    places: Picture,
    effects: Vec<Arc<Effect>>,
    painter: Mutex<State>,
}

enum State {
    New,
    Ready(Movable),
    Failed,
}

struct Movable(Painter);

// SAFETY: Direct3D-Objekte hängen an keinem Thread. Den Context benutzt nur der Thread, in dem Skyrim gerade selbst zeichnet.
unsafe impl Send for Movable {}

static STAGE: OnceLock<Stage> = OnceLock::new();

/// Zeigt diese Effekte ab jetzt an, sobald sie eingeschaltet sind.
///
/// # Safety
/// `places` muss aus `Picture::find` für das laufende Spiel stammen.
pub unsafe fn show(places: Picture, effects: Vec<Arc<Effect>>) -> Result<(), String> {
    if STAGE.set(Stage { places, effects, painter: Mutex::new(State::New) }).is_ok() && unsafe { engine::hook(places.site, on_picture as *const () as usize) } {
        Ok(())
    } else {
        Err("NordCore konnte sich nicht in Skyrims Bild einklinken, Bildeffekte fehlen deshalb.".into())
    }
}

extern "system" fn on_picture(target: u32) -> usize {
    let Some(stage) = STAGE.get() else { return 0 };
    // SAFETY: Das Ziel des ersetzten Aufrufs, mit genau dem Wert, den Skyrim übergeben hat.
    let result = unsafe { std::mem::transmute::<usize, extern "system" fn(u32) -> usize>(stage.places.site.target)(target) };
    guarded(|| unsafe { stage.paint() });
    result
}

impl Stage {
    unsafe fn paint(&self) {
        let Ok(mut state) = self.painter.try_lock() else { return };
        if matches!(*state, State::Failed) || !self.effects.iter().any(|effect| effect.is_on()) {
            return;
        }
        // SAFETY: Skyrim hat gerade gezeichnet, seine Zeiger sind also gesetzt. Geliehen wird nur für diesen Aufruf.
        let result = unsafe {
            let context = *(self.places.context as *const *mut c_void);
            let Some(context) = ID3D11DeviceContext::from_raw_borrowed(&context) else { return };
            if matches!(*state, State::New) {
                match Painter::new(context, &self.effects) {
                    Ok(painter) => *state = State::Ready(Movable(painter)),
                    Err(error) => {
                        *state = State::Failed;
                        return warn(format!("Bildeffekte funktionieren mit dieser Grafikkarte oder diesem Renderer nicht: {error}"));
                    }
                }
            }
            let State::Ready(Movable(painter)) = &mut *state else { return };
            let view = std::ptr::null_mut();
            let view = match *(self.places.renderer as *const usize) {
                0 => view,
                data => *((data + DEPTH_VIEW) as *const *mut c_void),
            };
            painter.paint(&self.effects, ID3D11DepthStencilView::from_raw_borrowed(&view).and_then(|view| self.depth(view)))
        };
        if let Err(error) = result {
            *state = State::Failed;
            warn(format!("Bildeffekte wurden abgeschaltet: {error}"));
        }
    }

    unsafe fn depth<'a>(&self, view: &'a ID3D11DepthStencilView) -> Option<Depth<'a>> {
        let read = |at: usize| Some(unsafe { *(at as *const usize) }).filter(|&value| value != 0);
        let camera = read(read(self.places.camera)? + CAMERA)?;
        let (near, far) = unsafe { (*((camera + NEAR) as *const f32), *((camera + FAR) as *const f32)) };
        (near > 0.0 && far > near && far.is_finite()).then_some(Depth { view, near, far })
    }
}
