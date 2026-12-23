#!/usr/bin/env python3
"""Run an independent M.U.G.E.N 1.0 character through the pinned Ikemen GO recorder."""

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from zipfile import ZipFile


ROOT = Path(__file__).resolve().parent
LOCK = json.loads((ROOT / 'sources.json').read_text(encoding='utf-8'))


def file_hash(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def copy_checked(data, expected, name, destination):
    if hashlib.sha256(data).hexdigest() != expected:
        raise ValueError(f"source SHA-256 mismatch: {name}")
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_bytes(data)


def replace_field(path, old, new):
    text = path.read_text(encoding='utf-8')
    if text.count(old) != 1:
        raise ValueError(f'{path.name}: expected one {old.strip()} entry')
    path.write_text(text.replace(old, new), encoding='utf-8', newline='\n')


def prepare_fixture(fixture, case, archive):
    host = fixture / 'reference'
    host.mkdir(parents=True)
    common = ROOT.parent / 'fixture' / 'reference'
    for name in ('config.ini', 'system.def', 'fight.def'):
        (host / name).write_text((common / name).read_text(encoding='utf-8'), encoding='utf-8', newline='\n')
    shutil.copyfile(ROOT / 'fixture/match.lua', host / 'match.lua')
    stages = fixture / 'stages'
    stages.mkdir()
    shutil.copyfile(ROOT / 'fixture/compatibility-flat.def', stages / 'compatibility-flat.def')
    if case.startswith('kfm-'):
        character = 'kfm/kfm.def'
        with ZipFile(archive) as source:
            for name, digest in LOCK['kfm']['files'].items():
                copy_checked(source.read(name), digest, name, fixture / name)
        fight = host / 'fight.def'
        fields = '[Files]\nfightfx.sff = data/fightfx.sff\nfightfx.air = data/fightfx.air\ncommon.snd = data/common.snd'
        replace_field(fight, '[Files]', fields)
    else:
        character = 'trainingdummy/trainingdummy.def'
        source = ROOT / 'third-party/FightersParadise'
        for name, digest in LOCK['trainingdummy']['files'].items():
            path = Path(name)
            if path.parent.name == 'trainingdummy':
                destination = fixture / 'chars/trainingdummy' / path.name
            elif path.name == 'common1.cns':
                destination = fixture / 'data' / path.name
            else:
                destination = fixture / 'FightersParadise-LICENSE'
            copy_checked((source / name).read_bytes(), digest, name, destination)
        config = host / 'config.ini'
        replace_field(config, 'States =\n', 'States = data/common1.cns\n')
    (host / 'character.lua').write_text(f'return "{character}"\n', encoding='utf-8', newline='\n')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('case', choices=sorted(path.stem for path in (ROOT / 'inputs').glob('*.json')))
    parser.add_argument('--archive', type=Path, help='official Ikemen GO archive containing Kung Fu Man')
    parser.add_argument('--build', required=True, type=Path, help='build from reference.py build')
    parser.add_argument('--output', required=True, type=Path)
    args = parser.parse_args()
    if args.case.startswith('kfm-'):
        release = LOCK['kfm']['archive']
        if args.archive is None or not args.archive.is_file() or file_hash(args.archive) != release['sha256']:
            parser.error(f"expected {release['name']} with SHA-256 {release['sha256']}")

    try:
        with tempfile.TemporaryDirectory(prefix='ikemen-character-') as temporary:
            fixture = Path(temporary)
            prepare_fixture(fixture, args.case, args.archive)
            command = [sys.executable, ROOT.parent / 'reference.py', 'record', '--build', args.build,
                       '--fixture', fixture, '--input', ROOT / 'inputs' / f'{args.case}.json', '--output', args.output]
            return subprocess.run(command).returncode
    except (OSError, ValueError, KeyError) as error:
        parser.exit(2, f'{parser.prog}: {error}\n')


if __name__ == '__main__':
    sys.exit(main())
