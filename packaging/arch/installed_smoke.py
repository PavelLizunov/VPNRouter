#!/usr/bin/env python3
"""CI-only installed package acceptance in an isolated Arch network namespace."""

import argparse
import base64
import grp
import json
import os
from pathlib import Path
import pwd
import select
import stat
import subprocess
import tempfile
import time

ROOT = Path('/usr/lib/vpnrouter-headless')
RUNTIME = ROOT / 'runtime/sing-box'
STRICT_HELPER = Path('/usr/lib/vpnrouter/super-strict')


class Backend:
    def __init__(self, data_dir=None):
        command = ['runuser', '-u', 'builder', '--', str(ROOT / 'VPNRouter.Headless'), '--stdio']
        if data_dir is not None:
            command.extend(['--data-dir', data_dir])
        self.process = subprocess.Popen(
            command,
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=None, bufsize=0,
            env={key: value for key, value in os.environ.items()
                 if not key.startswith('DOTNET_ROOT')},
        )
        self.pending = b''
        self.sequence = 0

    def send(self, method, params=None):
        self.sequence += 1
        identity = f'ci-{self.sequence}'
        self.process.stdin.write((json.dumps({'v': 1, 'id': identity, 'method': method,
                                              'params': params or {}}) + '\n').encode())
        return identity

    def response(self, identity, timeout=90):
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            if b'\n' not in self.pending:
                ready, _, _ = select.select([self.process.stdout], [], [], min(1, deadline - time.monotonic()))
                if not ready:
                    continue
                chunk = os.read(self.process.stdout.fileno(), 65536)
                assert chunk, f'Backend exited: {self.process.poll()}'
                self.pending += chunk
                continue
            line, self.pending = self.pending.split(b'\n', 1)
            frame = json.loads(line)
            if frame.get('id') == identity:
                assert 'error' not in frame, frame
                return frame['result']
        raise TimeoutError(identity)

    def call(self, method, params=None):
        return self.response(self.send(method, params))

    def close(self):
        self.process.stdin.close()
        try:
            assert self.process.wait(timeout=20) == 0
        except subprocess.TimeoutExpired:
            self.process.kill()
            self.process.wait()
            raise


def snapshot(expected, reason=None, *, strict_supported=True):
    backend = Backend()
    try:
        result = backend.call('snapshot')
        print(json.dumps(result), flush=True)
        assert result['capabilities'] == {
            'connect': expected, 'disconnect': False, 'killSwitch': False, 'dnsLockdown': False,
            'serverAutoSelect': True, 'serverAutoConnect': False,
            'superStrict': strict_supported,
        }, result
        assert result['superStrictMode'] is False and result['superStrictState'] == 'off', result
        if reason:
            assert reason in result['unavailableReason'], result
            assert result['unavailableReasonCode'] == ('runtime-capabilities' if reason == 'lacks CAP_NET_ADMIN' else 'runtime-untrusted'), result
        return result
    finally:
        backend.close()


