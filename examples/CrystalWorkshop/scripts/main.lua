-- Aussehen und Werte stehen in items.json, die Bewegungen in animations.json. Das Skript stellt die Objekte in die Welt.
local plugin = "crystal-workshop.esp"
local spire = form("CrystalSpire", plugin)
local barrel = form("CrystalBarrel", plugin)
local light = form("CrystalLight", plugin)

-- Stellt etwas vor die Spielfigur: so weit weg und so weit zur Seite.
local function place(object, ahead, side, up)
    local angle = math.rad(player:GetAngleZ())
    local placed = player:PlaceAtMe(object, 1, true, false)
    placed:MoveTo(player, math.sin(angle) * ahead + math.cos(angle) * side, math.cos(angle) * ahead - math.sin(angle) * side, up, false)
    return placed
end

on_key(settings.key, function()
    -- Beim zweiten Mal kommt nur die Säule mit, damit im Fass nichts verloren geht.
    if saved.spire then
        saved.spire:Delete()
        saved.light:Delete()
    end
    saved.spire = place(spire, 200, 0, 0)
    saved.light = place(light, 150, 0, 120)
    saved.barrel = saved.barrel or place(barrel, 200, 120, 0)
end)

on("activate", function(event)
    if event.actor == player and event.target and event.target == saved.spire then
        player:RestoreActorValue("Health", settings.heal)
        notify("Die Säule summt leise.")
        play(player, "Cheer")
    end
end)

on_key(settings.bow, function()
    -- Die eigene Figur sieht man nur von außen.
    papyrus.Game.ForceThirdPerson()
    play(player, "Bow")
end)
