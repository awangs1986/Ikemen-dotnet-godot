"""Ordinary GetHitVar(animtype) against the pinned native sweep in three authored variants."""
import os
from pathlib import Path
import subprocess
import sys
import unittest

ROOT = Path(__file__).resolve().parents[3]
DOTNET = os.environ.get("DOTNET", "dotnet")


class FallingReactionTests(unittest.TestCase):
    def test_first_trip_and_air_or_fall_override_use_the_original_reaction(self):
        project = ROOT / "tools/MatchTrace"
        subprocess.run([DOTNET, "build", project, "--nologo"], check=True, capture_output=True)
        subprocess.run([sys.executable, ROOT / "tools/ikemen-reference/rounds/gethit_animation.py", "--dotnet", DOTNET,
                        "--assembly", project / "bin/Debug/net8.0/MatchTrace.dll"], check=True)
