-- Dieselbe Taste bringt dich zur Insel und wieder dorthin zurück, wo du warst.
on_key(settings.key, function()
    if player:GetWorldSpace() == form("MistIsle", "mist-isle.esp") then
        travel()
    else
        travel("MistIsle")
        notify("Willkommen auf der Nebelinsel!")
    end
end)
