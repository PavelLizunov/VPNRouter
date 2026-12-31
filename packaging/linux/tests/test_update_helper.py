import os
from pathlib import Path
import subprocess
import tempfile
import unittest


HELPER = Path(__file__).resolve().parents[1] / "vpnrouter-update-helper"


class UpdateHelperTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory(dir="/tmp")
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.install = self.root / "vpnrouter"
        self.source = self.root / "source"
        self.capabilities = self.root / "capabilities"
        self.env = dict(os.environ, VPNROUTER_TEST_CAPABILITIES=str(self.capabilities),
                        VPNROUTER_TEST_DESTINATION=str(self.install))
        tools = self.root / "tools"
        tools.mkdir()
        # Use the fixture owner in place of root. Real file types and modes
        # are checked, and the capability tool writes only to the fixture.
        self.stub(tools, "stat", """#!/bin/sh
case "$4" in
    /|/tmp) printf '0:755\n' ;;
    *) mode=$(/usr/bin/stat -c %a -- "$4") || exit 1
       uid=0
       if [ "$4" = "$VPNROUTER_TEST_NONROOT" ]; then uid=1000; fi
       printf '%s:%s\n' "$uid" "$mode" ;;
esac
""")
        self.stub(tools, "setcap", """#!/bin/sh
printf '%s\n' "$*" >> "$VPNROUTER_TEST_CAPABILITIES"
if [ "$3" = "$VPNROUTER_TEST_DESTINATION/sing-box" ]; then exit "${VPNROUTER_TEST_FINAL:-0}"; fi
if [ "$1" = "-v" ]; then exit "${VPNROUTER_TEST_VERIFY:-0}"; fi
""")
        self.stub(tools, "dpkg-query", """#!/bin/sh
exit "${VPNROUTER_TEST_DPKG:-1}"
""")
        self.helper = self.root / "helper"
        self.helper.write_text(HELPER.read_text()
            .replace("/opt/vpnrouter", str(self.install))
            .replace("PATH=/usr/sbin:", f"PATH={tools}:/usr/sbin:")
            .replace("/usr/bin/dpkg-query", str(tools / "dpkg-query"))
            .replace("-uid 0", f"-uid {os.getuid()}"))
        self.make_tree(self.install, "old", 0o755, 0o644)
        self.make_tree(self.source, "new", 0o700, 0o600)

    @staticmethod
    def stub(directory, name, script):
        path = directory / name
        path.write_text(script)
        path.chmod(0o755)

    @staticmethod
    def make_tree(root, contents, directory_mode, file_mode):
        nested = root / "deps"
        nested.mkdir(parents=True)
        for name in ("VPNRouter.App", "sing-box", "deps/tool"):
            (root / name).write_text(contents)
            (root / name).chmod(directory_mode)
        (nested / "library.dll").write_text(contents)
        (nested / "library.dll").chmod(file_mode)
        root.chmod(directory_mode)
        nested.chmod(directory_mode)

    def apply(self, *args, source=None, install=None):
        result = subprocess.run(
            ["/bin/bash", self.helper, source or self.source, install or self.install, *args],
            capture_output=True, text=True, env=self.env, umask=0o077, timeout=10)
        self.assertFalse(list(self.root.glob(".vpnrouter-update.*")))
        return result

    def test_private_payload_modes_are_normalized(self):
        for name in ("VPNRouter.App", "sing-box"):
            (self.source / name).chmod(0o600)
        result = self.apply()
        self.assertEqual(0, result.returncode, result.stderr)
        for name in ("VPNRouter.App", "sing-box"):
            self.assertEqual(0o755, (self.install / name).stat().st_mode & 0o777)
        nested = self.install / "deps"
        self.assertEqual("new", (nested / "library.dll").read_text())
        self.assertEqual(0o755, nested.stat().st_mode & 0o777)
        self.assertEqual(0o644, (nested / "library.dll").stat().st_mode & 0o777)
        self.assertEqual(0o755, (nested / "tool").stat().st_mode & 0o777)
        applied, verified, final = self.capabilities.read_text().splitlines()
        self.assertEqual("-v " + applied, verified)
        self.assertEqual(f"-v cap_net_admin,cap_net_bind_service=+eip {self.install}/sing-box", final)

    def test_requires_trusted_ancestors_and_installation(self):
        for directory in (self.root, self.install):
            with self.subTest(directory=directory):
                self.env["VPNROUTER_TEST_NONROOT"] = str(directory)
                self.assertEqual(3, self.apply().returncode)
        del self.env["VPNROUTER_TEST_NONROOT"]
        self.root.chmod(0o770)
        self.assertEqual(3, self.apply().returncode)
        self.assertFalse(self.capabilities.exists())

    def test_rejects_redirected_or_unapproved_directories(self):
        link = self.root / "link"
        link.symlink_to(self.source)
        self.assertEqual(4, self.apply(source=link).returncode)
        self.assertEqual(3, self.apply(install=link).returncode)
        old = self.root / "previous"
        self.install.rename(old)
        self.install.symlink_to(old)
        self.assertEqual(3, self.apply().returncode)
        self.assertEqual("old", (old / "VPNRouter.App").read_text())
        self.assertFalse(self.capabilities.exists())

    def test_owned_signal_uses_previous_host_and_aborts_on_error(self):
        signal = self.root / "signal"
        self.env["VPNROUTER_TEST_SIGNAL"] = str(signal)
        self.stub(self.install, "VPNRouter.App", """#!/bin/sh
printf '%s\\n' "$@" > "$VPNROUTER_TEST_SIGNAL"
exit "${VPNROUTER_TEST_STOP:-0}"
""")
        args = ["--owned-signal-v1", "111", "222", str(self.install / "sing-box")]
        self.env["VPNROUTER_TEST_STOP"] = "1"
        self.assertEqual(6, self.apply(*args).returncode)
        self.assertEqual(["--vpnrouter-internal-signal-owned-v1", *args[1:], "9"],
                         signal.read_text().splitlines())
        self.assertEqual("old", (self.install / "sing-box").read_text())
        del self.env["VPNROUTER_TEST_STOP"]
        (self.install / "local.txt").write_text("preserved")
        result = self.apply(*args)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual("new", (self.install / "VPNRouter.App").read_text())
        self.assertEqual("preserved", (self.install / "local.txt").read_text())

    def test_rejects_unsupported_entries_before_copy(self):
        for tree, code in ((self.source, 5), (self.install, 3)):
            with self.subTest(tree=tree):
                entry = tree / "deps" / "link"
                entry.symlink_to("library.dll")
                self.addCleanup(entry.unlink, missing_ok=True)
                result = self.apply()
                self.assertEqual(code, result.returncode, result.stderr)
                self.assertEqual("old", (self.install / "deps" / "library.dll").read_text())
                self.assertFalse(self.capabilities.exists())
                entry.unlink()

    def test_rejects_fifo_before_copy(self):
        os.mkfifo(self.source / "deps" / "unexpected")
        result = self.apply()
        self.assertEqual(5, result.returncode, result.stderr)
        self.assertEqual("old", (self.install / "deps" / "library.dll").read_text())
        self.assertFalse(self.capabilities.exists())

    def test_rejects_unreadable_existing_file_before_copy(self):
        stale = self.install / "deps" / "old-library.dll"
        stale.write_text("old")
        stale.chmod(0o600)
        result = self.apply()
        self.assertEqual(3, result.returncode, result.stderr)
        self.assertIn("unreadable installation tree", result.stderr)
        self.assertEqual("old", (self.install / "deps" / "library.dll").read_text())
        self.assertFalse(self.capabilities.exists())

    def test_refuses_package_or_unknown_owner_before_staging(self):
        for status in ("0", "2"):
            with self.subTest(status=status):
                self.env["VPNROUTER_TEST_DPKG"] = status
                self.assertEqual(7, self.apply().returncode)
                self.assertEqual("old", (self.install / "VPNRouter.App").read_text())
                self.assertFalse(self.capabilities.exists())

    def test_capability_verification_failure_never_reports_success(self):
        self.env["VPNROUTER_TEST_VERIFY"] = "1"
        self.assertEqual(8, self.apply().returncode)
        self.assertEqual(2, len(self.capabilities.read_text().splitlines()))
        self.assertEqual("old", (self.install / "sing-box").read_text())

    def test_final_verification_failure_restores_previous_tree(self):
        inode = self.install.stat().st_ino
        self.env["VPNROUTER_TEST_FINAL"] = "1"
        self.assertEqual(8, self.apply().returncode)
        self.assertEqual(3, len(self.capabilities.read_text().splitlines()))
        self.assertEqual(inode, self.install.stat().st_ino)
        self.assertEqual("old", (self.install / "sing-box").read_text())
        self.assertEqual("old", (self.install / "deps/library.dll").read_text())
        del self.env["VPNROUTER_TEST_FINAL"]
        self.assertEqual(0, self.apply().returncode)
        self.assertEqual("new", (self.install / "sing-box").read_text())

    def test_rejects_missing_core_and_shared_or_privileged_files(self):
        runtime = self.source / "sing-box"
        runtime.unlink()
        self.assertEqual(5, self.apply().returncode)
        runtime.hardlink_to(self.source / "VPNRouter.App")
        self.assertEqual(5, self.apply().returncode)
        runtime.unlink()
        runtime.write_text("new")
        runtime.chmod(0o4755)
        self.assertEqual(5, self.apply().returncode)
        self.assertEqual("old", (self.install / "sing-box").read_text())
        self.assertFalse(self.capabilities.exists())
