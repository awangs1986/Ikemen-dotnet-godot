"""Compare real SaveFile/LoadFile packet-buffer behavior on Linux."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
OBSERVER = 'be09e8da860842d27f335df2aa132ab91b39bf80b66876efb53a7b10cb2c0516'
P1 = 'chars/hit-confirm/arity.def'
STAGE = 'stages/robot-duel.def'
INPUTS = 14
STOCK_RUNTIME = ('font/', 'external/', 'data/ikemen1/')


def digest(path):
    with path.open('rb') as source:
        return hashlib.file_digest(source, 'sha256').hexdigest()


def change_once(path, before, after):
    text = path.read_text(encoding='utf-8')
    if text.count(before) != 1:
        raise ValueError(f'Fixture selector changed in {path.name}: {before}')
    path.write_text(text.replace(before, after), encoding='utf-8')


def fixture_script(mode, warm):
    width = 25
    filters = ', '.join(['"known_"', *(f'"ignore{i:02d}_"' for i in range(1, width))])
    fmt = ' '.join(['%d'] * width)
    args = ', '.join(map(str, range(1, width + 1)))
    preheat = f'    PrintToConsole {{ text: "arity-preheat {fmt}"; params: {args} }}\n' if warm else ''
    op = 'SaveFile' if mode == 'save' else 'LoadFile'
    name = 'probe.gob' if mode == 'save' else 'shared-input.gob'
    probe = (f'    {op} {{ redirectid: (P2, ID); path: "{name}"; savedata: map; '
             f'maps: "exact_only"; maps.include: {filters}; }}\n')
    if mode == 'load':
        probe += '    SaveFile { redirectid: (P2, ID); path: "probe.gob"; savedata: map; }\n'
    return '''[Statedef -3]
if RoundState = 2 && !IsHelper && Map(a04_phase) = 0 {
    Map(a04_phase) := 1;
    Map(exact_only) := 7;
    Map(known_bonus) := 21;
    PrintToConsole { text: "arity-init" }
}
if RoundState = 2 && !IsHelper && TeamSide = 1 && Map(a04_phase) = 1 && GameTime > 6 {
    Map(a04_phase) := 2;
''' + preheat + probe + '}\n'


def run(command, cwd, log, env=None):
    task = subprocess.run(command, cwd=cwd, env=env, capture_output=True, timeout=45, check=False)
    log.with_suffix('.log').write_bytes(task.stdout + task.stderr)
    log.with_suffix('.exit').write_text(f'{task.returncode}\n')
    task.check_returncode()
    return task.stdout


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for item in ('go', 'dotnet', 'observer', 'stock', 'match-trace', 'runtime-lib-dir', 'output'):
        parser.add_argument('--' + item, required=True, type=lambda p: Path(p).resolve())
    a = parser.parse_args()
    lock = json.loads((ROOT / '.scratch/ikemen-godot-port/upstream/baseline.lock.json').read_text())
    stock = lock["archives"]["windows-x64"]
    if digest(a.stock) != stock['sha256'] or digest(a.observer) != OBSERVER:
        raise ValueError('Stock asset or Linux observer SHA-256 does not match the locked reference')
    a.output.mkdir()
    base = a.output / 'base'
    with ZipFile(ROOT / 'samples/SpriteDuel/content/duel.zip') as source:
        source.extractall(base)
    with ZipFile(a.stock) as source:
        for entry in source.namelist():
            if entry.startswith(STOCK_RUNTIME) and not (base / entry).is_file():
                source.extract(entry, base)
    shutil.copyfile(base / P1.replace('arity.def', 'robot.def'), base / P1)
    change_once(base / P1, 'st4 = round.cns', 'st4 = round.cns\nst5 = arity.zss')
    change_once(base / 'reference/match.lua', 'hit-confirm/robot.def', 'hit-confirm/arity.def')

    tape = a.output / 'input.json'
    tape.write_text(json.dumps({'schema': 1, 'seed': 783, 'inputs': [[0, 0]] * INPUTS}))
    scenario = a.output / 'scenario.json'
    scenario.write_text(json.dumps({'schema': 1, 'id': 't42-arity-linux', 'entry': 'engine',
                                   'seed': 783, 'limits': {'battle': INPUTS, 'ui': 0},
                                   'prevent_frame_skip': True, 'input': []}))
    gob = a.output / 'gob-fixture'
    run([a.go, 'build', '-o', gob, HERE / 'gob_fixture.go'], a.output, a.output / 'gob-build')
    report = {'observer_sha256': OBSERVER, 'stock_sha256': stock['sha256'],
              'match_trace_sha256': digest(a.match_trace),
              'core_sha256': digest(a.match_trace.with_name('Ikemen.Core.dll')), 'results': []}
    for mode in ('save', 'load'):
        for warm in (False, True):
            case = a.output / f'{mode}-{"warm" if warm else "cold"}'
            case.mkdir()
            script = fixture_script(mode, warm).encode()
            result = {'mode': mode, 'warm': warm, 'zss_sha256': hashlib.sha256(script).hexdigest()}
            signature = {}
            for engine in ('reference', 'candidate'):
                game = case / engine
                shutil.copytree(base, game)
                actor = (game / P1).parent
                (actor / 'arity.zss').write_bytes(script)
                if mode == 'load':
                    run([gob, 'arity-seed', actor], game, case / f'{engine}-seed')
                trace = case / f'{engine}.json'
                if engine == 'reference':
                    env = dict(os.environ, SDL_AUDIODRIVER='dummy', SDL_VIDEODRIVER='offscreen',
                               LIBGL_ALWAYS_SOFTWARE='1', LP_NUM_THREADS='2',
                               LD_LIBRARY_PATH=str(a.runtime_lib_dir), XDG_CACHE_HOME=str(a.output / 'cache'),
                               IKEMEN_HEADLESS_SCENARIO=str(scenario), IKEMEN_HEADLESS_OUTPUT=str(trace))
                    cmd = [a.observer, '-windowed', '-nojoy', '-p1', P1, '-p2', P1, '-s', STAGE,
                           '-config', 'reference/config.ini', '-rounds', '1', '-time', '5', '-draws', '0']
                else:
                    env = None
                    cmd = [a.dotnet, a.match_trace, '--root', game, '--p1', P1, '--p2', P1, '--stage', STAGE,
                           '--fight', 'reference/fight.def', '--config', 'reference/config.ini',
                           '--input', tape, '--output', trace]
                log = run(cmd, game, case / engine, env=env).decode().splitlines()
                preheat = 'arity-preheat ' + ' '.join(map(str, range(1, 26)))
                if log.count('arity-init') != 2 or log.count(preheat) != int(warm):
                    raise ValueError(f'{case.name}/{engine} did not execute the intended script')
                observed = json.loads(trace.read_bytes())
                if engine == 'reference':
                    ended = [row for row in observed['observations']
                             if row['domain'] == 'battle' and row['phase'] == 'end']
                    frames = [row['values'] for row in ended]
                    ticks = [row['tick'] for row in ended]
                else:
                    frames = observed['frames']
                    ticks = [row['frame'] for row in frames]
                if ticks != list(range(INPUTS)):
                    raise ValueError(f'{case.name}/{engine}: incomplete or unordered battle ticks')
                signature[engine] = [(f['round_state'], f['time'], f['rng_state'], f['input'],
                                      [(p['state'], p['life'], p['facing']) for p in f['players']]) for f in frames]
                decoded = json.loads(run([gob, 'arity-read', actor], game, case / f'{engine}-decode'))
                result[engine] = {'values': decoded, 'trace_sha256': digest(trace),
                                  'gob_sha256': digest(actor / 'probe.gob')}
            expected = ({'a04_phase': 1, 'exact_only': 7 if warm else 72, 'known_bonus': 29}
                        if mode == 'load' else {'known_': 0, 'known_bonus': 21} if warm else
                        {'exact_only': 7, 'known_bonus': 21})
            if result['reference']['values'] != expected:
                raise ValueError(f'{case.name}: native witness did not reach expected map state')
            result['first_frame_difference'] = next(
                (i for i, (ref, port) in enumerate(zip(signature['reference'], signature['candidate'])) if ref != port),
                None)
            result['pass'] = result['candidate']['values'] == expected and result['first_frame_difference'] is None
            report['results'].append(result)
    report['pass'] = all(row['pass'] for row in report['results'])
    (a.output / 'report.json').write_text(json.dumps(report, ensure_ascii=False, indent=2) + '\n')
    return 0 if report['pass'] else 1


if __name__ == '__main__':
    raise SystemExit(main())
