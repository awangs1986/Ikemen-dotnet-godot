"""Drive the native fight with authored Powerbar art and known changes in actual power."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

from check_arcade_flow import SAMPLE
from check_screenpack_text import bitmap_archive
from check_selection_graphics import archive, solid


def power_states(timeline, *, hide_right=False):
    body = ['[Statedef -2]', 'if RoundState = 2 && RoundNo = 1 {', '    Var(55) := Var(55) + 1;']
    for tick, left, right in timeline:
        body += [f'    if Var(55) = {tick} {{',
                 f'        PowerSet {{ value: ifelse(TeamSide = 1, {left}, {right}) }}',
                 f'        PrintToConsole {{ text: "power-check stage={tick} side=%d value=%d max=%d"; '
                 'params: TeamSide, Power, PowerMax }', '    }']
    if hide_right:
        body += [f'    if TeamSide = 2 && Var(55) >= {timeline[-1][0]} {{',
                 '        AssertSpecial { flag: NoPowerbarDisplay }', '    }']
    return '\n'.join([*body, '}', ''])


def prepare_power_bars(game):
    subprocess.run([sys.executable, str(SAMPLE / 'prepare_duel.py'), str(game)], check=True, timeout=30)
    fighter = game / 'chars/hit-confirm'
    source = (fighter / 'robot.def').read_text().replace('[Files]\n', '[Files]\nst5 = power.zss\n')
    (fighter / 'robot.def').write_text(source)
    (fighter / 'power-right.def').write_text(source.replace('cns = body.cns', 'cns = power-right.cns'))
    (fighter / 'power-right.cns').write_text((fighter / 'body.cns').read_text().replace('power = 3000', 'power = 3500'))
    (fighter / 'power.zss').write_text(power_states([(8,500,750),(22,1000,1750),(38,1750,'PowerMax'),(54,'PowerMax',0)],
                                                     hide_right=True))
    reference = game / 'reference'
    fight = reference / 'fight.def'
    section = '[Powerbar]\n'
    for side, x, start, offset in [(1,64,-39,-39),(2,255,39,0)]:
        key = f'p{side}.'
        fields = {'pos': f'{x},66', 'range.x': f'0,{start}', 'levelbars': 1 if side == 1 else 0,
                  'counter.font': '4,0,1,255,255,255', 'counter.offset': '-8,20' if side == 1 else '-4,20',
                  'counterMax.font': '4,0,1,60,230,120', 'counterMax.text': 'M',
                  'counterMax.offset': '-8,20' if side == 1 else '-4,20'}
        for key_name, index in [('bg0',0),('front',1),('front1000',2),('frontMax',3)]:
            fields[key_name + '.spr'] = f'6100,{index}'
            fields[key_name + '.offset'] = f'{offset},0'
        section += ''.join(f'{key}{name} = {value}\n' for name,value in fields.items())
    fight.write_text(fight.read_text().replace('spr =\n', 'sff = authored-power.sff\nfont4 = power-counter.def\n', 1)
                     .replace('[Powerbar]\n', section, 1))
    (reference / 'authored-power.sff').write_bytes(archive([
        solid(6100, index, 40, 6, color) for index, color in enumerate([
            (30,50,70), (220,30,80), (45,145,230), (245,220,80),
        ])
    ]))
    (reference / 'power-counter.def').write_text('[Def]\ntype = bitmap\nsize = 5,6\nspacing = 1,0\nfile = power-counter.sff\n')
    (reference / 'power-counter.sff').write_bytes(bitmap_archive({
        '0': ['#####','#...#','#...#','#...#','#...#','#####'],
        '1': ['..#..','..#..','..#..','..#..','..#..','..#..'],
        'M': ['#####','##.##','#.#.#','#.#.#','#...#','#...#'],
    }))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--godot', default=os.getenv('GODOT_MONO', 'godot'))
    parser.add_argument('--evidence', type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix='fight-power-') as temporary:
        game = Path(temporary)
        prepare_power_bars(game)
        result = subprocess.run([args.godot, '--path', str(SAMPLE), '--fixed-fps', '60', '--audio-driver', 'Dummy',
            'res://tests/FightHudCheck.tscn', '--', '--ikemen-root', str(game), '-width', '320', '-height', '240',
            '-p1', 'hit-confirm/robot.def', '-p2', 'hit-confirm/power-right.def', '-s', 'stages/robot-duel.def',
            '-time', '2', '-rounds', '1', '-draws', '0', '--check-power-bars'], capture_output=True, text=True, timeout=40)
        print(result.stdout, end='')
        print(result.stderr, end='')
        if args.evidence:
            args.evidence.mkdir(parents=True, exist_ok=True)
            for file in game.glob('*.png'):
                shutil.copy2(file, args.evidence / file.name)
        result.check_returncode()
        assert 'PASS both authored Powerbars' in result.stdout


if __name__ == '__main__':
    main()
