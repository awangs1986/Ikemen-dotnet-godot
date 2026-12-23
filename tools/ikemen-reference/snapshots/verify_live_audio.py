"""Exercise live script SaveState/LoadState against the three archived Go audio-rewind cases."""
import argparse
import json
from pathlib import Path
import re
import subprocess

from cases import CASES, HERE
from verify import ORIGINAL_SHA256, digest, prepare_case, read_rows


def run(args):
    reference = HERE / "original.jsonl.gz"
    if digest(reference) != ORIGINAL_SHA256:
        raise ValueError("The Go snapshot archive does not match the fixed digest.")
    assembly = args.assembly.resolve(strict=True)
    core = assembly.with_name("Ikemen.Core.dll")
    core_sha256 = digest(core)
    if args.core_sha256 and core_sha256 != args.core_sha256:
        raise ValueError("The loaded probe does not have the expected Ikemen.Core.dll.")
    result = args.output.resolve()
    result.mkdir()
    reported = {}
    names = {"winning-pose", "round-transition", "already-stopped-voices"}
    recorded = read_rows(reference)
    for case in CASES:
        if case.name not in names: continue
        folder=result/case.name
        flags = prepare_case(case, recorded[case.name], folder)
        tape = json.loads((folder / "a.json").read_bytes())
        fighter=folder/'game'/flags[flags.index('--p1')+1]
        data=fighter.read_bytes()
        data,count=re.subn(rb'(?im)^\[Files\][ \t]*$',b'[Files]\nst99 = live-boundary.zss',data,count=1)
        assert count==1,fighter
        fighter.write_bytes(data)
        fighter.with_name('live-boundary.zss').write_text('''[Statedef -4]
    ignoreHitPause if PlayerNo = 1 {
        if InputTime(w) = 1 { SaveState {} }
        if InputTime(m) = 1 { LoadState {} }
    }
    ''')
        inputs=tape['inputs']
        saved_at=case.next_input-1
        if case.name == 'winning-pose':
            # The win pose has no player input. Save immediately before its existing sound controller.
            # SaveState queues; the snapshot is still captured at the end of that simulation pass.
            state_file=fighter.with_name('round.cns')
            states=state_file.read_bytes()
            marker=b'[State 180, victory sound until next round]'
            assert states.count(marker)==1
            state_file.write_bytes(states.replace(marker,b'[State 180, checkpoint]\ntype = SaveState\n'
                b'triggerall = PlayerNo = 1\ntrigger1 = Time = 0\n\n'+marker,1))
        else:
            inputs[saved_at][0]|=4096
        requested_at=len(inputs)-1
        inputs[requested_at][0]|=8192
        # Resume with the archived A input at the corresponding first unsampled simulation tick.
        inputs.extend(recorded[case.name]['a']['inputs'][case.next_input:])
        (folder / 'live-input.json').write_text(json.dumps(tape), encoding='utf-8')
        proc=subprocess.run([args.dotnet,assembly,'--root',folder/'game',*flags,'--input',folder/'live-input.json',
            '--output',folder/'trace.json','--details',folder/'details.json'],text=True,capture_output=True,timeout=30)
        (folder/'run.log').write_text(proc.stdout+proc.stderr)
        if proc.returncode:
            reported[case.name]={'status':'execution-error','reason':(proc.stderr or proc.stdout)[-700:]}
            continue
        details=json.loads((folder/'details.json').read_bytes())
        natives=recorded[case.name]['loaded_a'][0]
        entry={'status':'observed','save_next_input':case.next_input,'injected_load_request':requested_at,
               'save_log':re.findall(r'^\d+: Game state saved$',proc.stdout,re.M),
               'load_log':re.findall(r'^\d+: Game state loaded$',proc.stdout,re.M),
               'go_first':{key:natives[key] for key in ('tick','sounds','sound_events')},'candidate':[]}
        for i in (saved_at,requested_at,requested_at+1):
            row=details[i]
            entry['candidate'].append({'external_input':i,'tick':row.get('tick'),'round':row.get('round'),
              'sounds':[[s['channel'] for s in row[key]['sound_channels']] for key in ('player1','player2')],
              'sound_events':row['sound_events']})
        if not (len(entry['save_log'])==len(entry['load_log'])==1):
            entry['status']='incomplete-script-witness'
        else:
            expected_suffix=recorded[case.name]['loaded_a']
            observed_suffix=details[requested_at+1:]
            entry['replayed']=len(observed_suffix)
            entry['difference']=None
            for offset,(actual,expected) in enumerate(zip(observed_suffix,expected_suffix,strict=True)):
                actual_channels = [[[voice[field] for field in ('voice', 'channel', 'group', 'number')]
                                    for voice in actual[pl]['sound_channels']] for pl in ('player1', 'player2')]
                expected_channels = expected['sounds']
                if (actual['tick'],actual_channels,actual['sound_events']) != (expected['tick'],expected_channels,expected['sound_events']):
                    entry['difference']={'offset':offset,'tick':[actual['tick'],expected['tick']],
                                         'channels':[actual_channels,expected_channels],
                                         'sound_events':[actual['sound_events'],expected['sound_events']]}
                    break
            entry['status']='behavior-difference' if entry['difference'] else 'pass-live-suffix'
        reported[case.name]=entry
    (result / 'observations.json').write_text(json.dumps({'core_sha256': core_sha256,
        'upstream_archive_sha256': ORIGINAL_SHA256, 'cases': reported}, indent=2) + '\n', encoding='utf-8')
    for name,row in reported.items():
        print(name,row['status'],row.get('save_log'),row.get('load_log'), flush=True)

    return 0 if all(r['status'] == 'pass-live-suffix' for r in reported.values()) else 1


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--assembly", required=True, type=Path)
    parser.add_argument("--core-sha256")
    parser.add_argument("--output", required=True, type=Path)
    raise SystemExit(run(parser.parse_args()))
