"""Generate the CPU only Bgm.Open subset using all locked codecs, never a mixer or speaker."""
from pathlib import Path
import argparse
import sys


def write(source, gopath, target):
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    from cpu_open import render
    # Reuse the extractor's source/Go-dependency digest checks, Open prefix and ZIP seam.
    template = render(source, gopath)
    sound = (source / "src/sound.go").read_text().splitlines(keepends=True)
    xm = (source / "src/sound_xm.go").read_text()
    template = template.replace('    "os"', '    "os"\n    "strconv"')
    template = template.replace('    "github.com/gopxl/beep/v2/wav"', ''.join(sound[15:20]).rstrip())
    template = template[:template.index("type forbidden")] + "".join(sound[22:27] + sound[541:553]) + template[
        template.index("// Fixture-only"):]
    template = template[:template.index("func xmpDecode")] + template[template.index("type SwapSeeker"):]
    template = template[:template.index("func main()")] + r'''
func main() {
    if len(os.Args)!=2 { panic("SoundFont argument required, use empty string for empty config") }
    rate:=48000
    if raw:=os.Getenv("ORACLE_RATE");raw!="" {
        n,err:=strconv.Atoi(raw)
        if err!=nil || (n!=22050 && n!=44100 && n!=48000) { panic("invalid rate") }
        rate=n
    }
    raw,err:=os.ReadFile("paths.txt")
    if err!=nil {panic(err)}
    enc:=json.NewEncoder(os.Stdout)
    for _,muted:=range []bool{true,false} {
        sys.cmdFlags=make(map[string]bool)
        if muted {sys.cmdFlags["-nosound"]=true}
        sys.cfg.Sound.SoundFont=os.Args[1]
        sys.cfg.Sound.SampleRate=rate
        for _,path:=range strings.Fields(string(raw)) {
            b:=newBgm()
            b.Open("tone.wav",1,71,100,900,173,1,-1)
            if b.streamer==nil || b.streamer.Len()!=24000 {panic("invalid seed")}
            prev:=capture(b)
            b.Open(path,1,37,77,800,199,1,4)
            if err:=enc.Encode(map[string]any{"muted":muted,"path":path,"previous":prev,
                "actual":capture(b),"format":b.format});err!=nil { panic(err) }
            s:=b.streamer
            if sw,ok:=s.(*SwapSeeker);ok { s=sw.ss }
            if closer,ok:=s.(io.Closer);ok { _=closer.Close() }
        }
    }
}
'''
    target.mkdir(exist_ok=True)
    (target / "open.go").write_text(template)
    (target / "sound_xm.go").write_text(xm)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("source", "gopath", "target"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    write(args.source, args.gopath, args.target)
