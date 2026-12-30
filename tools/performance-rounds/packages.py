"""Export an already measured release to the local PC; never install or publish it."""
import hashlib
import io
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tarfile
import tempfile


HERE = Path(__file__).resolve().parent


def sha(path):
    with path.open('rb') as reader:
        return hashlib.file_digest(reader, 'sha256').hexdigest()


def require(condition, message):
    if not condition:
        raise ValueError(message)


def sources(repo, folder, spec, info, tmp):
    """Reconstruct the exact measured tree using the saved patches and a private index."""
    env = dict(os.environ, GIT_INDEX_FILE=str(tmp/'index'), GIT_OBJECT_DIRECTORY=str(tmp/'objects'))
    (tmp/'objects').mkdir()
    env['GIT_ALTERNATE_OBJECT_DIRECTORIES'] = subprocess.check_output(
        ['git', 'rev-parse', '--path-format=absolute', '--git-path', 'objects'], cwd=repo, text=True).strip()

    def git(*args):
        return subprocess.check_output(['git', *args], cwd=repo, env=env, text=True).strip()

    git('read-tree', spec['base'])
    if not spec['changes']:
        require(info['commit']==spec['base'], 'wrong release commit')
    for item in spec['changes']:
        patch = folder/(item['name']+'.patch')
        require(patch.parent==folder and sha(patch)==item['patch'], 'wrong saved patch')
        git('apply', '--cached', '--whitespace=error', str(patch))
    require(info['tree']==git('write-tree'), 'release source does not match the recorded changes')


def extract(archive, dest):
    dest.mkdir()
    subprocess.run(['tar', '--no-same-owner', '-C', dest, '-xf', archive], check=True)
    roots = list(dest.iterdir())
    require(len(roots)==1 and roots[0].is_dir() and not roots[0].is_symlink(), 'invalid package root')
    return roots[0]


def verify(folder, manifest):
    for rel, digest in manifest.items():
        if rel.startswith(('model/', 'runtime/')):
            continue
        path = folder/rel
        require(path.resolve().is_relative_to(folder) and path.is_file() and sha(path)==digest,
                'file differs from the measured version: '+rel)


def verify_demo(folder):
    subprocess.run(['timeout', '-k', '10s', '75s', sys.executable, '-B',
                    HERE/'demo_check.py', folder], check=True)


def demo_scripts():
    stream = io.BytesIO()
    with tarfile.open(fileobj=stream, mode='w') as archive:
        for path in ('try-vpnctl', 'measure.py', 'vpnctl.py'):
            archive.add(HERE/path, arcname=path if path=='try-vpnctl' else 'demo/'+path)
    return stream.getvalue()


def export_linux(app, name):
    # Create the archive in the same private guest that built the binaries.
    # Only the three read-only demo scripts arrive on its standard input.
    if app=='router':
        return (f"tar --sort=name --owner=0 --group=0 -C bin "
                f"--transform='s,^{name},VPNRouter,' -czf - {name}", None)
    require(app=='vpnctl', 'unknown project')
    return (f"""set -eu
test "$(hostname)" = perf-lab
test -f /run/first-action-lab
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
cp -a bin/{name} "$tmp/vpnctl"
test ! -e "$tmp/vpnctl/demo"
test ! -e "$tmp/vpnctl/try-vpnctl"
tar -C "$tmp/vpnctl" -xf -
cp -a bin/{name}.migrations "$tmp/vpnctl/demo/schema"
tar --sort=name --owner=0 --group=0 -C "$tmp" -czf - vpnctl""", demo_scripts())


