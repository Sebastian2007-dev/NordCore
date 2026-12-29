-- Was jedes Skript vorfindet. Beschrieben in docs/skmod.md.
-- request: Aufruf an Papyrus, liefert eine Nummer. read: liest ein weiteres Skript derselben Mod.
-- find: sucht eine Form über ihren Namen, siehe names.rs.
-- animations: Ereignis zu jeder eigenen Bewegung, unter ihrem klein geschriebenen Namen.
-- worlds: eigene Welten unter ihrem klein geschriebenen Namen, unter „1“ das Plugin dieser Mod, unter „2“ die erste Welt.
-- check_time: bricht ab, wenn das Skript seine Rechenzeit verbraucht hat.
local request, read, yield, clock_wait, check_time, find, animations, worlds = ...

-- Sonst könnte ein Skript mit pcall in einer Schleife auch das Anhalten abfangen und das Spiel einfrieren.
for _, name in ipairs({ "pcall", "xpcall" }) do
    local protected = _G[name]
    _G[name] = function(...)
        local result = table.pack(protected(...))
        check_time()
        return table.unpack(result, 1, result.n)
    end
end

-- Zu jeder FormID gibt es nur eine Tabelle, deshalb klappen Vergleiche mit == und Tabellen mit Formen als Schlüssel.
local known = setmetatable({}, { __mode = "v" })
local Form = {
    __name = "Form",
    __tostring = function(self) return string.format("Form %08X", rawget(self, "id")) end,
    __newindex = function() error("An einer Form lässt sich nichts ändern. Merke dir Werte in einer eigenen Tabelle.", 2) end,
}

local function call(target, name, ...)
    return yield("reply", request(true, target, name, ...))
end

-- Jede Papyrus-Funktion einer Form: gegner:GetLevel()
local functions = setmetatable({}, { __index = function(cache, name)
    local run = function(self, ...)
        if getmetatable(self) ~= Form then
            error("Schreibe einen Doppelpunkt statt eines Punkts: form:" .. tostring(name) .. "(...)", 2)
        end
        return call(self, name, ...)
    end
    rawset(cache, name, run)
    return run
end })
Form.__index = function(_, name) return functions[name] end

local function wrap(id)
    local found = known[id]
    if not found then
        found = setmetatable({ id = id }, Form)
        known[id] = found
    end
    return found
end

-- Jede statische Papyrus-Funktion: papyrus.Game.GetGameSettingFloat("fJumpHeightMin")
papyrus = setmetatable({}, { __index = function(scripts, script)
    local found = setmetatable({}, { __index = function(cache, name)
        local run = function(...) return call(script, name, ...) end
        rawset(cache, name, run)
        return run
    end })
    rawset(scripts, script, found)
    return found
end })

function form(id, plugin)
    if plugin ~= nil and type(plugin) ~= "string" then
        error("Das Plugin ist ein Text, zum Beispiel form(0x800, \"MeineMod.esp\")", 2)
    end
    if type(id) == "string" then
        local state, found, owner = find(id, plugin)
        if state == "wait" then
            state, found, owner = yield("reply", found)
        end
        if state == "missing" then
            return nil
        elseif state == "unknown" then
            error(found, 2)
        end
        id, plugin = found, owner
    end
    if math.type(id) ~= "integer" or id < 0 or id > 0xFFFFFFFF then
        error("form braucht einen Namen oder eine FormID, zum Beispiel form(\"Gold001\") oder form(0xF)", 2)
    end
    if plugin then
        return papyrus.Game.GetFormFromFile(id, plugin)
    end
    return wrap(id)
end

player = wrap(0x14)

function notify(text)
    request(false, "Debug", "Notification", tostring(text))
end

local function send_animation(actor, event)
    if getmetatable(actor) ~= Form then
        error("Zuerst kommt die Figur, zum Beispiel play(player, \"IdleWave\")", 3)
    end
    request(false, "Debug", "SendAnimationEvent", actor, event)
end

function play(actor, name)
    if type(name) ~= "string" then
        error("play braucht eine Figur und den Namen der Bewegung, zum Beispiel play(player, \"IdleWave\")", 2)
    end
    send_animation(actor, animations[name:lower()] or name)
end

function stop(actor)
    send_animation(actor, "IdleForceDefaultState")
end

-- Hin zu einer eigenen Welt, ohne Namen zurück an den Ort davor. Den merkt sich die Markierung „…_Back“ der ersten Welt.
function travel(name)
    local plugin, first = worlds["1"], worlds["2"]
    if not first then
        error("travel braucht eine eigene Welt in der worlds.json", 2)
    end
    local world = first
    if name ~= nil then
        world = type(name) == "string" and #name > 1 and worlds[name:lower()]
        if not world then
            error("Die Welt „" .. tostring(name) .. "“ steht nicht in der worlds.json dieser Mod", 2)
        end
    end
    local back = form(first .. "_Back", plugin)
    if not back then
        error("Das Plugin " .. plugin .. " ist nicht aktiv", 2)
    end
    if name == nil then
        player:MoveTo(back, 0, 0, 0, true)
    else
        back:MoveTo(player, 0, 0, 0, true)
        player:MoveTo(form(world .. "_Start", plugin), 0, 0, 0, true)
    end
end

function wait(seconds)
    if type(seconds) ~= "number" then
        error("wait braucht eine Zahl in Sekunden", 2)
    end
    yield("wait", clock_wait(seconds))
end

local loaded = {}
function require(name)
    if loaded[name] == nil then
        local result = read(name)()
        if result == nil then
            result = true
        end
        loaded[name] = result
    end
    return loaded[name]
end

return wrap, Form
