"""Offline package approval and handoff. No real package manager or elevation."""
import hashlib
import importlib.machinery
import importlib.util
import os
from pathlib import Path
import stat
import subprocess
import sys
import tempfile
import types
import unittest
from unittest.mock import patch

SOURCE = Path(__file__).resolve().parents[1] / 'install-headless'
LOADER = importlib.machinery.SourceFileLoader('arch_installer', str(SOURCE))
gate = importlib.util.module_from_spec(importlib.util.spec_from_loader(LOADER.name, LOADER))
LOADER.exec_module(gate)
DATA = b'approved test archive\n'
PIN = hashlib.sha256(DATA).hexdigest()
METADATA = ('pkgname = vpnrouter-headless\narch = x86_64\npkgver = 0.1.0.r2-1\n'
            'provides = vpnrouter-headless-restricted=1\n')


class OfflineInstallTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.source = self.root / 'desktop.pkg'
        self.source.write_bytes(DATA)
        real_temp = tempfile.TemporaryDirectory

        def private(*, prefix, dir):
            self.assertEqual(dir, '/run')
            return real_temp(prefix=prefix, dir=self.root)

        self.enterContext(patch.object(gate.tempfile, 'TemporaryDirectory', side_effect=private))

    def submit(self):
        with self.source.open('rb') as src:
            gate.staged_install(src)

    def test_handoff_uses_the_same_protected_copy_and_cleans_up(self):
        def consume(archive):
            self.assertNotEqual(archive, self.source)
            self.assertEqual(stat.S_IMODE(archive.parent.stat().st_mode), 0o700)
            self.assertEqual(archive.read_bytes(), DATA)
            self.source.write_bytes(b'new desktop revision')
            self.assertEqual(archive.read_bytes(), DATA)
        with patch.object(gate, 'approved_digest', return_value=PIN), \
                patch.object(gate, 'install_approved', side_effect=consume) as install:
            self.submit()
            install.assert_called_once()
        self.assertEqual(list(self.root.iterdir()), [self.source])

    def test_incomplete_or_unapproved_input_never_reaches_pacman(self):
        for data, pins in [(b'', [PIN]), (DATA[:-1], [PIN]), (DATA, [PIN, '0' * 64])]:
            with self.subTest(size=len(data)), patch.object(gate, 'approved_digest', side_effect=pins), \
                    patch.object(gate, 'run') as run, self.assertRaises(gate.Refused):
                self.source.write_bytes(data)
                self.submit()
            run.assert_not_called()
            self.assertEqual(list(self.root.iterdir()), [self.source])

    def test_pacman_error_cleans_up(self):
        with patch.object(gate, 'approved_digest', return_value=PIN), \
                patch.object(gate, 'install_approved', side_effect=subprocess.CalledProcessError(1, 'fixture')), \
                self.assertRaises(subprocess.CalledProcessError):
            self.submit()
        self.assertEqual(list(self.root.iterdir()), [self.source])

    def test_untrusted_approval_is_rejected(self):
        pin = self.root / 'approval'
        pin.write_text(PIN + '\n')
        with patch.object(gate, 'APPROVAL', pin):
            pin.chmod(0o666)
            with self.assertRaises(gate.Refused):
                gate.approved_digest()
            pin.chmod(0o644)
            if os.geteuid() == 0:
                self.assertEqual(gate.approved_digest(), PIN)
            else:
                with self.assertRaises(gate.Refused):
                    gate.approved_digest()
            pin.write_text(PIN + '\nextra')
            with self.assertRaises(gate.Refused):
                gate.approved_digest()

    def test_only_the_restricted_arch_package_is_eligible(self):
        for text in (METADATA.split('provides')[0], METADATA.replace('x86_64', 'other'),
                     METADATA.replace('pkgname = vpnrouter-headless', 'pkgname = other')):
            with self.subTest(meta=text), patch.object(gate, 'run', return_value=types.SimpleNamespace(stdout=text)) as run:
                with self.assertRaises(gate.Refused):
                    gate.install_approved(self.source)
                self.assertEqual(run.call_count, 1)
        with patch.object(gate, 'run', return_value=types.SimpleNamespace(stdout=METADATA)):
            self.assertEqual(gate.package_metadata(self.source), ('0.1.0.r2-1', []))

    def test_downgrade_and_incomplete_post_install_are_not_success(self):
        def output(text):
            return subprocess.CompletedProcess([], 0, text)
        for comparison in ('-1', '1'):
            with self.subTest(comparison=comparison):
                replies = [output(METADATA), output('vpnrouter-headless 0.1.0.r1-1'), output(comparison),
                           output(''), output('vpnrouter-headless 0.1.0.r1-1')]
                with patch.object(gate, 'run', side_effect=replies) as run, self.assertRaises(gate.Refused):
                    gate.install_approved(self.source)
                self.assertEqual(run.call_count, 3 if comparison == '-1' else 5)

    def test_missing_dependencies_stop_the_offline_install(self):
        metadata = types.SimpleNamespace(stdout=METADATA + 'depend = acl\ndepend = python\n')
        with patch.object(gate, 'run', side_effect=[metadata, subprocess.CalledProcessError(127, 'fixture')]) as run:
            with self.assertRaises(subprocess.CalledProcessError):
                gate.install_approved(self.source)
        run.assert_called_with('/usr/bin/pacman', '-T', '--', 'acl', 'python')

    def test_success_requires_installed_version_and_completed_hook(self):
        def reply(text='', returncode=0):
            return subprocess.CompletedProcess([], returncode, text)
        for mode, group, caps, success in [(0o750, 10, True, True), (0o755, 10, True, False),
                                           (0o750, 0, True, False), (0o750, 10, False, False)]:
            with self.subTest(mode=mode, group=group, caps=caps):
                info = types.SimpleNamespace(st_mode=stat.S_IFREG | mode, st_uid=0, st_gid=group)
                replies = [reply(METADATA), reply(returncode=1), reply(),
                           reply('vpnrouter-headless 0.1.0.r2-1'),
                           reply(f'{gate.RUNTIME} cap_net_admin,cap_net_raw=ep\n' if caps else '')]
                with patch.object(gate, 'run', side_effect=replies) as run, \
                        patch.object(gate.grp, 'getgrnam', return_value=types.SimpleNamespace(gr_gid=10)), \
                        patch.object(Path, 'lstat', return_value=info):
                    if success:
                        gate.install_approved(self.source)
                    else:
                        with self.assertRaises(gate.Refused):
                            gate.install_approved(self.source)
                self.assertEqual(run.call_args_list[2].args, ('/usr/bin/pacman', '-U', '--noconfirm', self.source))

    def test_entrypoint_rejects_arguments_and_parallel_installs(self):
        lock = self.root / 'install.lock'
        with patch.object(gate, 'LOCK', lock), patch.object(os, 'geteuid', return_value=0), \
                patch.object(os, 'umask'), patch.object(gate, 'staged_install') as stage, \
                patch.object(sys, 'argv', ['install-headless', 'extra']), patch.object(sys, 'stderr'):
            self.assertEqual(gate.main(), 2)
            sys.argv.pop()
            with lock.open('w') as other:
                gate.fcntl.flock(other, gate.fcntl.LOCK_EX)
                self.assertEqual(gate.main(), 1)
                stage.assert_not_called()
            self.assertEqual(gate.main(), 0)
            stage.assert_called_once_with(sys.stdin.buffer)

    def test_subprocess_receives_only_fixed_environment_and_no_desktop_input(self):
        with patch.object(subprocess, 'run') as run:
            gate.run('/usr/bin/pacman', '-Q', gate.PACKAGE)
            opts = run.call_args.kwargs
            self.assertEqual(opts['env'], {'PATH': '/usr/bin', 'LC_ALL': 'C', 'HOME': '/root'})
            self.assertEqual(opts['cwd'], '/')
            self.assertEqual(opts['stdin'], subprocess.DEVNULL)
            self.assertEqual(opts['umask'], 0o022)
