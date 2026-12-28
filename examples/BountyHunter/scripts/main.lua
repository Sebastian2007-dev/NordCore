-- Kopfgeld für jeden Gegner, den du selbst besiegst.

local gold = form(0xF)

notify("Bounty Hunter ist aktiv.")

on("death", function(event)
    if event.killer ~= player or event.victim == player then
        return
    end

    local level = event.victim:GetLevel()
    local reward = settings.gold + level * settings.gold_per_level

    -- Gegenstand, Anzahl, ohne die Meldung des Spiels
    player:AddItem(gold, reward, true)
    notify("Kopfgeld: " .. reward .. " Gold")
end)
