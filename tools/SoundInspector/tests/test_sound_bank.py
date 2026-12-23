"""An imported sound can be auditioned without a running match."""
import hashlib
import json
import os
from pathlib import Path
import struct
import subprocess
import tempfile
import unittest
import uuid
import wave

ROOT = Path(__file__).resolve().parents[3]
BANK = ROOT / "tools/ikemen-reference/independent/third-party/FightersParadise/assets/trainingdummy/trainingdummy.snd"


class SoundBankTest(unittest.TestCase):
    def test_extract_the_original_training_dummy_tone(self):
        with tempfile.TemporaryDirectory() as directory:
            target = Path(directory) / "tone.wav"
            result = self.extract(BANK, "0", "0", target)
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            entry = json.loads(result.stdout)
            self.assertEqual((0, 0, 8000, 800, 1, 8), tuple(entry[k] for k in
                             ("group", "number", "sampleRate", "samples", "channels", "bitsPerSample")))
            with wave.open(str(target)) as sound:
                self.assertEqual((1, 1, 8000, 800), sound.getparams()[:4])
            original = json.loads((ROOT / "tools/ikemen-reference/sound/original.json").read_bytes())
            self.assertEqual(original["cases"]["original"]["wave_sha256"], hashlib.sha256(target.read_bytes()).hexdigest())

    def test_extract_extensible_pcm_with_the_original_wav_and_samples(self):
        samples = bytes.fromhex("010000ffff7f000080000000") * 12
        guid = uuid.UUID("00000001-0000-0010-8000-00aa00389b71")
        with tempfile.TemporaryDirectory() as directory:
            bank, target = (Path(directory) / name for name in ("extensible.snd", "extensible.wav"))
            fmt = struct.pack("<HHIIHHHHI16s", 0xFFFE, 1, 44100, 132300, 3, 24, 22, 24, 4, guid.bytes_le)
            body = (b"WAVEfmt " + struct.pack("<I", len(fmt)) + fmt
                    + b"data" + struct.pack("<I", len(samples)) + samples
                    + b"fact" + struct.pack("<II", 4, len(samples) // 3))
            source = b"RIFF" + struct.pack("<I", len(body)) + body
            header = b"ElecbyteSnd\0" + struct.pack("<IIIIiii", 0, 1, 24, 0, len(source), 100, 2)
            bank.write_bytes(header + source)
            result = self.extract(bank, "100", "2", target)
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            self.assertEqual({"group": 100, "number": 2, "sampleRate": 44100, "samples": len(samples) // 3,
                              "channels": 1, "bitsPerSample": 24}, json.loads(result.stdout))
            self.assertEqual(source, target.read_bytes())
            unsupported = uuid.UUID("00000003-0000-0010-8000-00aa00389b71").bytes_le
            bank.write_bytes(header + source.replace(guid.bytes_le, unsupported, 1))
            rejected = self.extract(bank, "100", "2", target)
            self.assertEqual(1, rejected.returncode)
            self.assertIn("Expected a PCM WAVE format chunk", rejected.stderr)

    @staticmethod
    def extract(bank, group, number, target):
        return subprocess.run([os.environ.get("DOTNET", "dotnet"), "run", "--project", str(ROOT / "tools/SoundInspector"),
                               "--", str(bank), group, number, str(target)], capture_output=True, text=True)
