-- Unendlich Leben, Ausdauer und Magicka, dazu ein Zauber, der mit einem Treffer tötet.

-- Skyrims eigener Göttermodus. Er steht nicht im Spielstand: Ohne diese Mod ist er nach einem Neustart weg.
papyrus.Debug.SetGodMode(true)

-- Der Zauber selbst steckt in data/GodMode.esp.
local spell = form(0x801, "GodMode.esp")
if not spell then
    notify("Göttermodus: GodMode.esp ist nicht aktiv, der Zauber fehlt.")
elseif not player:HasSpell(spell) then
    player:AddSpell(spell, false)
    notify("Neuer Zauber: Todesblitz (Zerstörung)")
end

-- Der Göttermodus verhindert nur neuen Schaden und Verbrauch. Was schon fehlt, füllt das hier auf.
every(1, function()
    for _, value in ipairs({ "Health", "Stamina", "Magicka" }) do
        player:RestoreActorValue(value, 100000)
    end
end)
