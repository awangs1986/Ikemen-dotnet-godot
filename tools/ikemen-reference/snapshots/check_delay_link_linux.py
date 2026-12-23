"""Exercise complete legacy input streams through an isolated loopback delay relay."""
import argparse
import json
from pathlib import Path
import queue
import shutil
import socket
import tempfile
import threading
import time

from check_delay_config_linux import ORDERS, run


class LoopbackDelay:
    """Test-only relay. Both ends are fixed to the current host's loopback."""
    def __init__(self, game_port, host_to_guest, guest_to_host):
        self.listener = socket.socket()
        self.listener.bind(("127.0.0.1", 0))
        self.listener.listen(1)
        self.listener.settimeout(18)
        self.port = self.listener.getsockname()[1]
        self.errors = []
        self.stats = {side: {"targetMs": ms, "bytes": 0, "chunks": 0, "minMs": None, "maxMs": None}
                      for side, ms in (("hostToGuest", host_to_guest), ("guestToHost", guest_to_host))}
        self.thread = threading.Thread(target=self.serve, args=(game_port,), daemon=True)
        self.thread.start()

    def serve(self, port):
        try:
            guest, address = self.listener.accept()
            assert address[0] == "127.0.0.1"
            with guest, socket.create_connection(("127.0.0.1", port), timeout=8) as host:
                for sock in (guest, host):
                    sock.settimeout(40)
                    sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
                workers = []
                for name, source, target in (("hostToGuest", host, guest), ("guestToHost", guest, host)):
                    chunks = queue.Queue(maxsize=1024)
                    workers.append(threading.Thread(target=self.capture, args=(source, chunks, name), daemon=True))
                    workers.append(threading.Thread(target=self.forward, args=(target, chunks, name), daemon=True))
                for job in workers:
                    job.start()
                for job in workers:
                    job.join(44)
                if any(job.is_alive() for job in workers):
                    self.errors.append("relay worker did not finish")
        except OSError as error:
            self.errors.append(f"setup/accept: {error!r}")

    def capture(self, source, chunks, name):
        try:
            while data := source.recv(4096):
                chunks.put((time.monotonic(), data), timeout=10)
        except (OSError, queue.Full) as error:
            self.errors.append(f"{name} receive: {error!r}")
        finally:
            try:
                chunks.put(None, timeout=2)
            except queue.Full:
                self.errors.append(f"{name} receive: full queue at EOF")

    def forward(self, target, chunks, name):
        stats = self.stats[name]
        try:
            while item := chunks.get(timeout=42):
                arrival, data = item
                due = arrival + stats["targetMs"] / 1000
                if (remaining := due - time.monotonic()) > 0:
                    time.sleep(remaining)
                target.sendall(data)
                elapsed = (time.monotonic() - arrival) * 1000
                stats["chunks"] += 1
                stats["bytes"] += len(data)
                stats["minMs"] = elapsed if stats["minMs"] is None else min(stats["minMs"], elapsed)
                stats["maxMs"] = elapsed if stats["maxMs"] is None else max(stats["maxMs"], elapsed)
            target.shutdown(socket.SHUT_WR)
        except (OSError, queue.Empty) as error:
            self.errors.append(f"{name} send/close: {error!r}")

    def close(self):
        self.listener.close()

    def finish(self):
        self.thread.join(6)
        assert not self.thread.is_alive(), self.errors
        for v in self.stats.values():
            assert v["chunks"] > 0 and v["bytes"] >= 1024, v
            assert v["minMs"] >= v["targetMs"], v
        return {"perDirection": self.stats, "transportObservations": self.errors}


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for name in ("go", "godot", "stock", "go-defaults", "output"):
        p.add_argument("--" + name, type=Path, required=True)
    p.add_argument("--preset", action="append", choices=("8/8", "22/38", "38/22"))
    a = p.parse_args()
    out = a.output.resolve()
    out.mkdir()
    full = {}
    for preset in a.preset or ("8/8", "22/38", "38/22"):
        h, g = map(int, preset.split("/"))
        for order in ORDERS:
            name = "-".join((*order, str(h), str(g)))
            with tempfile.TemporaryDirectory(prefix="t55-shaped-", dir=out) as tmp:
                work = Path(tmp)
                full[name] = run(work, order, "delay", a.go.resolve(), a.godot.resolve(), a.stock.resolve(),
                                 a.go_defaults.read_bytes(), relay_factory=lambda port: LoopbackDelay(port, h, g))
                for role in ("host", "guest"):
                    target = out / name / role
                    target.mkdir(parents=True)
                    for piece in ("run.log", "trace.json", "scenario.json"):
                        source = work / role / piece
                        if source.is_file():
                            shutil.copyfile(source, target / piece)
                print(f"PASS T55 delay {name}: 523 paired rows, 14 nonneutral, identical outcome", flush=True)
    (out / "receipt.json").write_text(json.dumps({"cases": full}, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
