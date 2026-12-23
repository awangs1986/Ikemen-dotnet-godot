"""Verify a bounded, completed Linux rollback matchup or preserve its first difference.

Inputs are actual frozen host and guest traces plus their public recordings and stats.
A capped prefix, a shared trace gap, or missing roster proof (when requested) is not
a pass. This verifier does not determine Windows or entire-ticket acceptance.
"""
import argparse
import hashlib
import json
import struct
from itertools import zip_longest
from pathlib import Path


def audit(case, *, simul=False):
    roles=('host','guest')
    traces=[case/r/'trace.json' for r in roles]
    if not all(x.is_file() for x in traces):raise ValueError('missing actual trace(s)')
    docs=[json.loads(x.read_bytes()) for x in traces]
    sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
    rows=[[x['values'] for x in d['observations'] if (x['domain'],x['phase'])==('battle','rollback')] for d in docs]
    lineups=[[x['values'] for x in d['observations'] if (x['domain'],x['phase'])==('battle','lineup')] for d in docs]
    res=[[x for x in d['events'] if x['key'] in ('match-resolved','rollback-result')] for d in docs]
    rets=[[x for x in d['events'] if x['key']=='netplay-return'] for d in docs]
    def project(r):
        return (r.get('network_phase',r.get('networkPhase')),r.get('wire_tick',r.get('wireTick')),r['checksum'],r['input']) if r is not None else None
    def sync(r):
        v=r['values']
        return v['seed'],v.get('pre_match_time',v.get('preMatchTime'))
    diff=next((dict(index=i,host=x,guest=y) for i,(x,y) in enumerate(zip_longest(*rows)) if project(x)!=project(y)),None)
    out={'completion':[x['completion'] for x in docs], 'confirmedRows':list(map(len,rows)), 'firstDifference':diff,
         'lineup':lineups,'resolution':res,'return':rets,'traceSha':[sha(p) for p in traces]}
    assert all(len({(project(x)[0],project(x)[1]) for x in side})==len(side) for side in rows)
    out['nonneutral']=[sum(any(x['input']) for x in side) for side in rows]
    def continuous(data):
        count={}
        for row in data:
            phase,tick,*_=project(row)
            if not isinstance(phase,int) or tick!=count.get(phase,0):
                return False
            count[phase]=tick+1
        return bool(count)
    out['matchingConfirmedRange']=diff is None and all(map(continuous,rows))
    out['reachedReturn']=all(len(x)==1 for x in rets) and sync(rets[0][0])==sync(rets[1][0])
    out['bothComplete']=all(d['completion']=='complete' for d in docs)
    def phases(path):
        data=path.read_bytes()
        assert data[:10]==b"IKRPLCFG\x02\x00"
        i=14+struct.unpack_from("<I",data,10)[0]; header=data[:i]; result=[]
        while i<len(data):
            assert data[i:i+8]==b"IKRPLSYN" and i+16<=len(data)
            mark=struct.unpack_from("<ii",data,i+8); i+=16
            frames=[]
            while i<len(data) and data[i:i+8]!=b"IKRPLSYN":
                assert i+64<=len(data)
                frames.append(data[i:i+64]); i+=64
            result.append((mark,frames))
        return header,result
    out['correctSimul']=(all(any(x.get('team_modes')==[1,1] and x.get('team_sizes')==[2,2] for x in side) for side in lineups)
                         if simul and all(lineups) else None)
    paths=[]
    for role in roles:
        recs=list((case/role/'game/save/replays').glob('*.replay'))
        paths.append(recs)
        out[role+'Replay']=[{'sha256':sha(r),'size':r.stat().st_size} for r in recs]
    if all(len(x)==1 for x in paths):
        (ah,af),(bh,bf)=[phases(x[0]) for x in paths]
        out['wire']={'sameHeader':ah==bh,'phaseCounts':[len(af),len(bf)],'phases':[]}
        for index,((am,ax),(bm,bx)) in enumerate(zip(af,bf)):
            common=min(len(ax),len(bx))
            out['wire']['phases'].append({'index':index,'sameSync':am==bm,'sync':am,
                 'lengths':[len(ax),len(bx)],'common':common,'sameCommon':ax[:common]==bx[:common],
                 'additionalNeutralTail':all(x==bytes(64) for x in ax[common:]+bx[common:])})
    out['stats']=[json.loads(f.read_bytes()) if (f:=case/role/'game/save/stats.json').is_file() else None for role in roles]
    w=out.get('wire',{})
    wire_pass=(w.get('sameHeader') is True and w.get('phaseCounts')==[3,3] and all(
        x['sameSync'] and x['sameCommon'] and x['common']>0 and
        ((x['index']!=2 and x['lengths'][0]==x['lengths'][1]) or
         (x['index']==2 and x['additionalNeutralTail']))
        for x in w['phases']))
    stats=out['stats']
    out['declaredResultMatches']=all(len(x)==1 for x in res) and res[0][0]['values']==res[1][0]['values']
    out['acceptance'] = ('pass' if (out['matchingConfirmedRange'] and all(out['nonneutral']) and
        out['reachedReturn'] and out['bothComplete'] and out['declaredResultMatches'] and wire_pass and
        stats[0] is not None and stats[0]==stats[1] and (not simul or out['correctSimul'] is True))
        else 'not-accepted')
    return out


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('case',type=Path)
    p.add_argument('--simul',action='store_true', help='request a direct two-per-side Simul roster witness')
    p.add_argument('--require-complete',action='store_true', help='exit 2 when the bounded completed-match assertions cannot pass')
    args=p.parse_args()
    try:
        result = audit(args.case, simul=args.simul)
    except (OSError, ValueError, TypeError, KeyError, AssertionError, struct.error) as error:
        print(json.dumps({'acceptance': 'not-accepted', 'error': str(error)}))
        return 2 if args.require_complete else 0
    print(json.dumps(result, indent=2))
    return 2 if args.require_complete and result['acceptance'] != 'pass' else 0


if __name__ == '__main__':
    raise SystemExit(main())
