"""Exercise all nine togglePlayer shortcuts with separate roots and two kinds of helper."""
from debug_playback_fixture import prepare_registered

CASES = ("slot-local", "slot-keys-off", "slot-display-off")
HOTKEYS = (16,18,20,22,24,26,28,30,31,47,48)
ACTOR = b"""[Statedef -4]
if !IsHelper {
    if GameTime = 5 {
        if PlayerNo = 1 {
            Helper { id: 81; stateno: 881; postype: none; pos: -83,-52; }
        } else {
            Helper { id: 82; stateno: 882; helpertype: player; postype: none; pos: 83,-52; }
        }
    }
    PrintToConsole { text: "[r26slot] %d %d %d %d"; params: GameTime, PlayerNo, StateNo, Time; }
}

[Statedef 881; type: S; physics: N; movetype: I; anim: 0; ctrl: 0;]
PrintToConsole { text: "[r26slot] %d %d %d %d"; params: GameTime, PlayerNo, StateNo, Time; }

[Statedef 882; type: S; physics: N; movetype: I; anim: 0; ctrl: 0;]
PrintToConsole { text: "[r26slot] %d %d %d %d"; params: GameTime, PlayerNo, StateNo, Time; }
"""


def prepare(game, mode, bundle):
    if mode not in CASES:
        raise ValueError("Unknown slot scene")
    scene = prepare_registered(game, mode, bundle, HOTKEYS, ACTOR)
    scene["id"] = "r26slots-" + mode
    return scene
