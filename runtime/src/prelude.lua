-- Was jedes Skript vorfindet. Beschrieben in docs/skmod.md.
-- request: Aufruf an Papyrus, liefert eine Nummer. read: liest ein weiteres Skript derselben Mod.
-- check_time: bricht ab, wenn das Skript seine Rechenzeit verbraucht hat.
local request, read, yield, clock_wait, check_time = ...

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
    if math.type(id) ~= "integer" or id < 0 or id > 0xFFFFFFFF then
        error("form braucht eine FormID, zum Beispiel form(0xF)", 2)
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
