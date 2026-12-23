"""Read back each observed bank separately and retain the caller's RHS expression count."""
from pathlib import Path
import sys
from controller_matrix import CASES,VARIABLES,MAPS

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))


def markers(lines):
    rows=[]
    for line in lines:
        if "[r23]" not in line:continue
        key,*numbers=line.partition("[r23]")[2].split()
        if len(numbers)==6:
            values=[int(x) for x in numbers[:3]]+[float(x) for x in numbers[3:]]
        elif len(numbers)==10:
            values=[int(x) if i<2 or i%2==0 else float(x) for i,x in enumerate(numbers)]
        else:
            raise ValueError("Bad marker: "+line[:250])
        rows.append([key,*values])
    return rows


def sample(name,trace,lines):
    rows=markers(lines)
    if name not in CASES or trace["completion"]!="complete":raise ValueError("Incomplete capture")
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=rows,gaps=validate(name,rows))


def validate(name,rows):
    arm=name.split("-")[1]
    gaps=[]
    def check(ok,label):
        if not ok:gaps.append(label)
    if arm in ("active","inactive"):
        order=["baseline"]+[k.lower() for k in VARIABLES+MAPS]+["next"]
        if [r[0] for r in rows]!=order:raise ValueError("Bank order: "+str([r[0] for r in rows]))
        expected=[11,11.25,22,22.25,33,33.25,44,44.25]
        check(rows[0][1:]==[8,0,*expected],"sentinels")
        calls=0
        for i,key in enumerate(order[1:-1]):
            if arm=="active":
                calls+=1
                owner=1 if key.startswith("parent") else 0 if key.startswith(("root","team")) else 2
                ismap="map" in key
                idx=2*owner+int(ismap)
                rhs=100+i+calls+(.5 if ismap else 0)
                expected[idx]=expected[idx]+rhs if key.endswith("add") else rhs
            check(rows[i+1][1:]==[8,calls,*expected],key)
        check(rows[-1][1:]==[9,calls,*expected],"retention")
    else:
        if [r[0] for r in rows]!=["set","add","multiply","gravity","restore"]:raise ValueError("Motion order")
        anchor=rows[0][1:4]
        accel=rows[0][-1]
        check(anchor[0]==7 and accel>0,"motion anchor")
        added=(6-2,-4+1)
        multiplied=(-added[0],added[1]*.5)
        states=[(6,-4),added,multiplied,(multiplied[0],multiplied[1]+accel),(0,0)]
        if arm=="identity":states[2:4]=[added,added]
        # Reuse the pinned CREG34 contract by adapting only the marker separators.
        import controller_plan
        formatted="\n".join(f"CREG34:{arm}:"+str(r[0])+"|"+"|".join(map(str,r[1:])) for r in rows)
        controller_plan.observations(formatted,arm)
        for row,(x,y) in zip(rows,states,strict=True):
            check(row[1:4]==anchor and row[-1]==accel and max(abs(row[4]-x),abs(row[5]-y))<=.000002,row[0])
    return gaps
