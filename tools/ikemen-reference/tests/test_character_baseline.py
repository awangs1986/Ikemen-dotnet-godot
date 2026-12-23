import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


BASE = Path(__file__).resolve().parents[1] / 'independent'
CLI = BASE / 'capture.py'


class CharacterBaselineTests(unittest.TestCase):
    def test_wrong_release_is_rejected_before_starting_a_match(self):
        with tempfile.TemporaryDirectory() as directory:
            work = Path(directory)
            archive = work / 'wrong.zip'
            archive.write_bytes(b'wrong Ikemen release')
            output = work / 'trace.json'
            result = subprocess.run([sys.executable, CLI, 'kfm-hit', '--archive', archive,
                                     '--build', work / 'unused', '--output', output],
                                    capture_output=True, text=True)
            self.assertEqual(result.returncode, 2)
            self.assertIn('SHA-256', result.stderr)
            self.assertIn('Ikemen_GO-v1.0.0-windows.zip', result.stderr)
            self.assertFalse(output.exists())

    @unittest.skipUnless(os.getenv('IKEMEN_REFERENCE_BUILD') and os.getenv('IKEMEN_KFM_ARCHIVE'),
                         'set IKEMEN_REFERENCE_BUILD and IKEMEN_KFM_ARCHIVE for original Go playback')
    def test_fresh_go_matches_reproduce_all_archived_ticks(self):
        with tempfile.TemporaryDirectory() as directory:
            for tape in sorted((BASE / 'inputs').glob('*.json')):
                with self.subTest(tape=tape.stem):
                    output = Path(directory) / tape.name
                    command = [sys.executable, CLI, tape.stem, '--build', os.environ['IKEMEN_REFERENCE_BUILD'],
                               '--output', output]
                    if tape.stem.startswith('kfm-'):
                        command += ['--archive', os.environ['IKEMEN_KFM_ARCHIVE']]
                    result = subprocess.run(command, capture_output=True, text=True, timeout=45)
                    self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                    baseline = BASE / 'evidence' / tape.name
                    comparison = subprocess.run([sys.executable, BASE.parent / 'reference.py', 'compare',
                                                 baseline, output], capture_output=True, text=True)
                    self.assertEqual(comparison.returncode, 0, comparison.stdout + comparison.stderr)
                    reference = json.loads(baseline.read_bytes())['provenance']
                    actual = json.loads(output.read_bytes())['provenance']
                    for key in ('input_sha256', 'fixture_files', 'upstream_commit', 'source_sha256',
                                'observer_patch_sha256', 'observer_shim_sha256'):
                        self.assertEqual(actual[key], reference[key], key)

    def test_evidence_uses_pinned_assets_seed_and_actual_inputs(self):
        lock = json.loads((BASE / 'sources.json').read_bytes())
        tapes = sorted((BASE / 'inputs').glob('*.json'))
        self.assertEqual({p.stem for p in tapes}, {'kfm-travel', 'kfm-hit', 'kfm-guard', 'kfm-palm', 'dummy-guard',
                                                   'kfm-control', 'dummy-control'})
        for tape in tapes:
            with self.subTest(tape=tape.stem):
                data = json.loads(tape.read_bytes())
                trace = json.loads((BASE / 'evidence' / tape.name).read_bytes())
                provenance = trace['provenance']
                frames = trace['frames']
                self.assertEqual(trace['seed'], data['seed'])
                self.assertEqual(provenance['input_sha256'], hashlib.sha256(tape.read_bytes()).hexdigest())
                self.assertEqual(provenance['upstream_commit'], '81c6da71d689625e20db79586815b695da00dd6d')
                self.assertEqual([f['input'] for f in frames], data['inputs'])
                self.assertEqual([f['frame'] for f in frames], list(range(len(frames))))
                first_tick = 4 if tape.stem.startswith('dummy-') else 72
                self.assertEqual([f['tick'] for f in frames], list(range(first_tick, first_tick + len(frames))))
                self.assertEqual([p['facing'] for p in frames[0]['players']], [1, -1])
                self.assertEqual([p['position'] for p in frames[0]['players']], [[-16, 0, 0], [16, 0, 0]])
                files = provenance['fixture_files']
                if tape.stem.startswith('kfm-'):
                    for name, digest in lock['kfm']['files'].items():
                        self.assertEqual(files[name], digest, name)
                else:
                    for name, digest in lock['trainingdummy']['files'].items():
                        original = (BASE / 'third-party/FightersParadise' / name).read_bytes()
                        self.assertEqual(hashlib.sha256(original).hexdigest(), digest, name)
                        self.assertIn(digest, files.values(), name)

    def test_recorded_moves_include_airborne_motion_block_hit_and_command_palm(self):
        def frames(name):
            return json.loads((BASE / 'evidence' / (name + '.json')).read_text())['frames']

        travel = frames('kfm-travel')
        self.assertEqual(travel[2]['players'][0]['state'], 20)
        self.assertLess(travel[9]['players'][0]['position'][0], -16)
        self.assertEqual(travel[18]['players'][0]['state'], 50)
        self.assertLess(min(tick['players'][0]['position'][1] for tick in travel), -80)
        self.assertEqual(travel[57]['players'][0]['state'], 52)
        self.assertEqual(travel[57]['players'][0]['position'][1], 0)

        strike = frames('kfm-hit')
        guard = frames('kfm-guard')
        self.assertEqual([tick['input'][0] for tick in strike], [tick['input'][0] for tick in guard])
        self.assertEqual([strike[7]['players'][1]['state'], strike[8]['players'][1]['life']], [5000, 977])
        self.assertEqual([guard[i]['players'][1]['state'] for i in (5, 6, 7, 16)], [120, 130, 150, 151])
        self.assertEqual(guard[-1]['players'][1]['life'], 1000)

        palm = frames('kfm-palm')
        self.assertEqual(palm[10]['players'][0]['state'], 1000)
        self.assertEqual(palm[18]['players'][1]['state'], 5000)
        self.assertEqual(palm[19]['players'][1]['life'], 910)
        dummy = frames('dummy-guard')
        self.assertEqual(dummy[7]['players'][1]['state'], 150)
        self.assertEqual(dummy[8]['players'][1]['life'], 994)

    def test_both_players_can_start_a_move_on_the_first_captured_tick(self):
        for name in ('kfm-control', 'dummy-control'):
            with self.subTest(name=name):
                trace = json.loads((BASE / 'evidence' / (name + '.json')).read_bytes())
                first = trace['frames'][0]
                self.assertEqual([p['state'] for p in first['players']], [200, 200])
