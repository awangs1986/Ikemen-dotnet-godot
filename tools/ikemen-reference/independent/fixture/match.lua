function menuReset() end
function loop() end

loadMotif("reference/system.def")
loadFightScreen("reference/fight.def")
setGameMode("quickvs")
setMatchNo(1)
setRoundTime(99 * 60)
local character = dofile("reference/character.lua")
assert(addChar(character))
assert(addStage("stages/compatibility-flat.def") ~= 0)
for player = 1, 2 do
    setTeamMode(player, 0, 1)
    assert(selectChar(player, 0, 1) ~= 0)
    setCom(player, 0)
    remapInput(player, player)
end
selectStage(1)
loadStart("pausemenu=false")
game()
