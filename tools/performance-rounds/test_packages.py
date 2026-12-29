"""Transfer and resume using a disposable repository. No application or VM is started."""
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

from packages import collect, sha


class Packages(unittest.TestCase):
    def setUp(self):
        area = tempfile.TemporaryDirectory()
        self.addCleanup(area.cleanup)
        self.lab = Path(area.name)
        self.repo = self.lab/'VPNRouter'
        self.repo.mkdir()
        self.trial = self.lab/'results/router/example'
        self.trial.mkdir(parents=True)
        self.record = 'router/example/state.jsonl'
        self.name = 'router-0123456789abcdef'
        self.package = self.lab/'bin'/self.name
        self.package.parent.mkdir()
        self.package.mkdir()
        (self.lab/'vm').mkdir()
        (self.lab/'logs').mkdir()
        for name in ['VPNRouter.App', 'VPNRouter.sh', 'sing-box']:
            path = self.package/name
            path.write_text('file '+name)
            path.chmod(0o755)
        self.guest = self.lab/'vm/guest'
        self.guest.write_text('#!/bin/sh\ncd "$(dirname "$0")/.."\nexec sh -ec "$1"\n')
        self.guest.chmod(0o755)
        files = {f.name:sha(f) for f in self.package.iterdir()}
        files['runtime/sing-box'] = files['sing-box']
        manifest = self.lab/'logs'/(self.name+'.manifest.json')
        manifest.write_text(json.dumps(files))
        self.git('init', '-q')
        source = self.repo/'value'
        source.write_text('base\n')
        self.git('add', 'value')
        self.commit()
        base = self.git('rev-parse', 'HEAD')
        source.write_text('changed\n')
        change = self.trial/'idea.patch'
        change.write_text(self.git('diff')+'\n')
        self.git('add', 'value')
        self.commit()
        self.spec = dict(dest=self.name, profile='release', base=base,
                         changes=[dict(name='idea',patch=sha(change))])
        self.info = dict(tree=self.git('rev-parse', 'HEAD^{tree}'), commit=self.git('rev-parse', 'HEAD'),
                         binary='/home/bench/bin/'+self.name+'/VPNRouter.App', sha256=files['VPNRouter.App'],
                         manifest_sha256=sha(manifest))
        source.write_text('local edit\n')
        self.save()

    def git(self, *args):
        return subprocess.check_output(['git', *args], cwd=self.repo, text=True).strip()

    def commit(self):
        self.git('-c', 'user.name=Test', '-c', 'user.email=test@localhost',
                 '-c', 'commit.gpgsign=false', 'commit', '-qm', 'package fixture')

    def save(self):
        (self.lab/'logs'/(self.name+'.json')).write_text(json.dumps(self.info))
        events = [dict(type='config', project='router', b=self.spec),
                  dict(type='baseline', b=self.info), dict(type='experiment')]
        (self.lab/'results'/self.record).write_text(''.join(json.dumps(r)+'\n' for r in events))

    def export(self):
        return collect(self.lab, self.repo, self.record, 'b')

    def test_exact_package_and_second_call_without_guest(self):
        original = self.git('diff')
        directory = self.export()
        self.assertEqual(self.git('diff'), original)
        self.guest.unlink()
        self.assertEqual(directory, self.export())
        self.assertTrue(os.access(directory/'VPNRouter/VPNRouter.sh', os.X_OK))
        (directory/'VPNRouter/VPNRouter.App').write_bytes(b'damaged')
        with self.assertRaisesRegex(ValueError, 'differs'):
            self.export()

    def test_wrong_patch_or_profile_cannot_export(self):
        self.spec['profile']='screen'
        self.save()
        with self.assertRaisesRegex(ValueError, 'screening'):
            self.export()
        self.spec['profile']='release'
        self.save()
        (self.trial/'idea.patch').write_text('other edit')
        with self.assertRaisesRegex(ValueError, 'patch'):
            self.export()

    def test_bad_transfer_does_not_leave_an_apparently_complete_build(self):
        (self.package/'sing-box').write_text('different')
        with self.assertRaisesRegex(ValueError, 'sing-box'):
            self.export()
        self.assertFalse(any((self.lab/'packages').iterdir()))

    def test_no_finalist_accepts_only_the_pinned_base(self):
        commit = self.info['commit']
        def save(base,changes):
            rows = [dict(type='config',project='router',base=commit),
                    dict(type='base-release',a=dict(self.spec,base=base,changes=changes),build=self.info)]
            (self.lab/'results'/self.record).write_text(''.join(json.dumps(r)+'\n' for r in rows))
        for base, changes in [(commit,self.spec['changes']),(self.spec['base'],[])]:
            save(base,changes)
            with self.assertRaisesRegex(ValueError,'unmodified'):
                collect(self.lab,self.repo,self.record,'a')
        save(commit,[])
        with self.assertRaisesRegex(ValueError,'unmodified'):
            self.export()
        directory = collect(self.lab,self.repo,self.record,'a')
        self.assertEqual(json.loads((directory/'RECEIPT.json').read_text())['ref'],commit)

    def test_reconstruct_original_commit_if_no_improvement(self):
        self.spec['changes'] = []
        self.spec['base'] = self.info['commit']
        self.save()
        with patch('packages.extract', side_effect=KeyboardInterrupt),self.assertRaises(KeyboardInterrupt):
            self.export()
        self.assertFalse(any((self.lab/'packages').iterdir()))
        directory = self.export()
        metadata = json.loads((directory/'RECEIPT.json').read_text())
        self.assertEqual(metadata['ref'], self.spec['base'])
        self.assertEqual(metadata['source']['changes'], [])


if __name__=='__main__':
    unittest.main()
