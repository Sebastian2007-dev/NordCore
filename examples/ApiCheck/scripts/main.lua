-- Prüft im echten Spiel, was sonst nur außerhalb getestet ist.
-- saved.seen merkt sich über Spielstände hinweg, was schon funktioniert hat.

local events = {
    "death", "item", "equip", "activate", "hit", "spell", "effect", "shot", "combat", "bleedout",
    "location", "open", "furniture", "sleep", "wake", "travel", "quest", "stat",
}
saved.seen = saved.seen or {}

local function seen(name)
    if not saved.seen[name] then
        saved.seen[name] = true
        notify("Geht: " .. name)
    end
end

local function describe(data)
    local parts = {}
    for name, value in pairs(data) do
        parts[#parts + 1] = name .. "=" .. tostring(value)
    end
    table.sort(parts)
    return table.concat(parts, " ")
end

-- Nur die ersten Meldungen jeder Art, sonst wird das Protokoll zu lang. Bei stat lohnt sich jede.
local count = {}
for _, name in ipairs(events) do
    on(name, function(event)
        count[name] = (count[name] or 0) + 1
        if count[name] <= 5 or name == "stat" then
            print(name, describe(event))
        end
        seen(name)
    end)
end

on("api-check:echo", function(data)
    if data.who == player and data.number == 7 then
        seen("send")
    end
end)
send("echo", { who = player, number = 7 })

on_key(settings.key, function()
    seen("on_key")
    local missing = {}
    for _, name in ipairs(events) do
        if not saved.seen[name] then
            missing[#missing + 1] = name
        end
    end
    notify(#missing == 0 and "Alle Ereignisse sind angekommen." or "Fehlt noch: " .. table.concat(missing, ", "))
end)

-- Diese FormIDs sind bekannt, die Namen müssen also genau dorthin führen.
for name, id in pairs({ Gold001 = 0xF, Lockpick = 0xA, IronSword = 0x12EB7 }) do
    if form(name) ~= form(id) then
        error("Der Name " .. name .. " führt zu " .. tostring(form(name)))
    end
end
seen("Namen")

saved.starts = (saved.starts or 0) + 1
if saved.starts > 1 then
    seen("saved")
end
print("Start Nummer " .. saved.starts .. ", Stufe " .. player:GetLevel())
