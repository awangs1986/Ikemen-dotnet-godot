-- The fixture has no pause menu. The engine still resets the menu on round start.
function menuReset()
end

function loop()
end

loadMotif("reference/system.def")
loadFightScreen("reference/fight.def")
setGameMode("quickvs")
setMatchNo(1)
setRoundTime(99 * 60)

assert(addChar("reference-walker/reference-walker.def"), "reference character is missing")
assert(addStage("stages/reference-flat.def") ~= 0, "reference stage is missing")

for player = 1, 2 do
    setTeamMode(player, 0, 1)
    assert(selectChar(player, 0, 1) ~= 0, "failed to select reference character")
    setCom(player, 0)
    remapInput(player, player)
end

selectStage(1)
loadStart("pausemenu=false")
game()
