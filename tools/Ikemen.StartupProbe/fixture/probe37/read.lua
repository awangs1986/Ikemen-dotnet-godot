local theme = loadMotif()
local f = assert(io.open("probe37-result.txt", "w"))
f:write(assert(theme.def), "\n", assert(theme.info.name), "\n")
f:close()
