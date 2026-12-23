"""Read the active channel and accepted sound requests, without recording audio output."""
from collections import defaultdict
import math
import re

from audio_matrix import SAMPLES

MIN_FREQUENCY = 0.01

LINE = re.compile(r"\[consume-audio\] (before|after) (\d+) (.+)$")


def need(condition, message):
    if not condition:
        raise ValueError(message)


def marker(text):
    match = LINE.search(text)
    if match is None:
        return None
    values = [float({"true": 1, "false": 0}.get(value, value)) for value in match[3].split()]
    need(len(values) == 6 and all(math.isfinite(value) for value in values), "Invalid active-channel marker")
    return match[1], int(match[2]), dict(zip(("state_time", "playing", "group", "frequency", "cursor", "length"), values, strict=True))


def assemble(reads):
    frames = defaultdict(dict)
    for phase, tick, fields in reads:
        need(phase not in frames[tick], "Repeated channel script witness")
        frames[tick][phase] = fields
    need(list(frames) == list(range(5, 20)) and all(set(row) == {"before", "after"} for row in frames.values()),
         "Missing active-channel script witnesses")
    return {str(tick): row for tick, row in frames.items()}


def original_rows(phases):
    reads = []
    for row in phases["auxiliary"]:
        if row["event"] != "script-print" or (read := marker(row["text"])) is None:
            continue
        need(read[1] == row["game_time"], "Unbound original audio marker")
        reads.append(read)
    return dict(frames=assemble(reads))


def candidate_rows(rows):
    reads = []
    events = {}
    dispatch = {}
    for row in rows:
        sample = row.get("sample") or {}
        if row["phase"] == "sound-dispatch":
            signal = [event for event in sample["events"] if event["slot"] == event["channel"] == 1]
            need(sample["accepted"] == len(sample["events"]), "Candidate sound player rejected a request")
            if signal:
                dispatch.setdefault(row["pass"], []).extend(signal)
        if row["phase"] != "frame" or not (console := sample.get("console_delta")):
            continue
        current = [marked for text in console["append"] if (marked := marker(text))]
        if not current:
            continue
        tick = sample["script_game_time"]
        need(all(read[1] == tick for read in current), "Unbound candidate audio marker")
        events[str(tick)] = [event for event in sample["events"] if event["slot"] == event["channel"] == 1]
        need(events[str(tick)] == dispatch.pop(row["pass"], []), "Receipts disagree at publication and receiver")
        reads.extend(current)
    need(not dispatch, "Unmatched candidate sound receiver calls")
    return dict(frames=assemble(reads), dispatch=events)


def assess(capture, case):
    frames = capture["frames"]
    active = case == "active"
    errors = {}

    def check(label, actual, expected):
        if actual != expected:
            errors[label] = dict(actual=actual, expected=expected)

    def read(tick, phase, key):
        return frames[str(tick)][phase][key]

    check("startup", [read(6, phase, "playing") for phase in ("before", "after")], [0, 1])
    check("same-active-source", [[read(tick, "after", key) for key in ("playing", "group", "length")]
          for tick in range(6, 15)], [[1, 3, SAMPLES]] * 9)
    check("frozen-state", [read(tick, "before", "state_time") for tick in range(8, 12)], [8] * 4)
    check("resume-state", read(12, "before", "state_time"), 9)
    expected_frequency = 1 if active else MIN_FREQUENCY
    check("slow-during-freeze", [read(tick, "after", "frequency") for tick in range(8, 11)], [MIN_FREQUENCY] * 3)
    check("seek", read(8, "after", "cursor"), 4096)
    check("first-resume", [read(11, phase, "frequency") for phase in ("before", "after")],
          [MIN_FREQUENCY, expected_frequency])
    check("still-active", [read(tick, "after", "frequency") for tick in range(12, 15)], [expected_frequency] * 3)
    check("stop", [read(15, phase, "playing") for phase in ("before", "after")], [1, 0])
    if (events := capture.get("dispatch")) is not None:
        check("one-receiver-call-per-write", [int(tick) for tick, rows in events.items() for _ in rows],
              [6, 8, 11, 15] if active else [6, 8, 15])
        signals = {tick: rows[0] for tick, rows in events.items() if len(rows) == 1}
        check("receiver-voice", len({row["voice"] for row in signals.values()}), 1)
        check("receiver-slowed", [signals.get("8", {}).get(key) for key in ("frequency_multiplier", "seek_sample")], [MIN_FREQUENCY, 4096])
        if active:
            check("receiver-resume", [signals.get("11", {}).get(key) for key in ("frequency_multiplier", "frequency_changed")], [1, True])
        check("receiver-stop", signals.get("15", {}).get("stopped"), True)
    return errors


def resume_delta(capture):
    frames = capture["frames"]
    return frames["14"]["after"]["cursor"] - frames["11"]["before"]["cursor"]


def compare_controls(active, muted, deleted):
    # The original decoder reads audio blocks. Compare the relative progress
    # of each control within one runtime, without equating absolute cursors.
    captures = (active, muted, deleted)
    advances = [resume_delta(capture) for capture in captures]
    without_cursor = lambda capture: {tick: {phase: {k: v for k, v in row.items() if k != "cursor"}
                                             for phase, row in phases.items()}
                                     for tick, phases in capture["frames"].items()}
    same_disabled = without_cursor(muted) == without_cursor(deleted)
    errors = [assess(capture, case) for capture, case in zip(captures, ("active", "false", "deleted"), strict=True)]
    return dict(source_advances=advances, disabled_equal_without_cursor=same_disabled, errors=errors,
                missing_resume_detected=bool(assess(muted, "active")),
                passed=(not any(errors) and same_disabled
                        and min(advances) >= 0 and advances[0] > max(advances[1:])))
