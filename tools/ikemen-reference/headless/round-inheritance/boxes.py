"""Unmodified box transforms and precision from tools/parity_acceptance.py."""
import math
BOX_EDGES = ("left", "top", "right", "bottom")
WORLD_BOX_PRECISION = 0.0001
def mapping(value, label):
    if not isinstance(value, dict):
        raise ValueError(f"{label}: expected a JSON object")
    return value


def items(value, label):
    if not isinstance(value, list):
        raise ValueError(f"{label}: expected a JSON array")
    return value


def nonempty(value, label):
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f"{label}: expected a nonempty string")
    return value


def integer(value, label, minimum=0):
    if type(value) is not int or value < minimum:
        raise ValueError(f"{label}: expected an integer >= {minimum}")
    return value

def collision_numbers(values, size, label):
    # Both engines sample positions, local edges and transforms as float32.
    if len(values) != size or any(type(value) not in (int, float) or
                                  not -3.4028235e38 <= value <= 3.4028235e38 for value in values):
        raise ValueError(f"{label}: expected {size} finite collision coordinates")
    return values


def reference_box_transform(pose, origin, label):
    sx, sy = collision_numbers(items(pose.get("scale"), f"{label}.scale"), 2, f"{label}.scale")
    angle, facing = collision_numbers([pose.get("angle"), pose.get("facing")], 2, label)
    if facing not in (-1, 1):
        raise ValueError(f"{label}.facing: expected -1 or 1")
    x, y = origin
    radians = -math.radians(angle * facing)
    sine, cosine = math.sin(radians), math.cos(radians)
    return sx, sy, x, y, (sx < 0) != (facing < 0), sine, cosine


def reference_world_box(box, transform, label):
    left, top, right, bottom = collision_numbers(items(box, label), 4, label)
    sx, sy, x, y, mirror, sine, cosine = transform
    if mirror:
        left, right = -right, -left
    left, top, right, bottom = left * abs(sx), top * sy, right * abs(sx), bottom * sy
    if sine == 0 and cosine == 1:
        return [left + x, top + y, right + x, bottom + y]
    # Rotate the corners about the collision origin in the reference engine's coordinate system.
    points = [(u * cosine - v * sine + x, u * sine + v * cosine + y)
              for u, v in ((left, top), (right, top), (right, bottom), (left, bottom))]
    xs, ys = zip(*points)
    return [min(xs), min(ys), max(xs), max(ys)]


def fighter_box_pose(pose, reference, label):
    if pose is None:
        return None
    pose = mapping(pose, label)
    origin = collision_numbers(items(pose.get("origin"), f"{label}.origin"), 2, f"{label}.origin")
    result = {"origin": origin}
    transform = reference_box_transform(pose, origin, label) if reference else None
    for kind in ("attack", "hurt"):
        key = kind if reference else f"world_{kind}"
        raw = pose[key]
        boxes = [] if reference and raw is None else items(raw, f"{label}.{key}")
        world = []
        for index, box in enumerate(boxes):
            box_label = f"{label}.{key}[{index}]"
            if reference:
                edges = reference_world_box(box, transform, box_label)
            else:
                box = mapping(box, box_label)
                edges = collision_numbers([box.get(edge) for edge in BOX_EDGES], 4, box_label)
            world.append(dict(zip(BOX_EDGES, edges)))
        result[f"world_{kind}"] = world
    return result


def helper_box_samples(value, reference, label):
    helpers = {}
    for entry in items(value, f"{label}.helpers"):
        row = mapping(entry, f"{label}.helper")
        instance = integer(row.get("id"), f"{label}.helper.id")
        key = f"helper:{instance}"
        if key in helpers or row.get("sample") is None:
            raise ValueError(f"{label}: missing or duplicate helper box sample for {instance}")
        helpers[key] = fighter_box_pose(row["sample"], reference, f"{label}.{key}")
    return helpers


def fighter_box_samples(values, reference):
    players = items(values.get("players"), "hit-check.players")
    if len(players) != 2:
        raise ValueError("hit-check.players: expected exactly two primary slots")
    roster = dict(enumerate(players, 1))
    last_slot = 2
    for partner in items(values.get("partners"), "hit-check.partners"):
        partner = mapping(partner, "hit-check partner")
        slot = integer(partner.get("slot"), "hit-check partner slot", 3)
        if slot <= last_slot:
            raise ValueError("hit-check.partners: expected unique slots in ascending order")
        roster[slot] = partner["sample"]
        last_slot = slot
    role = "reference" if reference else "candidate"
    poses = {str(slot): fighter_box_pose(pose, reference, f"{role}.hit-check.slot[{slot}]")
             for slot, pose in roster.items()}
    if "helpers" in values:
        poses.update(helper_box_samples(values["helpers"], reference, f"{role}.hit-check"))
    return poses


def fighter_box_difference(left, right, path="/fighter_boxes"):
    if isinstance(left, dict) and isinstance(right, dict) and left.keys() == right.keys():
        pairs = ((key, left[key], right[key]) for key in left)
    elif isinstance(left, list) and isinstance(right, list) and len(left) == len(right):
        pairs = ((index, a, b) for index, (a, b) in enumerate(zip(left, right)))
    elif left is None or right is None or isinstance(left, (list, dict)) or isinstance(right, (list, dict)):
        return None if left is right else (path, left, right)
    else:
        return None if math.isclose(left, right, rel_tol=0, abs_tol=WORLD_BOX_PRECISION) else (path, left, right)
    for key, a, b in pairs:
        mismatch = fighter_box_difference(a, b, f"{path}/{key}")
        if mismatch:
            return mismatch
    return None