def verify_dnstt_import(backend):
    # A fresh test-only key exercises the installed parser without contacting a resolver.
    with tempfile.TemporaryDirectory() as directory:
        key = Path(directory) / 'fixture'
        subprocess.run(['ssh-keygen', '-q', '-t', 'ed25519', '-N', '', '-f', str(key)], check=True)
        profile = {
            'id': 'arch-fixture', 'resolver': '8.8.8.8', 'port': 53,
            'domain': 'dnstt.example.test', 'noise_key': 'a' * 64,
            'ssh_host_key': ' '.join(key.with_suffix('.pub').read_text().split()[:2]),
            'ssh_private_key': key.read_text(),
        }
        encoded = base64.urlsafe_b64encode(json.dumps(profile).encode()).decode().rstrip('=')
        revision = backend.call('snapshot')['revision']
        backend.call('servers.import', {'revision': revision, 'text': 'dnstt://' + encoded + '#Arch-DNSTT'})
    rows = backend.call('servers.list')['items']
    assert len(rows) == 1
    assert (rows[0]['name'], rows[0]['protocol']) == ('Arch-DNSTT', 'dnstt')
    print('Installed backend imported and listed a DNSTT profile', flush=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--source-sha', required=True)
    parser.add_argument('--offline', action='store_true', help='Check installed protocol and policy without starting TUN')
    args = parser.parse_args()
    manifest = json.loads((ROOT / 'manifest.json').read_text())
    assert manifest['source_commit'] == args.source_sha
    runtime_info = RUNTIME.lstat()
    assert stat.S_ISREG(runtime_info.st_mode) and stat.S_IMODE(runtime_info.st_mode) == 0o750
    assert runtime_info.st_uid == 0 and runtime_info.st_gid == grp.getgrnam('wheel').gr_gid
    assert not os.path.islink('/usr/lib/vpnrouter/install-headless')
    assert os.access('/usr/lib/vpnrouter/install-headless', os.X_OK)
    current = snapshot(True)
    assert current['unavailableReasonCode'] is None
    # The firewall grant is independent of the ordinary TUN runtime.
    saved_helper = STRICT_HELPER.with_name('super-strict.saved')
    assert not saved_helper.exists()
    STRICT_HELPER.rename(saved_helper)
    try:
        snapshot(True, strict_supported=False)
    finally:
        saved_helper.rename(STRICT_HELPER)
    backend = Backend()
    try:
        apps = backend.call('apps.list')
        assert isinstance(apps['runningApps'], list) and len(apps['runningApps']) <= 200
        assert all(set(app) == {'name', 'displayName', 'icon', 'desktopId', 'hasWindow'}
                   for app in apps['runningApps'])
        assert any(item['status'] == 'info' for item in backend.call('diagnostics.check')['items'])
    finally:
        backend.close()
    with tempfile.TemporaryDirectory(prefix='arch-dnstt-import-') as data_dir:
        builder = pwd.getpwnam('builder')
        os.chown(data_dir, builder.pw_uid, builder.pw_gid)
        backend = Backend(data_dir)
        try:
            verify_dnstt_import(backend)
        finally:
            backend.close()

    # Exercise the real policy through the normal-user installed backend.
    subprocess.run(['setcap', '-r', str(RUNTIME)], check=True)
    try:
        result = snapshot(False, 'lacks CAP_NET_ADMIN')
        assert 'Reinstall the trusted vpnrouter-headless package' in result['unavailableReason'], result
    finally:
        subprocess.run(['setcap', 'cap_net_admin,cap_net_raw+ep', str(RUNTIME)], check=True)
    for target in (RUNTIME, RUNTIME.parent):
        original = target.stat().st_mode & 0o7777
        target.chmod(original | 0o020)
        try:
            snapshot(False, 'untrusted')
        finally:
            target.chmod(original)
    os.chown(RUNTIME, 1000, 1000)
    try:
        snapshot(False, 'untrusted')
    finally:
        os.chown(RUNTIME, 0, runtime_info.st_gid)
        subprocess.run(['setcap', 'cap_net_admin,cap_net_raw+ep', str(RUNTIME)], check=True)
    saved = RUNTIME.with_name('sing-box.saved')
    RUNTIME.rename(saved)
    RUNTIME.symlink_to(saved)
    try:
        snapshot(False, 'untrusted')
    finally:
        RUNTIME.unlink()
        saved.rename(RUNTIME)

    # NET_ADMIN alone must suffice; BIND_SERVICE and NET_RAW are not required.
    subprocess.run(['setcap', 'cap_net_admin+ep', str(RUNTIME)], check=True)
    snapshot(True)
    if args.offline:
        subprocess.run(['setcap', 'cap_net_admin,cap_net_raw+ep', str(RUNTIME)], check=True)
        print('Installed offline protocol and runtime-policy checks passed; no TUN started', flush=True)
        return
    backend = Backend()
    try:
        current = backend.call('snapshot')
        config = {
            'log': {'level': 'info'},
            'inbounds': [{'type': 'tun', 'tag': 'tun-in', 'interface_name': 'vpnrouter-ci',
                          'address': ['172.30.20.1/30'], 'auto_route': False, 'stack': 'system'}],
            'outbounds': [{'type': 'direct', 'tag': 'direct'},
                          {'type': 'socks', 'tag': 'proxy', 'server': '127.0.0.1', 'server_port': 10808}],
        }
        imported = backend.call('custom.import', {'revision': current['revision'], 'name': 'ci-tun',
                                                   'text': json.dumps(config)})
        identity = backend.send('connect', {'revision': imported['revision']})
        connected = backend.response(identity)
        assert connected['state'] == 'connected', connected
        assert Path('/sys/class/net/vpnrouter-ci').exists(), 'Backend did not create the real TUN'
        print('Normal-user backend created vpnrouter-ci TUN with CAP_NET_ADMIN only', flush=True)
        backend.call('disconnect')
        deadline = time.monotonic() + 10
        while Path('/sys/class/net/vpnrouter-ci').exists() and time.monotonic() < deadline:
            time.sleep(0.1)
        assert not Path('/sys/class/net/vpnrouter-ci').exists(), 'Disconnect left the TUN alive'
        print('Normal-user backend disconnected and removed TUN', flush=True)
    finally:
        backend.close()
        subprocess.run(['setcap', 'cap_net_admin,cap_net_raw+ep', str(RUNTIME)], check=True)


if __name__ == '__main__':
    main()
