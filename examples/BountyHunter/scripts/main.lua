-- Kopfgeld für jeden Gegner, den du selbst besiegst.

local gold = form(0xF)

-- Steht im Spielstand und ist nach dem Laden noch da. Beim ersten Mal beginnt es bei 0.
saved.kills = saved.kills or 0
saved.total = saved.total or 0

notify("Bounty Hunter ist aktiv.")

on("death", function(event)
    if event.killer ~= player or event.victim == player then
        return
    end

    local level = event.victim:GetLevel()
    local reward = settings.gold + level * settings.gold_per_level

    -- Gegenstand, Anzahl, ohne die Meldung des Spiels
    player:AddItem(gold, reward, true)
    saved.kills = saved.kills + 1
    saved.total = saved.total + reward
    notify("Kopfgeld: " .. reward .. " Gold")
end)

on_key(settings.key, function()
    notify("Bisher " .. saved.total .. " Gold für " .. saved.kills .. " Gegner")
end)
