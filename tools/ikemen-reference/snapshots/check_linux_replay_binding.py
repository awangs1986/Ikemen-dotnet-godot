"""Bind actual Linux replay captures to the acceptance comparator and exercise release boundaries."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib, json, os, shutil, subprocess, sys
from pathlib import Path

def launch_checks(args):
    c = Path(__file__).resolve().parents[3]
    root = args.output.resolve()
    root.mkdir()
    cmp = c / 'tools/parity_acceptance.py'
    sys.path.insert(0, str(c / 'samples/InputInspector/tests'))
    from check_public_input_directions import fixture, MENU_PROFILE, SAMPLE
    go = args.go.resolve(strict=True)
    gd = args.godot.resolve(strict=True)
    game, wire, scene = fixture(args.stock, root)
    sc = root / 'scenario.json'

    def save(p, x):
        p.write_text(json.dumps(x, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')

    def sha(p):
        return hashlib.sha256(p.read_bytes()).hexdigest()

    def ref(p):
        return {'path': p.relative_to(root).as_posix(), 'sha256': sha(p)}
    sc = root / 'scenario.json'

    def launch(role):
        folder = root / role
        shutil.copytree(game, folder)
        replay = folder / 'save/replays/coop-reference.replay'
        replay.parent.mkdir(parents=True)
        replay.write_bytes(wire)
        ini = folder / 'save/config.ini'
        ini.write_text(MENU_PROFILE, encoding='utf-8')
        parts = []
        for d in ('data', 'font', 'stages', 'chars'):
            for piece in sorted((folder / d).rglob('*')):
                if piece.is_file():
                    parts.append({'path': piece.relative_to(folder).as_posix(), 'sha256': sha(piece)})
        stock = root / (role + '.resources.json')
        save(stock, parts)
        trace = root / (role + '.trace.json')
        log = root / (role + '.log')
        env = dict(os.environ)
        if role == 'reference':
            cmd = [str(go), *scene['arguments']]
            env.update(SDL_VIDEODRIVER='offscreen', SDL_AUDIODRIVER='dummy', LIBGL_ALWAYS_SOFTWARE='1', LP_NUM_THREADS='2', MESA_SHADER_CACHE_DISABLE='true', IKEMEN_HEADLESS_SCENARIO=str(sc), IKEMEN_HEADLESS_OUTPUT=str(trace))
            binaries = [go]
            build = args.reference_build
        else:
            cmd = [str(gd), '--headless', '--single-threaded-scene', '--fixed-fps', '60', '--path', str(SAMPLE), '--', '--ikemen-root', str(folder), *scene['arguments']]
            env.update(IKEMEN_ACCEPTANCE_SCENARIO=str(sc), IKEMEN_ACCEPTANCE_TRACE=str(trace))
            binaries = [gd, *[SAMPLE / '.godot/mono/temp/bin/Debug' / n for n in ('InputInspector.dll', 'Ikemen.Core.dll', 'Ikemen.Godot.dll')]]
            build = args.candidate_build
        install = root / (role + '.install.json')
        save(install, {'schema': 1, 'build': build, 'files': [{'name': p.name, 'sha256': sha(p)} for p in binaries], 'softwarePresentation': True, 'physicalInput': False})
        with log.open('wb') as out:
            subprocess.run(cmd, cwd=folder, env=env, check=True, stdout=out, stderr=subprocess.STDOUT, timeout=100)
        assert replay.read_bytes() == wire
        cap = root / (role + '.capture.json')
        subprocess.run([sys.executable, '-B', str(cmp), 'record', str(sc), '--role', role, '--platform', 'linux-x64', '--installation', str(install), '--trace', str(trace), '--build', build, '--input', f'tape={replay}', '--artifact', f'resources={stock}', '--artifact', f'playback_input={replay}', '--output', str(cap), '--command', *cmd], check=True)
        return {'identity': json.loads(cap.read_bytes())['identity'], 'capture': ref(cap)}
    with ThreadPoolExecutor(max_workers=2) as pool:
        roles = dict(zip(('reference', 'candidate'), pool.map(launch, ('reference', 'candidate')), strict=True))
    checks = [{'assertion': 'T67-A04', 'case': 'parity-bind-state-and-menu', 'windows': [{'domain': 'battle', 'phase': 'end', 'first': 0, 'last': 249, 'fields': ['/input', '/engine_tick', '/round_state', '/time', '/rng_state', '/players', '/mode']}, {'domain': 'ui', 'phase': 'input', 'first': 953, 'last': 958, 'fields': ['/stage', '/input']}], 'events': [{'domain': 'ui', 'phase': 'input', 'first': 953, 'last': 958, 'required': ['replay-return']}]}, {'assertion': 'T67-A04', 'case': 'parity-bind-stock-resources', 'artifacts': [{'name': 'resources', 'mode': 'sha256'}]}, {'assertion': 'T67-A04', 'case': 'linux-replay-input-rebind', 'artifacts': [{'name': 'playback_input', 'mode': 'sha256', 'independent': True}]}, {'assertion': 'T67-A04', 'case': 'parity-missing-physical-delay', 'artifacts': [{'name': 'physical_delay', 'mode': 'interval', 'field': '/ms', 'max_difference': 3}]}]
    doc = root / 'comparison.json'
    save(doc, {'schema': 1, 'scenario': ref(sc), 'inputs': {'tape': ref(root / 'same.replay')}, 'checks': checks, **roles})
    res = subprocess.run([sys.executable, '-B', str(cmp), 'compare', str(doc), '--output', str(root / 'receipt.json')], check=False)
    d = json.loads((root / 'receipt.json').read_bytes())
    outcomes = {k['case']: k['verdict'] for k in d['checks']}
    assert res.returncode == 2 and outcomes == {'parity-bind-state-and-menu': 'pass', 'parity-bind-stock-resources': 'pass', 'linux-replay-input-rebind': 'pass', 'parity-missing-physical-delay': 'unverifiable'}, outcomes
    print('PASS Linux current replay records, state/menu and assets; absent physical interval stays inconclusive', flush=True)
    plan = root / 'plan.json'
    save(plan, {'schema': 1, 'reference': roles['reference']['identity'], 'candidate': roles['candidate']['identity'], 'comparisons': [ref(doc)], 'requirements': [{'assertion': 'T67-A04', 'cases': [r['case'] for r in checks]}]})
    native_release = root / 'windows-release.json'
    run = subprocess.run([sys.executable, '-B', str(cmp), 'summarize', str(plan), '--windows-release', '--output', str(native_release)], check=False, capture_output=True, text=True)
    report = json.loads(run.stdout)
    assert run.returncode == 2 and not report.get('windows_release_ready', False)
    assert any('requires native Windows x64' in row.get('reason', '') for row in report['checks'])
    (root / 'windows-rejection-stdout.json').write_text(run.stdout, encoding='utf-8')
    print('PASS Linux capture cannot be reused to sign Windows release', flush=True)
    stock = root / 'candidate.resources.json'
    raw = stock.read_bytes()
    stock.write_bytes(raw + b'\n')
    try:
        negative = root / 'altered-resource.json'
        comparison = subprocess.run([sys.executable, '-B', str(cmp), 'compare', str(doc), '--output', str(negative)], check=False)
        observed = {k['case']: k['verdict'] for k in json.loads(negative.read_bytes())['checks']}
        assert comparison.returncode == 2 and observed['parity-bind-stock-resources'] == 'unverifiable'
        assert observed['parity-bind-state-and-menu'] == 'pass'
    finally:
        stock.write_bytes(raw)
    print('PASS changed resource is rejected without invalidating unaffected state/menu capture', flush=True)

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ('go', 'godot', 'stock', 'output'):
        parser.add_argument('--' + name, type=Path, required=True)
    parser.add_argument('--reference-build', required=True)
    parser.add_argument('--candidate-build', required=True)
    launch_checks(parser.parse_args())
if __name__ == '__main__':
    main()
