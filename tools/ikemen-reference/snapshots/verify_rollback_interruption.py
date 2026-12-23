"""Check the live UDP survivor's captured interruption and zero-credit statistics."""
import argparse
import hashlib
import json
from pathlib import Path


def audit(case: Path, diagnostic: str, *, active_game: bool) -> dict:
    host = case / "host"
    trace_path = host / "trace.json"
    trace_bytes = trace_path.read_bytes()
    trace = json.loads(trace_bytes)
    log = (host / "run.log").read_text(errors="replace").splitlines()
    rollback = [row for row in trace["observations"]
                if (row["domain"], row["phase"]) == ("battle", "rollback")]
    interruptions = [row for row in trace["events"] if row["key"] == "match_interrupted"]
    completed_keys = {"rollback-result", "match-resolved", "match-complete", "match_complete", "netplay-return"}
    completed = [row for row in trace["events"] if row["key"] in completed_keys]
    stats_path = host / "game/save/stats.json"
    stats = json.loads(stats_path.read_bytes()) if stats_path.is_file() else {}
    expected_stats = {"playtime": 0, "modes": {"netplayversus": {"playtime": 0, "clear": 0}}}
    diagnostics = [line for line in log if diagnostic in line]
    valid = (trace["completion"] == "complete" and bool(rollback) and len(interruptions) == 1
             and not completed and stats == expected_stats and bool(diagnostics)
             and (not active_game or len(rollback) > 1029))
    if valid:
        event = interruptions[0]
        values = event["values"]
        time = values.get("match_time")
        valid = ((event["domain"], event["phase"], event["tick"]) == ("battle", "end", rollback[-1]["tick"])
                 and values.get("winner") == -1 and values.get("mode") == "netplayversus"
                 and type(time) is int and time >= 0)
    return {"pass": valid, "completion": trace["completion"], "confirmed": len(rollback),
            "interruption": interruptions, "unwantedTerminals": completed, "stats": stats,
            "diagnostic": diagnostics, "traceSha": hashlib.sha256(trace_bytes).hexdigest()}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, epilog="Use an isolated fresh profile.")
    parser.add_argument("case", type=Path)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--desync", action="store_true", help="require the deliberately changed stage-name diagnostic")
    mode.add_argument("--reference", action="store_true", help="require the Go abrupt disconnect diagnostic")
    args = parser.parse_args()
    marker = ("EventCodeDisconnectedFromPeer" if args.reference else
              "Rollback desync at frame" if args.desync else
              "Network session ended: Player 2 disconnected.")
    try:
        result = audit(args.case, marker, active_game=not args.desync)
    except (OSError, ValueError, KeyError, TypeError) as error:
        result = {"pass": False, "reason": str(error)}
    print(json.dumps(result, indent=2))
    return 0 if result["pass"] else 2


if __name__ == "__main__":
    raise SystemExit(main())
