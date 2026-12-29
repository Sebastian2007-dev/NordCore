-- Die Effekte sind von selbst an. Das Skript ist nur für die Taste da und merkt sich, was du gewählt hast.
local function show()
    effects.colors.on = not saved.off
    effects.ink.on = not saved.off
end

show()

on_key(settings.key, function()
    saved.off = not saved.off
    show()
end)
