//! Die Tasten, auf die ein Skript mit `on_key` warten kann, mit ihren Nummern bei Windows.

const NAMED: [(&str, u8); 16] = [
    ("Space", 0x20), ("Tab", 0x09), ("Enter", 0x0D), ("Backspace", 0x08), ("Insert", 0x2D), ("Delete", 0x2E), ("Home", 0x24), ("End", 0x23),
    ("PageUp", 0x21), ("PageDown", 0x22), ("Left", 0x25), ("Up", 0x26), ("Right", 0x27), ("Down", 0x28), ("Mouse4", 0x05), ("Mouse5", 0x06),
];

/// Groß- und Kleinschreibung ist egal. Buchstaben gelten so, wie sie auf der Tastatur stehen.
pub fn find(name: &str) -> Option<u8> {
    let upper = name.to_ascii_uppercase();
    if let [key @ (b'A'..=b'Z' | b'0'..=b'9')] = upper.as_bytes() {
        return Some(*key);
    }
    let number = |prefix: &str| upper.strip_prefix(prefix).filter(|rest| !rest.starts_with(['0', '+']) || *rest == "0").and_then(|rest| rest.parse::<u8>().ok());
    if let Some(index @ 0..=9) = number("NUM") {
        return Some(0x60 + index);
    }
    if let Some(index @ 1..=12) = number("F") {
        return Some(0x6F + index);
    }
    NAMED.iter().find(|(known, _)| known.eq_ignore_ascii_case(name)).map(|(_, key)| *key)
}

#[cfg(test)]
mod tests {
    use super::find;

    #[test]
    fn names_match_windows() {
        for (name, key) in [("k", Some(0x4B)), ("7", Some(0x37)), ("F1", Some(0x70)), ("f12", Some(0x7B)), ("Num0", Some(0x60)), ("num9", Some(0x69)),
            ("pageup", Some(0x21)), ("F13", None), ("F0", None), ("F01", None), ("Num10", None), ("", None), ("Ä", None), ("Escape", None)] {
            assert_eq!(key, find(name), "{name}");
        }
    }
}
