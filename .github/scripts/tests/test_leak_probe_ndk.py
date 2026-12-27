"""The SDK preflight must find the same working compiler as the leak probe build."""

from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


PROBE = Path(__file__).resolve().parents[3] / "tools/android-leak-test/build_probes.py"
CLANG = "toolchains/llvm/prebuilt/linux-x86_64/bin/x86_64-linux-android23-clang"


@unittest.skipUnless(sys.platform == "linux", "The emulator job uses the Linux NDK")
class LeakProbeNdkTests(unittest.TestCase):
    def test_only_a_usable_compiler_suppresses_installation(self):
        with tempfile.TemporaryDirectory() as tmp:
            def check(**extra):
                return subprocess.run([sys.executable, "-B", PROBE, "--check-ndk"],
                                      env={"ANDROID_HOME": tmp, **extra}, check=False,
                                      capture_output=True, text=True)

            self.assertEqual(check().returncode, 1)
            compiler = Path(tmp) / "ndk/27.2.12479018" / CLANG
            compiler.parent.mkdir(parents=True)
            compiler.write_text("#!/bin/sh\nexit 0\n")
            self.assertEqual(check().returncode, 1)
            compiler.chmod(0o755)
            self.assertEqual(check().returncode, 0)
            self.assertEqual(check(ANDROID_NDK_HOME=tmp).stdout.strip(), str(compiler))
            # An unrelated file named like the compiler must not qualify.
            unrelated = Path(tmp) / Path(CLANG).name
            unrelated.touch()
            unrelated.chmod(0o755)

            override = Path(tmp) / "external" / CLANG
            override.parent.mkdir(parents=True)
            override.write_text("#!/bin/sh\nexit 1\n")
            override.chmod(0o755)
            self.assertEqual(check(ANDROID_NDK_ROOT=str(Path(tmp) / "external")).stdout.strip(), str(compiler))
            override.write_text("#!/no/such/interpreter\n")
            self.assertEqual(check(ANDROID_NDK_ROOT=str(Path(tmp) / "external")).stdout.strip(), str(compiler))
            override.unlink()
            override.symlink_to(compiler)
            self.assertEqual(check(ANDROID_NDK_ROOT=str(Path(tmp) / "external")).stdout.strip(), str(override))
            compiler.unlink()
            self.assertEqual(check(ANDROID_NDK_ROOT=str(Path(tmp) / "external")).returncode, 1)
