"""Join registered names to bounded Windows evidence. Coverage of an index is not branch parity."""
from collections import Counter
from copy import deepcopy
import hashlib
import json
from pathlib import Path


def require(ok,why):
    if not ok:raise ValueError(why)


def load(base,name,sha):
    path=base/name/"evidence"/"summary.json"
    require(path.resolve(strict=True)==path and path.is_file(),"Changed location "+name)
    raw=path.read_bytes()
    require(hashlib.sha256(raw).hexdigest()==sha,"Changed summary "+name)
    return json.loads(raw)


def missing(routes,table):
    return sorted(set(routes)-{row["token"] for row in table})


def activation(rows):
    return sorted(name for name,record in rows.items() if record["inactive"][0]!=record["inactive"][1])


def join(base,table,pins,new):
    inventory=load(base,"r23inventory01",pins["r23inventory01"])
    path=base/"r23inventory01/evidence/routes.json"
    require(path.resolve(strict=True)==path,"Unexpected route location")
    raw=path.read_bytes()
    require(hashlib.sha256(raw).hexdigest()==inventory["routes_sha256"],"Route integrity")
    original=json.loads(raw)
    routes={item["token"]:item for item in original}
    require(len(routes)==len(original)==len(table)==159 and not missing(routes,table),"Name inventory")
    require("varset" in inventory["controls"]["absent"] and "gravity" in inventory["controls"]["empty"],"Static counterexamples")
    require(missing(routes,[row for row in table if row["token"]!="varset"])==["varset"],"Undetected name deletion")
    jobs=Counter()
    for row in table:
        require(all(row.get(k) not in ("",None,"—","待核") for k in
            ("token","group","batch","parameters","observed_job","observed_case","control_case","review_limit")),
            "Empty row "+row["token"])
        jobs.update(row["observed_job"].split(" / "))
    require(set(jobs)==(set(pins)-{"r23inventory01"})|{"r23gatespair01"},"Missing or extra summaries")
    results={}
    for name,count in sorted(jobs.items()):
        if name=="r23gatespair01":
            require(all(v["exit"]==0 for v in new.values()),"Gates not paired")
            results[name]=dict(mentions=count,paired={k:v["sha256"] for k,v in new.items()})
            continue
        doc=load(base,name,pins[name])
        results[name]=dict(mentions=count,sha256=pins[name],status=doc.get("verdict",doc.get("status")))
        if name=="r23widepair01":
            measured={k:v for k,v in doc["effects"].items() if v["result"]=="observed"}
            require(len(measured)==44 and not activation(measured),"Missing clean controls")
            for actor,record in measured.items():
                require(record["controls"]==[[actor],[actor]],"Activation not localized "+actor)
                sample=deepcopy(measured)
                sample[actor]["inactive"][:2]=[record["before"],record["after"]]
                require(activation(sample)==[actor],"Wrong activation target "+actor)
            results[name]["forced_transition_copies"]=sorted(measured)
    return dict(scope="Name-to-receipt index only. Preserve each case and guard limitation.",
                names=len(table),jobs=results,groups=dict(Counter(row["group"] for row in table)),
                original_sha256=inventory["routes_sha256"],missing=[],duplicates=[],negative_controls=inventory["controls"])
