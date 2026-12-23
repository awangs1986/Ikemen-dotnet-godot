#!/usr/bin/env python3
"""Instrument an isolated stock Lua copy; never edit an installed reference in place."""
import argparse
import hashlib
import json
from pathlib import Path


def instrument(raw: bytes) -> bytes:
    newline = b"\r\n" if b"\r\n" in raw else b"\n"
    script = raw.decode("utf-8").replace("\r\n", "\n")

    def replace_once(start, end, call, kind, arg1, arg2):
        nonlocal script
        left = script.index(start)
        right = script.index(end, left)
        block = script[left:right]
        old = f"\t\tif not {call} then\n\t\t\tbreak\n\t\tend"
        if block.count(old) != 1 or block.count("\t\trefresh()") != 1:
            raise ValueError(f"Unexpected stock {kind} loop; don't instrument")
        # Preserve stock call count, loop order and branching. Count both successful
        # steps and the final unsuccessful call; only successes reach refresh.
        new = (
            f"\t\tlocal t64_before = getFrameCount()\n"
            f"\t\tlocal t64_step = {call}\n"
            f'\t\tprint("T64_WITNESS", "{kind}", t64_before, getFrameCount(), '
            f"tostring(t64_step), {arg1}, {arg2})\n"
            "\t\tif not t64_step then\n\t\t\tbreak\n\t\tend"
        )
        script = script[:left] + block.replace(old, new) + script[right:]

    replace_once("function main.f_storyboard(path)", "function main.f_hiscore(mode, place)",
                 "runStoryboard()", "storyboard", "path", '""')
    replace_once("function main.f_hiscore(mode, place)", "\nsetPlayers()",
                 "runHiscore(mode, place)", "ranking", "mode", "place")
    return script.encode().replace(b"\n", newline)


def summarize(lines):
    screens, current = [], None
    for line in lines:
        fields = line.rstrip("\r\n").split("\t")
        if fields[0] != "T64_WITNESS":
            continue
        _, kind, before, after, taken, subject, place = fields
        before, after = int(before), int(after)
        if taken not in ("true", "false"):
            raise ValueError(f"Unexpected step result: {taken}")
        if current is None:
            current = {"kind": kind, "subject": subject, "place": place or None,
                       "first_step_clock": before, "first_post_step_clock": after,
                       "refreshes": 0}
        if (kind, subject, place or None) != (current["kind"], current["subject"], current["place"]):
            raise ValueError("Unterminated screen changed identity")
        if taken == "true":
            current["refreshes"] += 1
            current["last_refresh_clock"] = after
        else:
            current["exit_clock"] = before
            screens.append(current)
            current = None
    if current is not None:
        current["incomplete"] = True
        screens.append(current)
    if not screens:
        raise ValueError("No stock screen witnesses")
    return screens


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="command", required=True)
    prepare = sub.add_parser("prepare")
    prepare.add_argument("stock", type=Path)
    prepare.add_argument("isolated", type=Path)
    read = sub.add_parser("summarize")
    read.add_argument("log", type=Path)
    args = parser.parse_args()
    if args.command == "prepare":
        if args.stock.resolve() == args.isolated.resolve():
            parser.error("Expected a distinct isolated destination")
        stock = args.stock.read_bytes()
        probed = instrument(stock)
        args.isolated.write_bytes(probed)
        print(json.dumps({"stock_sha256": hashlib.sha256(stock).hexdigest(),
                          "observer_copy_sha256": hashlib.sha256(probed).hexdigest()}))
    else:
        with args.log.open() as log:
            print(json.dumps(summarize(log), indent=2))


if __name__ == "__main__":
    main()
