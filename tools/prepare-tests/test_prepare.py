"""Exercise the worker boundary in a disposable checkout, without the SDK."""
import os
from pathlib import Path
import signal
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import Mock, patch

import prepare
import restore_job


class PreparationTests(unittest.TestCase):
    def setUp(self):
        # Fixture processes must never deliver a real process-group signal.
        kill = patch.object(os, "killpg", create=True)
        self.kill_group = kill.start()
        self.addCleanup(kill.stop)
        config = patch.dict(os.environ, {"GIT_CONFIG_GLOBAL": os.devnull,
                                        "GIT_CONFIG_NOSYSTEM": "1", "GIT_CONFIG_COUNT": "0"})
        config.start()
        self.addCleanup(config.stop)
        os.environ.pop("GIT_CONFIG_PARAMETERS", None)
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        root = patch.object(prepare, "ROOT", self.root)
        root.start()
        self.addCleanup(root.stop)
        prepare.git("init", "-q")
        self.config = str(self.root / ".git" / "config")
        prepare.git("config", "--file", self.config, "core.hooksPath", "unused")
        prepare.git("-c", "core.hooksPath=unused", "-c", "user.name=Fixture",
                    "-c", "user.email=example@example.invalid", "-c", "commit.gpgsign=false",
                    "commit", "--allow-empty", "-qm", "checkpoint")
        self.sha = prepare.git("rev-parse", "HEAD")

    def test_wrong_commit_and_dirty_checkout_stop_before_restore(self):
        with self.assertRaises(SystemExit):
            prepare.check("0" * 40)
        prepare.git("config", "--file", self.config, "status.showUntrackedFiles", "no")
        (self.root / "Directory.Build.targets").touch()
        with self.assertRaises(SystemExit):
            prepare.check(self.sha)

    def test_one_owner_and_release_on_failure(self):
        with self.assertRaises(RuntimeError):
            with prepare.exclusive():
                with self.assertRaises(SystemExit):
                    with prepare.exclusive():
                        self.fail("second preparation admitted")
                raise RuntimeError("interruption")
        with prepare.exclusive():
            prepare.check(self.sha)

    def test_same_commit_after_a_branch_switch_is_not_the_original_checkout(self):
        initial = prepare.checkout_state()
        prepare.git("checkout", "-q", "-b", "temporary")
        prepare.git("checkout", "-q", "-")
        self.assertEqual(prepare.git("rev-parse", "HEAD"), self.sha)
        with self.assertRaises(SystemExit):
            prepare.check(self.sha, initial)

    def test_packages_only_and_isolated_outputs(self):
        with patch.object(prepare, "run_restore") as run:
            scratch = self.root / "artifacts"
            prepare.restore(prepare.TESTS, scratch)
            command = run.call_args.args[0]
            self.assertEqual(command[:3], ["dotnet", "restore", prepare.TESTS])
            self.assertIn("-p:ArtifactsPath=" + str(scratch), command)
            self.assertIn("--disable-build-servers", command)

    def test_git_cannot_be_redirected_to_another_checkout(self):
        for name in ("GIT_DIR", "GIT_INDEX_FILE", "GIT_WORK_TREE", "GIT_COMMON_DIR", "GIT_CONFIG"):
            with patch.dict(os.environ, {name: str(self.root / "wrong")}), \
                    patch.object(subprocess, "check_output") as run, self.assertRaises(SystemExit):
                prepare.git("init")
            run.assert_not_called()
        nested = self.root / "nested"
        nested.mkdir()
        with patch.object(prepare, "ROOT", nested), self.assertRaises(SystemExit):
            with prepare.exclusive():
                self.fail("admitted parent repository")

    def test_sdk_error_never_cancels_an_exited_process(self):
        with patch.object(subprocess, "Popen") as start, \
                patch.object(os, "kill", side_effect=AssertionError("Unexpected signal")):
            proc = start.return_value.__enter__.return_value
            proc.wait.return_value = 25
            with self.assertRaises(SystemExit) as failed:
                prepare.run_restore(["fixture"])
            self.assertEqual(failed.exception.code, 25)
            proc.kill.assert_not_called()
            proc.terminate.assert_not_called()
        self.kill_group.assert_not_called()

    @unittest.skipIf(os.name == "nt", "POSIX sessions only")
    def test_cancellation_requires_the_helpers_own_session_and_group(self):
        for pid, group, session in [(value, value, value) for value in
                                    (Mock(), 1, 0, -1, True, None, "1234")] + [
                                        (1234, 1234, 9876), (1234, 9876, 1234)]:
            with patch.object(os, "read", return_value=b""), patch.object(os, "_exit") as done, \
                    patch.object(os, "getpid", return_value=pid), \
                    patch.object(os, "getpgrp", return_value=group), \
                    patch.object(os, "getsid", return_value=session):
                restore_job.watch_controller()
                done.assert_called_once_with(130)
                self.kill_group.assert_not_called()

    @unittest.skipIf(os.name == "nt", "POSIX sessions only")
    def test_session_is_required_before_spawning_anything(self):
        with patch.object(restore_job.stat, "S_ISFIFO", return_value=True), \
                patch.object(os, "setsid", side_effect=PermissionError), \
                patch.object(restore_job.threading, "Thread") as watch, \
                patch.object(subprocess, "call") as child:
            with self.assertRaises(PermissionError):
                restore_job.main()
            watch.assert_not_called()
            child.assert_not_called()

    def test_post_restore_revision_and_cleanup(self):
        dirs = []

        def change(_, destination):
            dirs.append(destination.parent)
            prepare.git("-c", "user.name=Fixture", "-c", "user.email=example@example.invalid",
                        "-c", "core.hooksPath=unused", "-c", "commit.gpgsign=false",
                        "commit", "--allow-empty", "-qm", "replacement")

        check_output = subprocess.check_output

        def execute(args, **options):
            return "10.0.404" if args[0] == "dotnet" else check_output(args, **options)

        with patch("sys.argv", ["prepare", "--sha", self.sha]), \
                patch.object(prepare, "restore", change), \
                patch.object(subprocess, "check_output", execute), self.assertRaises(SystemExit):
            prepare.main()
        self.assertEqual(len(dirs), 1)
        self.assertFalse(dirs[0].exists())

    @unittest.skipIf(os.name == "nt", "POSIX sessions only")
    def test_pipe_eof_stops_the_private_restore_group(self):
        with patch.object(os, "read", return_value=b""), patch.object(os, "_exit"), \
                patch.object(os, "getpid", return_value=1234), \
                patch.object(os, "getpgrp", return_value=1234), \
                patch.object(os, "getsid", return_value=1234):
            restore_job.watch_controller()
            self.kill_group.assert_called_once_with(1234, signal.SIGKILL)

    @unittest.skipIf(os.name == "nt", "POSIX sessions only")
    def test_sandbox_checks_only_its_own_group(self):
        with patch.object(sys, "platform", "darwin"), patch.object(os, "getpid", return_value=42), \
                patch.object(os, "getpgrp", return_value=42), patch.object(restore_job.ctypes, "CDLL") as load:
            query = load.return_value.proc_listpgrppids
            for count, first, expected in ((1, 42, True), (2, 42, False), (1, 9, False), (-1, 0, False)):
                def listing(group, buffer, size):
                    self.assertEqual(group, 42)
                    self.assertEqual(size, 8)
                    buffer[0] = first
                    return count

                query.side_effect = listing
                self.assertEqual(restore_job.group_is_empty(), expected)
            self.kill_group.assert_not_called()

    @unittest.skipIf(os.name == "nt", "POSIX sessions only")
    def test_sdk_exit_requires_an_empty_group(self):
        with patch.object(sys, "platform", "linux"), patch.object(os, "getpid", return_value=42), \
                patch.object(os, "getpgrp", return_value=42), \
                patch.object(subprocess, "check_output") as inspect:
            inspect.return_value = "42 42\n80 80\n"
            self.assertTrue(restore_job.group_is_empty())
            self.assertTrue(inspect.call_args.kwargs["start_new_session"])
            inspect.return_value += "99 42\n"
            self.assertFalse(restore_job.group_is_empty())
            inspect.return_value = ""
            self.assertFalse(restore_job.group_is_empty())
        for code in (0, 29):
            with patch.object(os, "setsid"), patch.object(restore_job.stat, "S_ISFIFO", return_value=True), \
                    patch.object(restore_job.threading, "Thread"), patch.object(subprocess, "call", return_value=code), \
                    patch.object(restore_job, "group_is_empty", return_value=False), \
                    patch.object(restore_job, "stop_job", side_effect=SystemExit(130)), self.assertRaises(SystemExit):
                restore_job.main()

    @unittest.skipIf(os.name == "nt", "POSIX sessions only")
    def test_signal_refusal_still_exits_the_helper(self):
        self.kill_group.side_effect = PermissionError
        with patch.object(os, "getpid", return_value=42), patch.object(os, "getpgrp", return_value=42), \
                patch.object(os, "getsid", return_value=42), patch.object(os, "_exit") as done, \
                self.assertRaises(PermissionError):
            restore_job.stop_job()
        done.assert_called_once_with(130)

    def test_cancel_during_spawn_closes_the_control_pipe_before_waiting(self):
        with patch.object(prepare, "cancelled", False), patch.object(subprocess, "Popen") as start:
            proc = Mock()
            start.return_value.__enter__.side_effect = lambda: (prepare.interrupted(), proc)[1]
            with self.assertRaises(SystemExit):
                prepare.run_restore(["fixture"])
            self.assertIs(start.call_args.kwargs["stdin"], subprocess.PIPE)
            start.return_value.__exit__.assert_called_once()
            proc.wait.assert_not_called()
            self.kill_group.assert_not_called()

    @unittest.skipUnless(os.name == "nt", "Windows job objects only")
    def test_windows_launcher_exit_releases_its_descendants(self):
        # Only the disposable launcher joins the job. The child exits on
        # its own after five seconds even if the job was not configured.
        launcher = """
from pathlib import Path
import subprocess, sys, time
from restore_job import bind_process_tree
bind_process_tree()
sentinel = Path(sys.argv[1])
child = "import pathlib,sys,time; print('ready',flush=True); pathlib.Path(sys.argv[1]).touch(); time.sleep(5); print('survived')"
proc = subprocess.Popen([sys.executable, '-c', child, str(sentinel)], stdout=sys.stdout)
while not sentinel.exists():
    if proc.poll() is not None:
        raise SystemExit('Child exited during startup')
    time.sleep(0.01)
"""
        result = subprocess.check_output(
            [sys.executable, "-B", "-c", launcher, str(self.root / "ready")],
            cwd=Path(__file__).parent, text=True, timeout=20,
        )
        self.assertEqual(result.splitlines(), ["ready"])


if __name__ == "__main__":
    unittest.main()
