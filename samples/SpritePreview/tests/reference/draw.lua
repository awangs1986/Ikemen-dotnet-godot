-- Draw with the original loader, animation cursor, OpenGL renderer and screenshot API.
local name = assert(os.getenv("SPRITE_CHARACTER"))
local prefix = "chars/" .. name .. "/" .. name
local sff = sffNew(prefix .. ".sff")
local file = assert(io.open(prefix .. ".air", "r"))
local air = file:read("*a"):match("%[Begin Action 0%][^\n]*\n(.*)")
file:close()
local animation = animNew(sff, air)
animSetLocalcoord(animation, 320, 240)
animSetPos(animation, 160, 120)
animSetColorKey(animation, 0)
animSetColorPalette(animation, tonumber(os.getenv("PALETTE_SLOT")))
for i = 1, 10 do
    clearColor(20, 28, 36)
    refresh()
end
for i = 0, tonumber(os.getenv("ACTION_TICK")) do
    clearColor(20, 28, 36)
    animUpdate(animation)
    animDraw(animation)
    refresh()
end
-- Screenshot capture is deferred until a real rendered frame.
for i = 1, 120 do
    clearColor(20, 28, 36)
    animDraw(animation)
    screenshot()
    refresh()
    local output = io.open("SpriteReference000.png", "rb")
    if output then output:close(); break end
end
