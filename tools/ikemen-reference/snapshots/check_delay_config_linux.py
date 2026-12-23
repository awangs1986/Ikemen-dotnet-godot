"""Check ordinary legacy settings negotiation in isolated Linux loopback games."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import socket
import subprocess
import tempfile
import time
SAMPLE = Path(__file__).resolve().parents[3] / 'samples/InputInspector'
ORDERS = (('go', 'go'), ('go', 'godot'), ('godot', 'go'))
CASES = ('motif', 'aspect', 'cosmetic')
VERSION_ORDERS = (('go', 'test-v2'), ('test-v2', 'go'), ('godot', 'test-v2'), ('test-v2', 'godot'))

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def run(out, engines, case, go, gd, stock, defs, *, alternate_go=None, relay_factory=None):
    active = relay_factory is not None
    c = SAMPLE
    with socket.socket() as sk:
        sk.bind(('127.0.0.1', 0))
        port = sk.getsockname()[1]
    relay = relay_factory(port) if active else None
    procs = []
    try:
        for i, role in enumerate(('host', 'guest')):
            engine = engines[i]
            r = out / role
            r.mkdir()
            game = r / 'game'
            shutil.copytree(stock, game)
            (game / 'save').mkdir()
            (game / 'resources').mkdir()
            (game / 'resources/defaultConfig.ini').write_bytes(re.sub(b'^FirstRun\\s*=\\s*1\\b', b'FirstRun = 0', defs, flags=re.M))
            width, height = (800, 600) if i and case == 'aspect' else (960, 540) if i else (1280, 720)
            picked = 'data/ikemen1/system.def'
            if i and case == 'motif':
                a = game / picked
                b = a.with_name('system-alternate.def')
                shutil.copyfile(a, b)
                picked = 'data/ikemen1/system-alternate.def'
            if i and case == 'cosmetic':
                a = game / 'data/ikemen1/system.def'
                text = a.read_bytes()
                a.unlink()
                a.write_bytes(text + b'\n; local cosmetic evidence\n')
            listen_port = relay.port if relay and i else port
            ini = game / 'save/config.ini'
            ini.write_text(f'[Config]\nFirstRun = 0\nMotif = {picked}\n\n[Netplay]\nListenPort = {listen_port}\nRollbackNetcode = 0\n\n[Video]\nGameWidth = {width}\nGameHeight = {height}\nFightAspectWidth = 0\nFightAspectHeight = 0\n')
            if case == 'host-options':
                life = 150 if i else 80
                ini.write_text(ini.read_text(encoding='utf-8') + f'\n[Options]\nLife = {life}\n', encoding='utf-8')
            if engine in ('go', 'test-v2'):
                path = game / 'external/script/main.lua'
                raw = path.read_bytes()
                path.unlink()
                anchor = b"\n\t\tenterNetPlay(flags['-ip'])\r\n"
                assert raw.count(anchor) == 1
                raw = raw.replace(anchor, anchor + b'\t\tprint("CLI PHASE connection")\n')
                path.write_bytes(raw)
            args = ['-p1.color', '1', '-p2.color', '2', '-nojoy', '-nosound', '-p1', 'kfm', '-p2', 'kfm', '-p1.ai', '0', '-p2.ai', '0', '-time', '1', '-rounds', '1', '-draws', '0', '-ip', '127.0.0.1' if i else '', '-log', 'cli-result.log']
            scenario = r / 'scenario.json'
            trace = r / 'trace.json'
            scene = dict(schema=1, id=f't55-{case}-{role}', entry='game', seed=1729,
                         arguments=args, input=[], ui_from_startup=True,
                         limits={'ui': 50000, 'battle': 50000}, stop={'domain': 'battle', 'tick': 10000})
            if active:
                scene['delay_input'] = [
                    {'phase': 1, 'tick': tick, 'players': [8, 4] if tick < 492 else [16, 32]}
                    for tick in range(479, 493)
                ]
            scenario.write_text(json.dumps(scene), encoding='utf-8')
            if engine in ('go', 'test-v2'):
                env = dict(os.environ, SDL_VIDEODRIVER='offscreen', SDL_AUDIODRIVER='dummy', LIBGL_ALWAYS_SOFTWARE='1', LP_NUM_THREADS='2', IKEMEN_HEADLESS_SCENARIO=str(scenario), IKEMEN_HEADLESS_OUTPUT=str(trace))
                cmd = [str(alternate_go if engine == 'test-v2' else go), *args]
            else:
                env = dict(os.environ, IKEMEN_ACCEPTANCE_SCENARIO=str(scenario), IKEMEN_ACCEPTANCE_TRACE=str(trace))
                env.pop('LD_LIBRARY_PATH', None)
                for key in ('HOME', 'XDG_CONFIG_HOME', 'XDG_DATA_HOME', 'XDG_CACHE_HOME'):
                    d = r / key
                    d.mkdir()
                    env[key] = str(d)
                cmd = [str(gd), '--headless', '--audio-driver', 'Dummy', '--fixed-fps', '60', '--path', str(c), '--', '--ikemen-launch-root', str(game), *args]
            with (r / 'run.log').open('wb') as f:
                proc = subprocess.Popen(cmd, cwd=game, env=env, stdout=f, stderr=subprocess.STDOUT)
            procs.append((role, engine, r, proc))
            if not i:
                for attempt in range(160):
                    if 'CLI PHASE connection' in (r / 'run.log').read_text(errors='replace'):
                        break
                    if engine == 'godot' and attempt > 35 or proc.poll() is not None:
                        break
                    time.sleep(0.05)
                if engine in ('go', 'test-v2'):
                    time.sleep(0.15)
        result = {}
        for role, engine, r, proc in procs:
            try:
                rc = proc.wait(timeout=50)
            except subprocess.TimeoutExpired:
                proc.kill()
                proc.wait()
                rc = 'timeout'
            args = (r / 'run.log').read_text(errors='replace')
            shots = [v for v in args.splitlines() if re.search('sync config|Config.Motif|mismatch|aspect|fingerprint|Could not connect|fatal|Error:', v, re.I)]
            replays = [f.stat().st_size for f in (r / 'game/save/replays').glob('*.replay')]
            ts = json.loads((r / 'trace.json').read_text()) if (r / 'trace.json').is_file() else {}
            result[role] = {'engine': engine, 'status': rc, 'markers': shots[-17:], 'replaySizes': replays, 'reportedResult': (r / 'game/cli-result.log').is_file(), 'battleRows': len([a for a in ts.get('observations', []) if a['domain'] == 'battle']), 'match': [a for a in ts.get('events', []) if a['key'] == 'match-complete'], 'logSha256': digest(r / 'run.log'), 'traceSha256': digest(r / 'trace.json') if ts else None}
        match = verify(out, case, result, active=active)
        if relay:
            match['relay'] = relay.finish()
        (out / 'receipt.json').write_text(json.dumps(match, indent=2) + '\n', encoding='utf-8')
        return match
    finally:
        for _, _, _, proc in procs:
            if proc.poll() is None:
                proc.kill()
                proc.wait()
        if relay:
            relay.close()

def verify(folder, case, result, *, active=False):
    assert all((v['status'] in (0, 2) and (not v['replaySizes']) for v in result.values())), result
    if case in ('motif', 'aspect', 'version'):
        reason = {'motif': 'Config.Motif', 'aspect': 'effective fight aspect differs',
                  'version': 'Sync config version mismatch'}[case]
        for side, v in result.items():
            assert not v['reportedResult'] and v['battleRows'] == 0 and (not v['match']), (side, v)
            raw = (folder / side / 'run.log').read_text(encoding='utf-8', errors='replace')
            assert reason in raw, (side, reason, raw)
        return {'case': case, 'reason': reason, 'peers': result}
    docs = [json.loads((folder / side / 'trace.json').read_bytes()) for side in ('host', 'guest')]
    frames = [[r for r in d['observations'] if (r['domain'], r['phase']) == ('battle', 'end')] for d in docs]
    expected_count = 523 if active else 613
    assert len(frames[0]) == len(frames[1]) == expected_count
    # Exact shared gameplay observations, without treating host-local counters as wire time.
    for n, (a, b) in enumerate(zip(*frames, strict=True)):
        assert a == b, (case, n, a, b)
    h, g = (result['host'], result['guest'])
    assert h['reportedResult'] and g['reportedResult'] and (h['match'] == g['match'])
    assert len(h['match']) == 1 and h['match'][0]['tick'] == expected_count - 1
    nonneutral = sum(any(value != 0 for value in row['values']['input']) for row in frames[0])
    if active:
        assert nonneutral == 14, nonneutral
    assert h['match'][0]['values'] == {'winner': -1, 'wins': [1, 1]}
    for peer in result.values():
        if peer['engine'] == 'go':
            exchange = [l for l in peer['markers'] if 'Netplay sync config' in l and 'strict=' in l]
            assert len(exchange) >= 2 and all(('fingerprint=""' in l for l in exchange)), exchange
    receipt = {'case': case, 'strictBattleEndRows': expected_count, 'nonneutralRows': nonneutral,
               'fingerprint': '', 'peers': result}
    if case == 'host-options':
        active_life = [[p['life'] for p in side[0]['values']['players']] for side in frames]
        settlement_life = [[p['life'] for p in side[-1]['values']['players']] for side in frames]
        assert active_life == [[800, 800], [800, 800]], active_life
        assert settlement_life == [[1000, 1000], [1000, 1000]], settlement_life
        saved = [(folder / role / 'game/save/config.ini').read_text(encoding='utf-8')
                 for role in ('host', 'guest')]
        percentages = [int(re.search(r'^Life\s*=\s*(\d+)', ini, re.M)[1]) for ini in saved]
        assert percentages == [80, 150], percentages
        receipt['life'] = {'active': active_life, 'settlement': settlement_life, 'savedPercentages': percentages}
    return receipt

def main():
    p = argparse.ArgumentParser(description=__doc__)
    for name in ('go', 'godot', 'stock', 'go-defaults', 'output'):
        p.add_argument('--' + name, type=Path, required=True)
    p.add_argument('--case', action='append', choices=(*CASES, 'version', 'host-options'))
    p.add_argument('--test-sync-v2', type=Path,
                   help='Pinned Go acceptance build with only syncConfigVersion changed from 1 to 2')
    a = p.parse_args()
    if a.case and 'version' in a.case and a.test_sync_v2 is None:
        p.error('the version test requires --test-sync-v2')
    out = a.output.resolve()
    out.mkdir()
    cases = {}
    for mode in a.case or CASES:
        orders = VERSION_ORDERS if mode == 'version' else ORDERS
        if mode == 'host-options':
            orders = (*orders, ('godot', 'godot'))
        for order in orders:
            name = '-'.join((*order, mode))
            with tempfile.TemporaryDirectory(prefix='t55-local-negotiation-', dir=out) as temporary:
                work = Path(temporary)
                cases[name] = run(work, order, mode, a.go.resolve(strict=True), a.godot.resolve(strict=True),
                                  a.stock.resolve(strict=True), a.go_defaults.read_bytes(),
                                  alternate_go=a.test_sync_v2.resolve(strict=True) if a.test_sync_v2 else None)
                for role in ('host', 'guest'):
                    target = out / name / role
                    target.mkdir(parents=True)
                    for piece in ('run.log', 'trace.json', 'scenario.json'):
                        source = work / role / piece
                        if source.is_file():
                            shutil.copyfile(source, target / piece)
                message = ('host life 800, settlement life 1000, guest configuration stays 150%'
                           if mode == 'host-options' else 'legacy blank fingerprint and 613 battle rows')
                print(f'PASS T55 {name}: ' + cases[name].get('reason', message), flush=True)
    receipt = {'cases': cases, 'goSha256': digest(a.go), 'godotSha256': digest(a.godot),
               'defaultsSha256': digest(a.go_defaults)}
    if a.test_sync_v2:
        receipt['alternateGoSha256'] = digest(a.test_sync_v2)
    (out / 'receipt.json').write_text(json.dumps(receipt, indent=2) + '\n', encoding='utf-8')
if __name__ == '__main__':
    main()
