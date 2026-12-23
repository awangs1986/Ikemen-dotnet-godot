"""Compare two-slot command buffering around a real scripted rewind in pinned Go and C#."""

import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess

from check_combined_restore import prepare


def setup(output, stock):
    fixture=output/'fixture'
    prepare(fixture,stock)
    game=fixture/'game'
    char=game/'chars/hit-confirm'
    defn=char/'fighter.def'
    text=defn.read_text()
    commands = [line.split("=", 1)[1].strip() for line in text.splitlines()
                if "=" in line and line.split("=", 1)[0].strip() == "cmd"]
    assert len(commands) == 1
    command = char / commands[0]
    cmd='\n[Command]\nname = "charge_probe"\ncommand = ~3x, b\ntime = 8\nbuffer.time = 4\n'
    command.write_text(command.read_text()+'\n'+cmd)
    sc=char/'combined.zss'
    text=sc.read_text()
    assert text.count('[Statedef -4]')==1
    pos='[Statedef -4]\n'
    inject='''ignoreHitPause if RoundNo = 1 && RoundState = 2 && PlayerNo <= 2 {
 PrintToConsole { text: "COMMAND t=%d p=%d x=%d b=%d on=%d facing=%d state=%d";
  params: GameTime, PlayerNo, InputTime(x), InputTime(b), (Command = "charge_probe"), Facing, StateNo }
}
'''
    sc.write_text(text.replace(pos,pos+inject))
    return game

def make(branch):
    # At tick 17 the script rewinds by ten frames. Reapply the remaining
    # inputs; B omits only the final P1 press after loading.
    vals={3:[16,0], 4:[128,0], 5:[128,0], 6:[128,128], 7:[4096,128],8:[0,128],
          9:[32,0],11:[0,32],17:[8192,0],18:[0,128],19:[32 if branch=='a' else 0,0],
          21:[0,32],32:[64,0],103:[64,0]}
    return {'schema':1,'id':'t39-command-load-'+branch,'entry':'engine','seed':783,
           'arguments':['-windowed','-nojoy','-config','reference/config.ini','-r','reference/system.def','-lua','reference/match.lua'],
           'input':[{'domain':'battle','tick':t,'players':v} for t,v in sorted(vals.items())],
           'limits':{'battle':190,'ui':0},'prevent_frame_skip':True,'stop':{'domain':'battle','event':'match-resolved'}}


