"""Compare four official stages with original Go depth predicates and live candidate contacts.

The source witness supplies stage geometry and Z overlap. The candidate also
carries the controlled X attack, XY contact, following damage and restores.
Nothing in this check infers pixel output or claims a full source battle.
"""
from copy import deepcopy

STAGES = ("stage0", "stageZ", "stage3d", "stage3d_outline")
GAPS = (0, 7, 7.125, -7, -7.125, 24)


def check(ok, label):
    if not ok:
        raise ValueError(label)


def overlap(a, b):
    return (max(a["Left"], b["Left"]) < min(a["Right"], b["Right"]) and
            max(a["Top"], b["Top"]) < min(a["Bottom"], b["Bottom"]))


def verify(trial, go, meta, samples, name, index):
    gap = GAPS[index]
    hit = go["Hits"][index]
    model = f"stages/{name}.glb" if trial["Lens"] else None
    check(go["Active"] == (name == "stageZ") and trial["Gaps"] == list(GAPS) and
          len(go["Hits"]) == len(GAPS) and type(hit) is bool, "Oracle")
    check(meta["name"] == name and meta["gap"] == gap and meta["file"] == f"{name}-{index}.jsonl",
          "Scenario")
    check(meta["model"] == model and go["Ground"] == meta["GroundLine"] and
          (trial["Width"], trial["Height"]) == (meta["Width"], meta["Height"]), "Geometry")
    check(meta["restores"] == {"207": None, "212": None, "215": None}, "Restore")
    check(meta["frames"] == len(samples) == 238, "Count")
    check(samples[211]["players"][0]["State"] == 200 and
          [p["Position"]["X"] for p in samples[213]["players"]] == [-20, 20] and
          [p["Position"]["Z"] for p in samples[213]["players"]] == [0, gap if go["Active"] else 0],
          "Placement")
    for i, row in enumerate(samples):
        check(row["visit"] == row["Tick"] == row["ScriptGameTime"] == i and
              row["StageAnimationTicks"] == i + 1 and row["Frame"] == max(-1, i - 207), f"Clock {i}")
        one, two = row["players"]
        check((one["Slot"], two["Slot"]) == (1, 2) and
              one["StageScale"] == two["StageScale"] == trial["Width"] / 320, f"Actors {i}")
        check(one["Life"] == 1000 and two["Life"] == (977 if hit and i >= 215 else 1000), f"Life {i}")
        check(len(row["contacts"]) == int(hit and i == 214), f"Contact {i}")
        if row["contacts"]:
            c, = row["contacts"]
            check(c["Attacker"] == 1 and c["Target"] == 2 and
                  any(overlap(a, b) for a in c["Attack"] for b in c["Hurt"]), "Contact identity")
    return dict(stage=name, gap=gap, hit=hit, ground=go["Ground"], model=model,
                life215=samples[215]["players"][1]["Life"], sha256=meta["digest"])


def negatives(trial, go, meta, samples, name, index):
    """Corrupt disposable copies only. Require rejection by the expected rule."""
    changes = [
        ("Geometry", lambda m, s: m.update(GroundLine=m["GroundLine"] + 1)),
        ("Restore", lambda m, s: m["restores"].update({"207": 209})),
        ("Placement", lambda m, s: s[213]["players"][1]["Position"].update(Z=42)),
        ("Clock 214", lambda m, s: s[214].update(Tick=215)),
        ("Contact 214", lambda m, s: s[214].update(contacts=[] if go["Hits"][index] else [{}])),
        ("Life 215", lambda m, s: s[215]["players"][1].update(Life=999)),
    ]
    if go["Hits"][index]:
        changes.append(("Contact identity", lambda m, s: s[214]["contacts"][0].update(Target=1)))
    rejected = []
    for label, change in changes:
        m, s = deepcopy((meta, samples))
        change(m, s)
        try:
            verify(trial, go, m, s, name, index)
        except ValueError as exc:
            check(str(exc) == label, "Unexpected negative control failure")
            rejected.append(label)
        else:
            raise AssertionError(label + " escaped")
    return rejected
