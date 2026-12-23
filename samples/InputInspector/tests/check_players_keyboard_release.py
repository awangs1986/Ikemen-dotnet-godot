"""Check that changing Players cannot leave an acceptance key held on the title."""
import argparse
import json
from pathlib import Path

from check_local_menu_transitions import observations, require


def check_release(reference, candidate, tape):
    before, after = (observations(doc, tape)["input"] for doc in (reference, candidate))
    for rows in (before, after):
        require(rows[465]["input"] == [4, 0] and rows[465]["selected"] == "players", "Expected P1 Left on Players")
        require(rows[466]["input"] == [0, 0], "Missing release")
        require(rows[655]["input"] == [16, 0] and rows[655]["selected"] == "savereturn", "Expected SaveReturn")
        require(rows[1120]["input"] == [1, 0] and rows[1180]["input"] == [2, 0], "Expected Up then Down")
    for tick in range(666, len(before)):
        expected = "menuwatch" if 1121 <= tick <= 1180 else "options"
        for side, rows in (("reference", before), ("candidate", after)):
            require(rows[tick].get("selected") == expected and rows[tick].get("stage") == "title",
                    f"{side} focus at UI {tick}: expected {expected}, got {rows[tick].get('selected')}")
    return dict(adjust=465, release=466, save=655, returned=666, through=len(before) - 1)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("reference", "candidate", "scene"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    print(json.dumps(check_release(*(json.loads(path.read_bytes()) for path in (args.reference, args.candidate, args.scene)))))
