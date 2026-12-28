-- Die Gegenstände selbst stehen in items.json. Das Skript verschenkt nur einmal das Buch.
if not saved.given then
    local book = form("FrostForgeBook", "frost-forge.esp")
    if book then
        player:AddItem(book, 1, false)
        saved.given = true
    end
end
