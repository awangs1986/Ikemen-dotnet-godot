"""Generate a fixed-input stock Arcade win and its button-only control."""
import argparse
import json
from pathlib import Path


def build(button):
    template = Path(__file__).with_name("arcade-dialogue.json")
    scene = json.loads(template.read_text(encoding="utf-8"))
    scene.update(id=f"official-arcade-config6-knee-8-{button}",
                 observe_match_lineup=True, observe_continue_credits=True)
    scene["limits"] = {"battle": 8000, "ui": 9000, "postmatch": 5000}
    # Without an explicit stop, the official entry records the return to title.
    scene.pop("stop")
    for tick in range(208, 8000):
        phase = (tick - 220) % 105 - 8
        if phase < 0:
            mask = 8
        else:
            mask = {0: 8, 1: 0, 2: 8, 3: 8 | button, 4: 8 | button, 5: 8}.get(phase, 6)
        if mask:
            scene["input"].append({"domain": "battle", "tick": tick, "players": [mask, 0]})
    return scene


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="new diagnostic output directory")
    parser.add_argument("--without-knee", action="store_true", help="remove only the player's B input")
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=False)
    scene = build(0 if args.without_knee else 32)
    (args.output / "scenario.json").write_text(json.dumps(scene, indent=2) + "\n", encoding="utf-8")
    config = "[Options]\nDifficulty=1\nTime=3\nMatch.Wins=1\nMatch.MaxDrawGames=0\n[Arcade]\nAI.Ramping=0\n"
    (args.output / "config.ini").write_text(config, encoding="utf-8")


if __name__ == "__main__":
    main()