def collect(lab, repo, record, side):
    """Called under the host lock. A retry can only reuse a fully verified result."""
    events = [json.loads(line) for line in (lab/'results'/record).read_text().splitlines()]
    settings = events[0]
    app = settings['project']
    if events[-1]['type']=='base-release':
        spec = events[-1]['a']
        require(side=='a' and not spec['changes'] and spec['base']==settings['base'],
                'only the unmodified series base can be exported without a finalist')
        info = events[-1]['build']
    else:
        require(events[-1]['type']=='experiment', 'unfinished or screening trial')
        spec = settings[side]
        info = next(row[side] for row in reversed(events) if row['type']=='baseline')
    require(spec['profile']=='release', 'unfinished or screening trial')
    name = spec['dest']
    require(re.fullmatch(app+'-[0-9a-f]{16}', name), 'unexpected package name')
    version = info['commit']
    require(re.fullmatch('[a-f0-9]{40}', version), 'expected a full SHA')
    require(info==json.loads((lab/'logs'/(name+'.json')).read_text()), 'build receipt mismatch')
    file = lab/'logs'/(name+'.manifest.json')
    require(sha(file)==info['manifest_sha256'], 'manifest mismatch')
    manifest = json.loads(file.read_text())
    root = Path('/home/bench/bin')/name
    binary = Path(info['binary']).relative_to(root)
    require(manifest[str(binary)]==info['sha256'], 'binary mismatch')
    packname = repo.name+'-'+version[:12]
    out = lab/'packages'
    out.mkdir(exist_ok=True)
    destination = out/packname
    trial = (lab/'results'/record).parent

    def guest(command, path, data=None):
        with path.open('xb') as stream:
            subprocess.run([lab/'vm/guest', command], input=data, stdout=stream, check=True)

    with tempfile.TemporaryDirectory(dir=out, prefix='.stage-'+app+'-') as td:
        tmp = Path(td)
        sources(repo, trial, spec, info, tmp)
        if destination.exists():
            saved = json.loads((destination/'RECEIPT.json').read_text())
            require(saved['build']==info, 'existing package has different contents')
            verify(destination/saved['directory'], manifest)
            for entry, details in saved['archives'].items():
                require(sha(destination/entry)==details['sha256'], 'archive mismatch')
            if app=='suflyor':
                verify(destination/'gigaam-v3', model_files(manifest))
            return destination
        deliver = tmp/'package'
        deliver.mkdir()
        files = []
        if app=='suflyor':
            archive = deliver/(packname+'-omarchy-linux-x86_64.tar.zst')
            guest(f'cd archives/omarchy/{name} && test "$(ls -1 *.tar.zst|wc -l)" = 1 && cat -- *.tar.zst',
                  archive)
            folder = extract(archive, tmp/'extracted')
            build = (folder/'BUILD.txt').read_text().splitlines()
            require('commit='+version in build and 'tree='+info['tree'] in build
                    and os.access(folder/'install.sh', os.X_OK), 'wrong Omarchy build')
            weights = deliver/'gigaam-v3-int8.tar.zst'
            guest("tar --zstd -C models --transform='s,^gigaam/,gigaam-v3/,' -cf - "
                  'gigaam/model.int8.onnx gigaam/vocab.txt', weights)
            model = extract(weights, tmp/'model')
            require(model.name=='gigaam-v3', 'wrong speech model')
            verify(model, model_files(manifest))
            shutil.move(model, deliver/model.name)
            files.append(weights)
        else:
            archive = deliver/(packname+'-linux-x86_64.tar.gz')
            command, data = export_linux(app, name)
            guest(command, archive, data)
            folder = extract(archive, tmp/'extracted')
            require(folder.name==repo.name, 'wrong application directory')
            verify(folder, manifest)
            if app=='router':
                require(sha(folder/'sing-box')==manifest['runtime/sing-box'], 'wrong VPN core')
                executables = ['VPNRouter.sh', 'VPNRouter.App', 'sing-box']
            elif app=='vpnctl':
                executables = ['vpnctld', 'vpnctl', 'node-artifacts/sing-box',
                               'node-artifacts/singbox-stats-helper', 'serverscamp-replacement-probe.py']
                require(any((folder/'demo/schema').glob('*.sql')), 'missing demo database schema')
                for script in ('try-vpnctl', 'demo/measure.py', 'demo/vpnctl.py'):
                    require(sha(folder/script)==sha(HERE/Path(script).name), 'wrong demo script')
            require(all(os.access(folder/n, os.X_OK) for n in executables), 'missing executable')
            if app=='vpnctl':
                verify_demo(folder)
        verify(folder, manifest)
        shutil.move(folder, deliver/folder.name)
        files.insert(0, archive)
        receipt = dict(build=info, ref=version, package=name, directory=folder.name, source=spec,
                       experiment=str(record), archives={
                           f.name:dict(sha256=sha(f), bytes=f.stat().st_size) for f in files})
        (deliver/'RECEIPT.json').write_text(json.dumps(receipt, ensure_ascii=False, indent=2)+'\n')
        (deliver/'SHA256SUMS').write_text(''.join(f"{meta['sha256']}  {f}\n"
                                                 for f,meta in receipt['archives'].items()))
        subprocess.run(['sha256sum', '-c', 'SHA256SUMS'], cwd=deliver, check=True)
        deliver.rename(destination)
        return destination


def model_files(manifest):
    return {f:manifest['model/'+f] for f in ('model.int8.onnx', 'vocab.txt')}
