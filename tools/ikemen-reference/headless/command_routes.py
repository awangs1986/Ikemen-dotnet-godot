"""Two unedited authors' Command = "x" routes, both slots, with two controls.

No command script is run by the operating system. The official engine reads
its own CMD format. Only files in the named roster are copied as game data.
"""
from hashlib import sha256
import json
from zipfile import ZipFile

SOURCE = "53d6ddc5b5c9a91b777e2a4c6584faecb7c147f8c9e05d19631296103f240608"
INVENTORY = "c321889f82ebf45f7bcaa89978aa59998b310aeab50f4b17d063bfb84654c331"
FILES = {"data/common1.cns"} | {"chars/judsa/judsa." + ext for ext in
                                ("def", "cns", "air", "cmd", "sff", "snd", "act")}
FILES.update(f"chars/judsa/judsa{n}.act" for n in range(2, 7))
GROUPS = ("authored",)
PUNCH = 347


def read_author_data(archive, inventory, locks):
    for path, pin in ((archive, SOURCE), (inventory, INVENTORY)):
        locks.lock(path)
        if sha256(path.read_bytes()).hexdigest() != pin:
            raise ValueError("Incorrect author package or inventory")
    ledger = json.loads(inventory.read_bytes())
    if (ledger["unsafe"] or ledger["source"] != SOURCE or FILES.intersection(ledger["blocked"]) or
            len(FILES) != 13 or len(ledger["blocked"]) != 20):
        raise ValueError("Unexpected content list")
    members = {v["name"]: v for v in ledger["files"]}
    with ZipFile(archive) as packed:
        for name in sorted(FILES):
            item = packed.getinfo(name)
            if item.file_size != members[name]["bytes"] or item.file_size > 4 * 1024 ** 2:
                raise ValueError(name)
            data = packed.read(item)
            if sha256(data).hexdigest() != members[name]["sha256"]:
                raise ValueError("Changed member " + name)
            yield name, data


def cases(group):
    if group not in GROUPS:
        raise ValueError(group)
    for actor in ("kfm_zss", "judsa"):
        for slot in (1, 2):
            for branch in ("stand", "absent", "down"):
                yield f"{actor}-p{slot}-{branch}"


def make_tape(name):
    if name not in cases("authored"):
        raise ValueError(name)
    fighter, who, branch = name.split("-")
    slot = int(who[1]) - 1
    path = f"chars/{fighter}/{fighter}.def"
    flags = ["-nojoy", "-nosound", "-p1", path, "-p2", path, "-s", "stages/kfm.def",
             "-rounds", "1", "-time", "99", "-draws", "0", "-p1.pal", "2", "-p2.pal", "1"]
    frames = []
    for tick in range(207, 422):
        keys = [0, 0]
        if branch == "down" and PUNCH - 12 <= tick <= PUNCH + 12:
            keys[slot] = 2
        if tick == PUNCH and branch != "absent":
            keys[slot] |= 128
        frames.append(dict(domain="battle", tick=tick, players=keys))
    return dict(schema=1, id="r22author-" + name, entry="game", seed=783, arguments=flags,
                ui_from_startup=True, prevent_frame_skip=True, observe_damage=True, observe_command="x",
                observe_match_lineup=True, input=frames, limits=dict(ui=1200, battle=600),
                stop=dict(domain="battle", tick=421))


def build_tapes(_):
    for name in cases("authored"):
        yield name, (json.dumps(make_tape(name), separators=(",", ":")) + "\n").encode()
