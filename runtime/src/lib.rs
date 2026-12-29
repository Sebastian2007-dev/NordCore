//! NordCores Teil im Spiel. Er führt Lua-Skripte aus Data/NordCore/Mods aus und kommt über SKSE hinein oder, wenn es fehlt,
//! auf eigenem Weg.

pub mod effects;
mod engine;
pub mod events;
mod keys;
mod mapping;
pub mod memory;
pub mod mods;
pub mod names;
mod papyrus;
mod picture;
mod plugin;
mod report;
mod saves;
mod settings;
mod shaders;
