"""Prepare an opt-in provenance observer on an isolated Ikemen v1.0.0 source copy."""
import hashlib
import sys
from pathlib import Path

src = Path(sys.argv[1]).resolve(strict=True)
compiler = src / 'compiler.go'
observer = src / 'dot_state_origins.go'
pinned = '02a2bd42b0c003344f66c1fc1c86e181bfbeee1e8ee141bfe38e7211192e3bb4'
if hashlib.sha256(compiler.read_bytes()).hexdigest() != pinned or observer.exists():
    raise SystemExit('Refusing a modified or already instrumented compiler.')
text = compiler.read_text()
def replace(old, new, n=1):
    global text
    if text.count(old) != n:
        raise SystemExit('Unrecognized compiler insertion site; no change made.')
    text = text.replace(old, new)
replace('isZss := HasExtension(filename, ".zss")','dotRequestedOrigin := filename\n\tisZss := HasExtension(filename, ".zss")')
replace('return c.stateCompileZSS(states, filename, filetext, constants)',
        'err = c.stateCompileZSS(states, filename, filetext, constants)\n\t\tdotStateFile(c.playerNo, "zss", dotRequestedOrigin, filename, err)\n\t\treturn err')
replace('return c.stateCompileCNS(states, filename, filetext, negoverride, constants)',
        'err = c.stateCompileCNS(states, filename, filetext, negoverride, constants)\n\tdotStateFile(c.playerNo, "cns", dotRequestedOrigin, filename, err)\n\treturn err')
replace('states[c.stateNo] = *sbc', 'dotStateApply(c.playerNo, filename, c.stateNo, states)\n\t\t\tstates[c.stateNo] = *sbc', 2)
replace('if len(cmd) > 0 {\n\t\tif err := LoadFile(&cmd,',
        'if len(cmd) > 0 {\n\t\tdotRequestedCmd := cmd\n\t\tif err := LoadFile(&cmd,')
replace('str, err = LoadText(filename)\n\t\t\tif err != nil {',
        'str, err = LoadText(filename)\n\t\t\tdotStateFile(pn, "character-cmd", dotRequestedCmd, filename, err)\n\t\t\tif err != nil {')
replace('for _, v := range sys.cfg.Common.Cmd[key] {\n\t\t\tif err := LoadFile(&v,',
        'for _, v := range sys.cfg.Common.Cmd[key] {\n\t\t\trequested := v\n\t\t\tif err := LoadFile(&v,')
replace('txt, err := LoadText(filename)\n\t\t\t\tif err != nil {',
        'txt, err := LoadText(filename)\n\t\t\t\tdotStateFile(pn, "common-cmd", requested, filename, err)\n\t\t\t\tif err != nil {')
compiler.write_text(text)
observer.write_bytes((Path(__file__).parent / 'dot_state_origins.go').read_bytes())
