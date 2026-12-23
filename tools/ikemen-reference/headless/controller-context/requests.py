"""Write the two input sets once. Never feed a compile-only script to a match."""
import json
import sys
from pathlib import Path
from context_cases import jobs as contexts

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from controller_parser_cases import jobs as original

if __name__ == "__main__":
    tasks = [dict(t, Lang="cns", Version="ikemen") for t in original()] + list(contexts())
    if len(tasks) != 896 or len({t["Name"] for t in tasks}) != 896:
        raise ValueError("Controller request inventory drift")
    with Path(sys.argv[1]).open("x", encoding="utf8", newline="\n") as f:
        json.dump(tasks, f, indent=2)
