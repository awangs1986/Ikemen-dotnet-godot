"""Check run traces AND Linux file-event witnesses for distinct controlled late inputs."""
import argparse
import collections
import hashlib
import json
import re
from pathlib import Path
import subprocess
import sys

p=argparse.ArgumentParser(description=__doc__)
p.add_argument("trial",type=Path)
p.add_argument("menu_verifier",type=Path)
a=p.parse_args()
s=a.trial
audit=json.loads(subprocess.check_output([sys.executable,str(a.menu_verifier),str(s),"--require-complete"]))
assert audit['acceptance']=='pass'
assert audit['stats'][0]['modes']['netplayversus']['clear']==1
log=(s/'guest/run.log').read_text()
delivery=re.findall(r'T56-CORRECTION DELIVERY wire=(\d+) next=(\d+)',log)
rewind=re.findall(r'T56-CORRECTION REWIND wire=(\d+) next=(\d+) recomputed=(\d+) predicted=(\d+),(\d+) corrected=(\d+),(\d+)',log)
assert delivery==[('1042','1048'),('1102','1108')],delivery
assert rewind==[('1042','1048','6','0','0','8','0'),('1102','1108','6','8','0','0','0')],rewind
assert 'T56-CORRECTION' not in (s/'host/run.log').read_text()
fs_events=json.loads((s/'stats-inotify.json').read_text())
replacements=[e for e in fs_events if e['mask']==0x80]
assert collections.Counter(e['role'] for e in replacements)=={'host':1,'guest':1},fs_events
assert len(fs_events)==2 and all(e['cookie']>0 for e in fs_events),fs_events
trace=json.loads((s/'guest/trace.json').read_text())
rows=[x['values'] for x in trace['observations'] if (x['domain'],x['phase'])==('battle','rollback')]
affected={tick:[row['input'] for row in rows if row.get('wire_tick',row.get('wireTick'))==tick] for tick in [1042,1102]}
assert affected=={1042:[[8,0]],1102:[[0,0]]},affected
print(json.dumps({'scope':'Test-only delayed delivery after localhost UDP reception; Godot versus Godot formal Network menu.',
                  'delivered':delivery,'replayed':rewind,'confirmedAffectedFrames':affected,
                  'linuxAtomicStatsReplacements':replacements,'audit':audit},indent=2))