def run_game(role, branch, out, fixture, args):
    sj=out/f'{branch}.json'
    scen=json.loads(sj.read_text())
    work=out/f'{role}-{branch}'
    shutil.copytree(fixture,work)
    trace=out/f'{role}-{branch}.json'
    log=out/f'{role}-{branch}.log'
    dlg=dict(os.environ)
    if role=='go':
        dlg.update(SDL_VIDEODRIVER='offscreen', SDL_AUDIODRIVER='dummy',LIBGL_ALWAYS_SOFTWARE='1',
            LP_NUM_THREADS='2',MESA_SHADER_CACHE_DISABLE='true', IKEMEN_HEADLESS_SCENARIO=str(sj), IKEMEN_HEADLESS_OUTPUT=str(trace))
        command=[str(args.go),*scen['arguments']]
    else:
        f='chars/hit-confirm/fighter.def'
        command=[args.dotnet,str(args.matchtrace),'--root',str(work),'--p1',f,'--p2',f,'--stage','stages/hit-confirm.def',
              '--fight','reference/fight.def','--config','reference/config.ini','--motif','reference/system.def','--wins','2',
              '--game-mode','quickvs','--scenario',str(sj),'--output',str(trace)]
    with log.open('wb') as file:
        result=subprocess.run(command,cwd=work,env=dlg,stdout=file,stderr=subprocess.STDOUT,timeout=110)
    if result.returncode != 0 or not trace.is_file():
        raise RuntimeError(f'{role}-{branch} failed (exit {result.returncode}): see {log}')


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def verify(out):
    paired={}
    active={}
    for case in 'ab':
        native,port=[json.loads((out/f'{r}-{case}.json').read_text()) for r in ('go','port')]
        assert native['completion']==port['completion']=='complete'
        rows=[[v for v in t['observations'] if (v['domain'],v['phase'])==('battle','end')] for t in (native,port)]
        assert len(rows[0]) == len(rows[1]) == 154, case
        for i, (a, b) in enumerate(zip(*rows, strict=True)):
            assert a == b, (case, 'first battle mismatch', i, a, b)
        events=[[v for v in t['events'] if v['key']=='match-resolved'] for t in (native,port)]
        assert events[0]==events[1] and len(events[0]) == 1 and events[0][0]['tick']==153 and events[0][0]['values']=={'winner':1,'wins':[2,0]}
        lines=[[v for v in (out/f'{r}-{case}.log').read_text().splitlines() if v.startswith(('COMMAND ','COMBINED Save','COMBINED Load'))] for r in ('go','port')]
        assert len(lines[0]) == len(lines[1]) == 74, case
        for i, (a, b) in enumerate(zip(*lines, strict=True)):
            assert a == b, (case, 'first command mismatch', i, a, b)
        i=lines[0].index('COMBINED Load tick=21')
        assert lines[0].count('COMBINED Save tick=11')==1
        assert lines[0][i+2].startswith('COMMAND t=12 p=1 x=-2 b=-13 on=0')
        assert lines[0][i+3].startswith('COMMAND t=12 p=2 x=3 b=-13 on=0')
        seen={}
        for p in [1,2]:
            seen[p]=[int(re.search(r'^COMMAND t=(\d+)',line)[1]) for line in lines[0][i+2:] if f' p={p} ' in line and ' on=1 ' in line]
        active[case]=seen
        paired[case]={'rows':154,'witnessLines':74,'events':events[0],'activeAfterLoad':seen,
            'traceSha256':[sha(out/f'{r}-{case}.json') for r in ('go','port')],
            'logSha256':[sha(out/f'{r}-{case}.log') for r in ('go','port')],
            'scenarioSha256': sha(out / f'{case}.json')}
    assert active=={'a':{1:[13,14,15,16],2:[15,16,17,18]},'b':{1:[],2:[15,16,17,18]}}
    for case in paired:
        print(f'PASS T39 command restore {case}: 154 battle rows, 74 command observations', flush=True)
    return paired


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--go', type=Path, required=True, help='Built pinned Linux Go acceptance observer')
    parser.add_argument('--matchtrace', type=Path, required=True, help='Current candidate MatchTrace.dll')
    parser.add_argument('--dotnet', default='dotnet')
    parser.add_argument('--stock', type=Path, required=True, help='Verified stock data tree')
    parser.add_argument('--output', type=Path, required=True, help='New isolated test output directory')
    args = parser.parse_args()
    args.go, args.matchtrace = args.go.resolve(strict=True), args.matchtrace.resolve(strict=True)
    out = args.output.resolve()
    out.mkdir()
    fixture = setup(out, args.stock)
    for branch in 'ab':
        (out / f'{branch}.json').write_text(json.dumps(make(branch)), encoding='utf-8')
    with ThreadPoolExecutor(max_workers=2) as pool:
        checks = [pool.submit(run_game, role, branch, out, fixture, args)
                  for branch in 'ab' for role in ('go', 'port')]
        for check in checks:
            check.result()
    receipt = {'goSha256': sha(args.go), 'matchtraceSha256': sha(args.matchtrace),
               'coreSha256': sha(args.matchtrace.with_name('Ikemen.Core.dll')),
               'paired': verify(out)}
    (out / 'receipt.json').write_text(json.dumps(receipt, indent=2) + '\n', encoding='utf-8')


if __name__ == '__main__':
    main()
