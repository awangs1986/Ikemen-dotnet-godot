"""Read physical identity and stale-target evidence from 12 unshifted battle ticks."""
from copy import deepcopy


def project(trace):
    phases = {}
    for key in ("helpers", "object-contacts", "input", "end"):
        rows = [r for r in trace["observations"] if r["domain"] == "battle" and r["phase"] == key]
        if [r["tick"] for r in rows] != list(range(12)):
            raise ValueError("Missing or duplicate " + key)
        phases[key] = [row["values"] for row in rows]
    tables = []
    for tick, frame in enumerate(phases["helpers"]):
        values = {}
        for helper in frame["helpers"]:
            uid = str(helper["id"])
            if uid in values:
                raise ValueError(f"Duplicate instance at {tick}: {uid}")
            values[uid] = {k: helper[k] for k in ("helper_id","root_id","parent_id","slot","state","state_time",
                                                "target_ids","binder_id","target_bound","bind_time","life","position")}
        tables.append(values)
    return tables, phases


def sample(name, trace):
    tables, phases = project(trace)
    gaps = []
    def check(ok, reason):
        if not ok:
            gaps.append(reason)
    contacts = [[t,c["attacker_id"],c["target_id"]] for t,r in enumerate(phases["object-contacts"])
                for c in r["contacts"]]
    expected = [[0,58,59],[3,58,60]]
    check(contacts == expected, "sibling-target-order")
    check(all(row["input"] == ([0,128] if name=="replace" and t==2 else [0,0])
              for t,row in enumerate(phases["input"])), "one-X")
    check(all(set(table) == ({"58","60","61"} if name=="replace" and t>=2 else {"58","59","60"})
              for t,table in enumerate(tables)), "live-instances")
    for table in tables:
        for key, item in table.items():
            actual = tuple(item[k] for k in ("helper_id","root_id","parent_id","slot"))
            check(actual == ((80,56,56,1) if key=="58" else (81,57,57,2)), "family")
    if name != "siblings":
        check(tables[1]["58"]["target_ids"] == [59] and tables[1]["59"]["binder_id"] == 58
              and tables[1]["59"]["bind_time"] == 3 and tables[1]["59"]["target_bound"], "active-binding")
        if name == "replace":
            check("59" not in tables[2] and tables[2]["58"]["target_ids"] == [] and
                  tables[3]["58"]["target_ids"] == [60], "cleanup")
            check(all("61" in table and not table["61"]["target_bound"] and table["61"]["binder_id"] == -1
                      and not ({59,61} & set(table["58"]["target_ids"])) for table in tables[2:]), "stale-reference")
        else:
            check("59" in tables[2] and tables[2]["59"]["binder_id"] == 58, "binding-disappeared")
    return dict(contacts=contacts, ticks=len(tables), tables=tables, gaps=sorted(set(gaps)))


def controls(a, b, compare):
    """Mutation of an isolated copy of the candidate's observed data only."""
    results = {}
    if compare(a,b):
        return {"baseline":"difference"}
    for t,uid,key,value in ((0,"60","parent_id",56), (1,"58","target_ids",[60])):
        test = deepcopy(b)
        if test[t][uid][key] == value:
            raise ValueError("No-op negative control")
        test[t][uid][key] = value
        diff = compare(a,test)
        if not diff or not diff["field"].startswith(f"/{t}/{uid}/{key}"):
            raise ValueError("Undetected " + key)
        results[key] = diff
    return results
