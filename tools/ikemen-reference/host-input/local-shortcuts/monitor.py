from pathlib import Path
import hashlib,json,os,subprocess,sys,time,resource,signal
def sha(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()
def publish(f,data):
    tmp=f.with_name(f.name+".part")
    with tmp.open("xb") as stream:
        stream.write((json.dumps(data,indent=2,sort_keys=True)+"\n").encode())
        stream.flush();os.fsync(stream.fileno())
    os.replace(tmp,f)
    fd=os.open(f.parent,os.O_RDONLY|os.O_DIRECTORY)
    try:
        os.fsync(fd)
    finally:
        os.close(fd)
def readable(p):
    try:
        with p.open() as file:return file.read(4096).strip()
    except OSError:return "unknown"
def membership(pid):
    return readable(Path("/proc")/str(pid)/"cgroup")
def counts(lines):
    # Linux cgroup v2. No guessing if a host or restricted mount isn't visible.
    d={k:"unknown" for k in ("memory.max","memory.current","memory.events","oom_kill")}
    root=Path("/sys/fs/cgroup")
    groups=[s[3:] for s in lines.splitlines() if s.startswith("0::/")]
    if len(groups)!=1:return d
    name=groups[0].lstrip("/")
    if ".." in Path(name).parts:return d
    here=root/name
    if not here.resolve().is_relative_to(root):return d
    for f in ("memory.max","memory.current","memory.events"):
        d[f]=readable(here/f)
    for s in d["memory.events"].splitlines():
        if s.startswith("oom_kill ") and s[9:].isnumeric():d["oom_kill"]=int(s[9:])
    return d
def invoke(out,dir,cmd,limit=135):
    start=time.monotonic()
    parent=membership(os.getpid())
    original=counts(parent)
    proc=subprocess.Popen(list(map(str,cmd)),cwd=dir,stdin=subprocess.DEVNULL)
    group=membership(proc.pid)
    before=counts(group)
    publish(out/"started.json",{"command":list(map(str,cmd)),"pid":proc.pid,"deadline_s":limit,
        "parent_cgroup":parent,"parent_before":original,"child_cgroup":group,"child_before":before})
    timed=False
    try:
        status=proc.wait(timeout=limit)
    except subprocess.TimeoutExpired:
        timed=True
        proc.terminate()
        try:status=proc.wait(timeout=3)
        except subprocess.TimeoutExpired:
            proc.kill();status=proc.wait()
    result={"raw_exit":status,"timeout":timed,"elapsed_s":round(time.monotonic()-start,3),
            "child_group_after":counts(group),"max_rss_kib":resource.getrusage(resource.RUSAGE_CHILDREN).ru_maxrss,
            "scope":"read-only cgroup v2 counters, if shared not attributable; rss is per process"}
    publish(out/"done.json",result)
    if status!=0 or timed:sys.exit(124 if timed else status)
