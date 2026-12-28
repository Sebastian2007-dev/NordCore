//! Einstellungen einer Mod: Der Standardwert steht in der mod.json, was der Spieler geändert hat, in settings.json daneben.
//! Die Datei schreibt NordCore, die Regeln sind dieselben wie in ModSettings.cs.

use serde_json::Value;
use std::collections::BTreeMap;

pub type Settings = BTreeMap<String, Value>;

/// Ersetzt jede Beschreibung durch den Wert, der gilt. Liefert die Namen der Einstellungen, deren geänderter Wert nicht mehr passt.
pub fn apply(settings: &mut Settings, changed: Option<&Settings>) -> Vec<String> {
    let mut refused = Vec::new();
    for (name, rule) in settings {
        // Ohne „value“ bleibt die Beschreibung stehen, dann meldet das Skript den Fehler.
        let Some(default) = rule.as_object().map_or(Some(&*rule), |rule| rule.get("value")).cloned() else { continue };
        *rule = match changed.and_then(|changed| changed.get(name)) {
            Some(value) if accepts(rule, &default, value) => value.clone(),
            Some(_) => {
                refused.push(name.clone());
                default
            }
            None => default,
        };
    }
    refused
}

/// Nach einem Update der Mod kann ein früher geänderter Wert unpassend geworden sein.
fn accepts(rule: &Value, default: &Value, value: &Value) -> bool {
    match (default, value) {
        (Value::Bool(_), Value::Bool(_)) => true,
        (Value::Number(_), Value::Number(number)) => {
            let limits = ["min", "max", "step"].map(|key| rule.get(key));
            let whole = limits.iter().flatten().chain([&default]).all(|limit| limit.is_i64());
            let number = number.as_f64().unwrap_or(f64::NAN);
            (!whole || value.is_i64()) && limits[0].and_then(Value::as_f64).is_none_or(|min| number >= min)
                && limits[1].and_then(Value::as_f64).is_none_or(|max| number <= max)
        }
        (Value::String(_), Value::String(text)) => {
            rule.get("options").and_then(Value::as_array).is_none_or(|options| options.contains(value))
                && (rule.get("key") != Some(&Value::Bool(true)) || crate::keys::find(text).is_some())
        }
        _ => false,
    }
}
