"""Public combat trace compared with independent Ikemen GO match output."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[3]
REF = ROOT / 'tools/ikemen-reference'
PROJECT = ROOT / 'tools/MatchTrace'
DOTNET = os.environ.get('DOTNET', 'dotnet')
sys.path.insert(0, str(REF / 'matches'))
from cases import CASES, FIGHTER, prepare

class MatchTraceTests(unittest.TestCase):
    def test_both_slots_match_every_original_walking_field(self):
        expected = json.loads((REF / 'evidence/walk.json').read_bytes())['frames']
        with tempfile.TemporaryDirectory() as temp:
            out = Path(temp) / 'actual.json'
            run = subprocess.run([DOTNET, 'run', '--project', str(PROJECT), '--',
                                  '--root', str(REF / 'fixture'), '--config', 'reference/config.ini',
                                  '--p1', 'chars/reference-walker/reference-walker.def',
                                  '--p2', 'chars/reference-walker/reference-walker.def',
                                  '--stage', 'stages/reference-flat.def', '--fight', 'reference/fight.def',
                                  '--input', str(REF / 'cases/walk.json'), '--output', str(out)],
                                 capture_output=True, text=True)
            self.assertEqual(run.returncode, 0, run.stdout + run.stderr)
            self.assertEqual(expected, json.loads(out.read_bytes())['frames'])


    def test_changed_round_settings_and_real_actor_execution_order(self):
        baselines = json.loads((REF / 'matches/original.json').read_bytes())
        with tempfile.TemporaryDirectory() as directory:
            temp = Path(directory)
            for name, (seed, inputs) in CASES.items():
                with self.subTest(name=name):
                    game = temp / name
                    prepare(game, name)
                    tape, out, detail = temp / 'input.json', temp / 'trace.json', temp / 'detail.json'
                    tape.write_text(json.dumps({"schema": 1, "seed": seed, "inputs": inputs}))
                    run = subprocess.run([DOTNET, 'run', '--project', str(PROJECT), '--',
                        '--root', str(game), '--config', 'reference/config.ini', '--p1', FIGHTER, '--p2', FIGHTER,
                        '--stage', 'stages/reference-flat.def', '--fight', 'reference/fight.def',
                        '--input', str(tape), '--output', str(out), '--details', str(detail)],
                        text=True, capture_output=True)
                    self.assertEqual(run.returncode, 0, run.stdout + run.stderr)
                    actual = json.loads(out.read_bytes())['frames']
                    self.assertEqual(baselines[name]['trace']['frames'], actual)
                    details = json.loads(detail.read_bytes())
                    orders = [[frame[slot]['run_order'] for slot in ('player1', 'player2')] for frame in details]
                    self.assertEqual(baselines[name]['order'], orders)

    def test_delaying_one_input_shows_the_first_input_and_battle_divergences_with_neighbors(self):
        with tempfile.TemporaryDirectory() as directory:
            temp = Path(directory)
            paths = {}
            for name in ('walk', 'walk-delayed'):
                out, details = temp / (name+'.json'), temp / (name+'-details.json')
                subprocess.run([DOTNET, 'run', '--project', str(PROJECT), '--', '--root', str(REF / 'fixture'),
                                '--config', 'reference/config.ini', '--p1', FIGHTER, '--p2', FIGHTER,
                                '--stage', 'stages/reference-flat.def', '--fight', 'reference/fight.def',
                                '--input', str(REF / 'cases' / (name+'.json')), '--output', str(out),
                                '--details', str(details)], capture_output=True, check=True)
                paths[name] = (out, details)
            run = subprocess.run([sys.executable, str(PROJECT/'first_difference.py'),
                                  str(REF/'evidence/walk.json'), str(paths['walk-delayed'][0]),
                                  '--require-tick-span', '4', '21',
                                  '--candidate-details', str(paths['walk-delayed'][1])],
                                 capture_output=True, text=True)
            self.assertEqual(run.returncode, 1, run.stderr)
            report = json.loads(run.stdout)
            self.assertEqual(report['first_input_difference']['frame'], 6)
            self.assertEqual(report['first_state_difference']['frame'], 6)
            self.assertEqual([f['frame'] for f in report['context']], [5, 6, 7])
            self.assertEqual(report['context'][1]['reference']['input'], [8, 0])
            p1 = report['context'][1]['candidate']['players'][0]
            self.assertEqual(p1['position'], [-60, 0, 0])
            self.assertEqual(p1['velocity']['x'], 0)
            self.assertNotIn('holdfwd', p1['commands'])
