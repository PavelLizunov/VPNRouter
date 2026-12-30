"""Checks for the measurement decisions only. No synthetic result counts as a trial."""
import json
import argparse
import contextlib
import io
from pathlib import Path
import runpy
import subprocess
import tempfile
import unittest
from unittest.mock import patch

from choose import (adds_value, blocked, blocked_group, bundles, choose, combination_reason,
                    compatible, complementary_reads, prune)
from compare import compare, interval
from report import Report, verdict_text
from vpnctl import check_flows, check_scores

study = runpy.run_path(str(Path(__file__).with_name('rounds')))


def decision(changes, *, risk=0, talk=0):
    def records(delta, memory):
        rows = []
        for mode in ['cold','repeat']:
            row = dict(start=mode, ready_ms=30, total_ms=100+delta+talk,
                       cpu_ms=20, rss_kib=100+memory, action_ms=70+delta+talk)
            if talk:
                row['wait_ms']=100+delta
            rows.append(row)
        return rows
    return compare([dict(index=i, scenario='small', a=records(0,0), b=records(d,risk))
                    for i,d in enumerate(changes)], ['small'], [100,100])


class GuestLifetime(unittest.TestCase):
    def setUp(self):
        lab=tempfile.TemporaryDirectory()
        self.addCleanup(lab.cleanup)
        root=Path(lab.name)
        vm=root/'vm'
        vm.mkdir()
        self.marker=root/'.started-guest'
        self.boot=vm/'boot'
        self.stopped=vm/'stopped'
        self.session=study['stand_session']
        scripts={
            'guest': """test -s boot || exit 255
[ "$1" = true ] || { printf 'Linux\\n2\\nCPU\\nMem\\n.NET\\nRust\\n'; cat boot; }""",
            'start': 'test ! -s boot && echo new > boot',
            'stop': """test ! -e fail || exit 75
test "$1" = "$(cat boot)"
echo "$1" >>stopped
rm boot"""}
        for name,body in scripts.items():
            path=vm/name
            path.write_text('#!/bin/sh\nset -eu\ncd "$(dirname "$0")"\n'+body+'\n')
            path.chmod(0o700)
        settings=patch.dict(study['ensure_guest'].__globals__,DATA=root,LAB=root,GUEST=vm/'guest',
                            heavy=lambda name:contextlib.nullcontext())
        settings.start()
        self.addCleanup(settings.stop)
        sleep=patch('time.sleep')
        sleep.start()
        self.addCleanup(sleep.stop)

    def test_auto_start_and_stop_once_on_aborted_search(self):
        with self.assertRaises(KeyboardInterrupt),self.session() as machine:
            self.assertEqual(self.marker.read_text().strip(),machine[-1])
            raise KeyboardInterrupt
        self.assertEqual(self.stopped.read_text(),'new\n')
        self.assertFalse(self.marker.exists())
        self.assertFalse(self.boot.exists())

    def test_leave_manual_guest_and_new_boot_alone(self):
        self.boot.write_text('other\n')
        with self.session():
            pass
        self.marker.write_text('old\n')
        with self.session():
            pass
        self.assertFalse(self.stopped.exists())
        self.assertEqual(self.boot.read_text(),'other\n')

    def test_resume_own_guest_after_hard_stop(self):
        self.boot.write_text('previous\n')
        self.marker.write_text('previous\n')
        with self.session():
            pass
        self.assertEqual(self.stopped.read_text(),'previous\n')
        self.assertFalse(self.marker.exists())

    def test_failed_shutdown_keeps_ownership_and_the_original_error(self):
        failure=self.boot.with_name('fail')
        failure.touch()
        with self.assertRaisesRegex(RuntimeError,'не подтверждена'),self.session():
            pass
        self.assertEqual(self.marker.read_text(),'new\n')
        errors=io.StringIO()
        with contextlib.redirect_stderr(errors),self.assertRaises(KeyboardInterrupt),self.session():
            raise KeyboardInterrupt
        self.assertIn('не подтверждена',errors.getvalue())
        failure.unlink()
        with self.session():
            pass
        self.assertEqual(self.stopped.read_text(),'new\n')
        self.assertFalse(self.marker.exists())


class Decisions(unittest.TestCase):
    def test_later_sqlite_commit_is_separate_from_first_complete_html(self):
        self.assertNotEqual(study['contract']('vpnctl',study['MAIN']['vpnctl']),
                            study['contract']('vpnctl',study['COUNTERS']))
        self.assertFalse(set(study['COUNTERS']).intersection(study['HOLDOUT']['vpnctl']))
        self.assertTrue(blocked(dict(name='later'),[dict(type='experiment',name='later',
            stage='counters',against='base',decision='loss',asi='work moved after response')]))

    def test_new_counters_reject_equal_totals_for_the_wrong_users(self):
        import sqlite3
        from vpnctl import telemetry
        from vpnctl_counters import expected, snapshot, verify
        with tempfile.TemporaryDirectory() as tmp, contextlib.closing(sqlite3.connect(':memory:')) as db:
            home=Path(tmp)
            telemetry(home,'small',keys=None)
            ids=['lab-000','lab-001','lab-002']
            cold=expected(home,ids,4,False)
            state=expected(home,ids,4,True)
            self.assertEqual((cold[0],state[0]),(1500,1511))
            self.assertEqual(cold[1],(3,12,3072,12288,6,9,0,0))
            self.assertEqual(state[1],(3,12,3582,13416,6,30,510,1128))
            db.executescript('''
                CREATE TABLE vpn_server_counter_baselines(server_id,upload_total,download_total,uptime_seconds);
                CREATE TABLE vpn_user_counter_baselines(server_id,user_id,upload_total,download_total);
                CREATE TABLE vpn_user_sessions(server_id,user_id,conn_count_peak);
                CREATE TABLE vpn_connection_stats(server_id,user_id,upload_bytes,download_bytes,active_connections);
            ''')
            db.executemany('INSERT INTO vpn_server_counter_baselines VALUES(?,?,?,?)',state[2])
            db.executemany('INSERT INTO vpn_user_counter_baselines VALUES(?,?,?,?)',state[3])
            db.executemany('INSERT INTO vpn_user_sessions VALUES(?,?,?)',state[4])
            with self.assertRaisesRegex(ValueError, 'incomplete'):
                verify(db,state)
            db.executemany('INSERT INTO vpn_connection_stats VALUES(?,?,?,?,?)',state[5].elements())
            verify(db,state)
            db.execute("UPDATE vpn_user_counter_baselines SET user_id=CASE user_id "
                       "WHEN 'guest-0000' THEN 'guest-0001' WHEN 'guest-0001' THEN 'guest-0000' ELSE user_id END")
            self.assertEqual(snapshot(db,1511),state[1])
            with self.assertRaisesRegex(ValueError, 'incorrect attribution'):
                verify(db,state)

    def test_permuted_connections_cannot_pass_even_with_the_right_total(self):
        def row(i, n):
            cell = f'<b>{n}</b>' if n else '<span>waiting</span>'
            return (f'<tr><td><a class="ed-grid__id" href="/admin/servers/lab-{i:03d}">x</a>'
                    f'</td><td>{cell}</td><td class="num">0</td></tr>').encode()
        ids = ['lab-000','lab-001']
        check_flows(row(0,1)+row(1,0), ids, 1, [1])
        check_flows(row(1,2)+row(0,1), ids, 2, [3])
        for bad in (row(0,2)+row(1,1), row(0,1)*2, row(1,2)+row(0,0)):
            with self.assertRaises(ValueError):
                check_flows(bad, ids, 2, [3])

    def test_identical_rankings_or_shifted_servers_cannot_pass(self):
        def row(key, day, week, delay):
            return (f'<tr data-quality-server="lab-{key:03d}"><td><strong>{day}/100</strong></td>'
                    f'<td>{week}/100</td><td>{delay} ms</td><td>100/100</td></tr>').encode()
        expected = ['lab-000','lab-001','lab-002']
        a, b, c = row(0,100,95,20), row(1,99,94,120), row(2,98,93,140)
        check_scores(c+b+a,expected)
        for incomplete in (a+b, a+c+c, a+c+row(1,99,99,120), a+b+row(2,98,93,20)):
            with self.assertRaises(ValueError):
                check_scores(incomplete,expected)

    def test_paired_outcomes(self):
        self.assertIn('порога',verdict_text(decision([-1]*6)))
        self.assertEqual(verdict_text(decision([-1,1]*3)),'шум')
        self.assertIsNone(interval([-1]*4))
        self.assertEqual(decision([-10]*6)['decision'], 'signal')
        self.assertEqual(decision([10]*6)['decision'], 'loss')
        self.assertEqual(decision([10,-8,0,0,-7,2])['decision'], 'noise')
        self.assertEqual(decision([-10]*6,risk=20)['decision'], 'tradeoff')
        self.assertEqual(decision([-5]*6,talk=3000)['decision'], 'signal')
        self.assertEqual(decision([-5]*6,talk=3000)['metrics']['wait_ms']['pct'], -5)

    def test_report_has_full_size_and_action_for_each_pair_group(self):
        with tempfile.TemporaryDirectory() as tmp:
            report=Report(Path(tmp)/'session.jsonl','suflyor','abcdef01')
            trial=dict(decision([-20]*6,talk=1700),commit='abcd',pairs=6)
            trial.update(installed_bytes=[3*2**20,4*2**20])
            report.add('single','speed','base',trial,'Почему')
            text=report.path.read_text()
            self.assertIn('3.00 → 4.00 МиБ',text)
            self.assertIn('После готовности',text)
            self.assertEqual(text.count('1770.0 → 1750.0'),2)
            self.assertIn('Решение — ускорение',text)
            self.assertIn('первый запуск',text)
            self.assertIn('повторный запуск',text)
            self.assertEqual(report.describe('legacy'),'старые настройки')
            panel = Report(Path(tmp)/'panel.jsonl','vpnctl','abcde')
            self.assertEqual(panel.describe('legacy'),'прежняя база, 12 серверов')
            self.assertEqual(panel.describe('large/repeat/reload_ms'),
                             '80 серверов · повторный запуск · обновление')

    def test_network_confirmation_is_never_counted_as_a_faster_request(self):
        def result(delay, gain):
            def starts(extra, earlier):
                return [dict(start=s,ready_ms=400,action_ms=600+extra,total_ms=1000+extra,
                             settled_ms=2200-earlier) for s in ('cold','repeat')]
            return compare([dict(scenario='desktop',index=i,a=starts(0,0),b=starts(delay,gain))
                            for i in range(6)],['desktop'],[123,123])
        same=result(0,900)
        self.assertEqual(same['decision'],'noise')
        self.assertTrue(adds_value(same))
        self.assertFalse(adds_value(result(0,120)))
        self.assertFalse(adds_value(result(60,900)))

    def test_readiness_cannot_displace_latency_to_the_first_press(self):
        def side(fast):
            return [dict(start=start,ready_ms=200 if fast else 300,
                         total_ms=700 if fast else 800,action_ms=500,
                         press_to_pcm_ms=85 if fast and start=='cold' else 30)
                    for start in ('cold','repeat')]
        result=compare([dict(scenario='ptt',index=i,a=side(False),b=side(True))
                        for i in range(6)],['ptt'],[1,1])
        self.assertEqual(result['decision'],'tradeoff')
        self.assertIn('ptt/cold/press_to_pcm_ms',result['risks'])

    def test_long_starts_are_retained_and_recurring_stalls_block_selection(self):
        single=decision([-20]*11+[200])
        self.assertEqual(single['decision'],'signal')
        self.assertEqual(single['tails'][0]['indices'],[11])
        self.assertEqual(single['groups']['small/cold']['total_ms']['b']['maximum'],300)
        two=decision([-20]*10+[200,200])
        self.assertEqual(two['decision'],'tradeoff')
        self.assertIn('small/repeat/tail',two['risks'])
        with self.assertRaises(ValueError):
            compare([dict(index=0,scenario='small')]*2,['small'],[0,0])

    def test_idle_uses_the_duration_of_each_observation(self):
        def result(extra):
            def starts(cost):
                return [dict(start=mode,ready_ms=200,action_ms=500,total_ms=700,
                             pre_idle_ms=20000,pre_idle_cpu_ms=20+cost,
                             idle_ms=600,idle_cpu_ms=5+cost) for mode in ('cold','repeat')]
            pairs=[dict(scenario='late',index=i,a=starts(0),b=starts(extra)) for i in range(5)]
            return compare(pairs,['late'],[1,1])['risks']
        self.assertEqual(result(12),[])
        self.assertEqual(result(32),['pre_idle_cpu_ms'])

    def test_survivors_alternatives_and_history(self):
        a,b,c=[dict(name=name,lane='ready') for name in 'abc']
        b['excludes']=['a']
        win=decision([-7]*6)
        self.assertFalse(compatible([a,b]))
        self.assertEqual(choose([b,c],[(a,win)])[0],b)
        self.assertEqual(bundles([(a,win),(b,win),(c,win)]),('a',['a+c','b+c']))
        prior = json.loads(next(row for row in study['OLD'].read_text().splitlines()
                                if json.loads(row).get('status')=='revert'))
        self.assertTrue(blocked(dict(a,revisits=[prior['commit']]),[prior]))
        lost = dict(type='experiment',stage='single',name='a',against='base',decision='loss',asi='slower')
        self.assertEqual(blocked(a,[lost]),'slower')
        self.assertEqual(blocked(a,[dict(lost,decision='tradeoff')]),'slower')
        self.assertFalse(blocked(a,[dict(lost,decision='noise')]))
        self.assertFalse(blocked(b,[lost]))

    def test_reject_interaction_only_against_applicable_reference(self):
        a,b,c = [dict(name=name,edit='id-'+name,lane='ready') for name in 'abc']
        previous = dict(type='experiment',stage='combination',name='a+b',against='a',
                        edits=['id-a','id-b'],decision='loss',asi='more waiting')
        self.assertTrue(blocked_group([b,a],'a',[previous]))
        self.assertTrue(blocked_group([dict(a,name='renamed'),b],'a',[previous]))
        self.assertFalse(blocked_group([a,b],'c',[previous]))
        self.assertFalse(blocked_group([a,c],'a',[previous]))
        self.assertFalse(blocked_group([a,b],'a',[dict(previous,decision='noise')]))
        failed = dict(previous,stage='holdout',against='base',decision='tradeoff')
        self.assertTrue(blocked_group([a,b],'c',[failed]))
        self.assertFalse(blocked(a,[failed]))
        self.assertTrue(blocked(a,[dict(failed,name='a',edits=['id-a'])]))
        history = [(h,decision([-10+i]*6)) for i,h in enumerate((a,b,c))]
        _, combinations = bundles(history,allowed=lambda g,l:not blocked_group(g,l,[previous]))
        self.assertNotIn('a+b',combinations)
        self.assertIn('a+c',combinations)
        self.assertIn('a+b+c',combinations)

    def test_groups_survive_overlapping_patches(self):
        items=[dict(name=n,lane='action' if n in 'de' else 'ready') for n in 'abcde']
        results=[(h,decision([-15+i]*6)) for i,h in enumerate(items)]
        leader,groups=bundles(results,lambda parts:not {'a','b'}.issubset(parts))
        self.assertEqual(leader,'a')
        self.assertEqual(groups,['a+c','a+d','a+c+d','b+c'])
        self.assertEqual(len(groups),len(set(groups)))

    def test_combine_faster_refresh_only_when_another_edit_saves_reads(self):
        a = dict(name='reads',lane='action')
        b = dict(name='snapshot',lane='action',family='snapshot')
        c = dict(name='other',lane='ready')
        fast = dict(decision([0]*6),decision='tradeoff')
        fresh = decision([-20]*6)
        history = [(a,fast),(b,fresh),(c,decision([0]*6))]
        for result,attempts in [(fast,1),(fresh,0)]:
            for g in result['groups'].values():
                g.update(servers={'b':dict(median=80)}, first_fresh=dict(paired=23),
                         attempts=dict(a={'median':2},paired=attempts,interval=[attempts,attempts]),
                         reload_ms=dict(pct=-20,paired=-123,interval=[-145,-95]))
        new = 'reads+snapshot'
        self.assertNotIn(new,bundles(history)[1])
        next(iter(fresh['groups'].values()))['attempts']['paired']=-1
        self.assertIn(new,bundles(history)[1])
        self.assertIn('лишние чтения',combination_reason(new,history))
        self.assertNotIn(new,bundles(history,lambda parts:'reads' not in parts)[1])
        fast['decision']='loss'
        self.assertNotIn(new,bundles(history)[1])
        fast['decision']='tradeoff'
        next(iter(fast['groups'].values()))['reload_ms']['interval']=[-10,15]
        self.assertNotIn(new,bundles(history)[1])

    def test_distinguish_slow_start_from_unfinished_sweep(self):
        boot = dict(name='start',lane='ready')
        collect = dict(name='collect',lane='action',family='sweep')
        read = dict(name='read',lane='action',family='snapshot')
        row = decision([0]*6)
        history = [(read,row)]
        for g in row['groups'].values():
            g.update(servers={'b':dict(median=80)}, first_fresh=dict(paired=5,b={'median':55}),
                     attempts=dict(a={'median':2},b={'median':2},paired=0))
        self.assertEqual(choose([boot,collect],history)[0],collect)
        self.assertEqual(list(complementary_reads(history+[(collect,row)])),[[read,collect]])
        self.assertIn('свежих строк',combination_reason('collect+read',history+[(collect,row)]))
        for g in row['groups'].values():
            g['servers']['b']['median']=3
            g['ready_ms']['b']['median']=75
        self.assertEqual(choose([collect,boot],history*3)[0],boot)
        self.assertFalse(list(complementary_reads(history+[(collect,row)])))

    def test_next_attempt_follows_measured_delay(self):
        previous=dict(name='last',lane='ready')
        generic=dict(name='generic',lane='ready')
        def selected(family, observations):
            result=decision([0]*6)
            special=dict(name='specific',family=family,lane='ready')
            for g in result['groups'].values():
                for key,value in observations.items():
                    g[key]={'b':dict(median=value,maximum=value)}
            return choose([generic,special],[(previous,result)])[0]['name']
        self.assertEqual(selected('panel',dict(dispatch_ms=190,socket_ms=50,press_to_pcm_ms=25)),'specific')
        self.assertEqual(selected('panel',dict(dispatch_ms=90,socket_ms=65,press_to_pcm_ms=40)),'generic')
        self.assertEqual(selected('nic-packet',dict(reload_ms=217,servers=80)),'specific')
        self.assertEqual(selected('nic-packet',dict(reload_ms=24,servers=80)),'generic')

    def test_expensive_precompilation_prompts_a_smaller_alternative(self):
        trial=dict(name='compiled',lane='ready')
        smaller=dict(name='smaller',lane='ready',family='reachable',excludes=['compiled'])
        other=dict(name='otherwise',lane='ready')
        result=decision([-20]*6)
        history=[(trial,result),(other,decision([0]*6))]
        self.assertEqual(choose([other,smaller],history)[0],other)
        result.update(installed_change=25,installed_bytes=[100,125])
        self.assertEqual(choose([other,smaller],history)[0],smaller)

    def test_compare_both_times_to_load_the_same_model(self):
        desc=lambda name:study['description']('suflyor',name)
        winner=desc('17-press-loaded')
        items=[desc(n) for n in ('10-prefetch','14-press-model','16-handshake','18-eager-local')]
        selected,_=choose(items,[(winner,decision([-35]*6)),(desc('15-first-refusal'),decision([0]*6))])
        self.assertEqual(selected['name'],'18-eager-local')

    def test_slow_second_source_overrides_only_the_matching_experiment(self):
        desc=lambda name:study['description']('suflyor',name)
        first,dual=desc('17-press-loaded'),desc('19-dual-trigger')
        with tempfile.TemporaryDirectory() as tmp:
            path=Path(tmp)/'proof'
            path.write_bytes(b'old probe')
            earlier=dict(type='counterexample',name=first['name'],edit=first['edit'],reason='first use',
                         record='original',risk='second-source',evidence='proof',sha256=study['digest'](path.read_bytes()))
            check=study['counterexample']
            with patch.dict(check.__globals__,DATA=Path(tmp)):
                self.assertEqual(check(first,{'record':'original'},[earlier]),earlier)
                self.assertIsNone(check(dual,{'record':'original'},[earlier]))
                self.assertIsNone(check(first,{'record':'new'},[earlier]))
                path.write_bytes(b'modified')
                with self.assertRaises(ValueError):
                    check(first,{'record':'original'},[earlier])
        self.assertEqual(blocked(first,[earlier]),'first use')
        self.assertIsNone(blocked(dual,[earlier]))
        veto=dict(decision([-35]*6),decision='tradeoff',risks=['second-source'])
        self.assertEqual(choose([desc('18-eager-local'),dual],[(first,veto)])[0],dual)
        self.assertNotEqual(study['contract']('suflyor',['system-later']),study['contract']('suflyor'))
        self.assertEqual(study['contract']('suflyor',['omarchy']),study['contract']('suflyor'))

    def test_prefer_bounded_startup_and_keep_the_unbounded_control(self):
        desc=lambda name:study['description']('suflyor',name)
        old,new=map(desc,('19-dual-trigger','20-startup-window'))
        self.assertFalse(compatible([old,new]))
        result=decision([0]*6)
        for group in result['groups'].values():
            group['model_ms']={'b':{'median':500}}
        past=[(desc('01-pulse-default'),result)]
        self.assertEqual(choose([old,new],past)[0],new)
        result['risks']=['second-source']
        self.assertEqual(choose([old,new],past)[0],new)
        self.assertEqual(choose([old],past)[0],old)

    def test_partial_record(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp)/'state.jsonl'
            pair = study['append'](path,type='pair',index=0)
            original = path.read_bytes()
            with path.open('ab') as stream:
                stream.write(b'{"index":1,"partial"')
            self.assertEqual(study['load'](path),[pair])
            self.assertEqual(original,path.read_bytes())

    def test_append_first_after_power_loss(self):
        with tempfile.TemporaryDirectory() as tmp:
            for prior in (False, True):
                for n in (0, 8191, 20000):
                    with self.subTest(prior=prior, n=n):
                        path = Path(tmp)/f'state-{prior}-{n}.jsonl'
                        rows = [study['append'](path,type='pair',index=0)] if prior else []
                        with path.open('ab') as stream:
                            stream.write(b'{"detail":"'+n*b'x'+b'\xd0')
                        rows.append(study['append'](path,type='config',label='продолжение'))
                        self.assertEqual(study['load'](path),rows)

    def test_complete_corrupt_lines_must_be_reported(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp)/'state.jsonl'
            path.write_bytes(b'broken\n')
            study['append'](path,type='config')
            with self.assertRaises(json.JSONDecodeError):
                study['load'](path)
            self.assertTrue(path.read_bytes().startswith(b'broken\n'))

    def test_upstream_is_pinned_until_all_projects_finish(self):
        projects = list(study['APPS'])
        bases = study['upstream_bases']
        with tempfile.TemporaryDirectory() as tmp:
            data = Path(tmp)
            with patch.dict(bases.__globals__, DATA=data, origin_version=lambda app: app+'-first'):
                key, original = bases(projects, 'search')
            with patch.dict(bases.__globals__, DATA=data, origin_version=lambda app: app+'-new'):
                self.assertEqual(bases(projects[::-1], 'search'), (key, original))
                self.assertNotEqual(bases(projects, 'separate')[1], original)
                self.assertEqual(bases(projects, 'search'), (key, original))
                study['append'](data/'state.jsonl',type='finished',source_key=key)
                self.assertEqual(bases(projects, 'search')[1]['vpnctl'],'vpnctl-new')

    def test_pause_after_singles_resumes_the_same_upstream_then_refreshes(self):
        execute=study['execute']
        args=argparse.Namespace(projects=['vpnctl'],series='test',base='HEAD',target=None,
                                compare_from={},upstream=True,singles_only=True)
        seen=[]
        refs=iter(['first','later'])
        with tempfile.TemporaryDirectory() as tmp, patch.dict(execute.__globals__,
                DATA=Path(tmp),deploy=lambda:'runner',origin_version=lambda app:next(refs),
                revision=lambda app,ref:ref,overview=lambda *args:None,
                search=lambda cli,hw,runner,bases:seen.append(bases['vpnctl'])):
            execute(args,['next'],['test'])
            args.singles_only=False
            execute(args,['next'],['test'])
            execute(args,['next'],['test'])
        self.assertEqual(seen,['first','first','later'])

    def test_upstream_fetch_leaves_local_changes_and_fetch_head_alone(self):
        fetch = study['origin_version']
        with tempfile.TemporaryDirectory() as tmp, patch.dict(fetch.__globals__,ROOT=Path(tmp)):
            for app, folder in study['APPS'].items():
                with self.subTest(app=app):
                    remote = Path(tmp)/(folder+'-origin')
                    local = Path(tmp)/folder
                    branch = 'master' if app=='suflyor' else 'main'
                    def git(cwd,*args):
                        return subprocess.check_output(['git', '-c', 'user.name=Test',
                            '-c', 'user.email=test@localhost','-c','commit.gpgsign=false',
                            '-c', 'core.hooksPath=/dev/null',*args],cwd=cwd,text=True).strip()
                    git(tmp,'init','-q','-b',branch,str(remote))
                    (remote/'sample').write_text('first')
                    git(remote,'add','sample')
                    git(remote,'commit','-qm','first')
                    git(tmp,'clone','-q',str(remote),str(local))
                    original = git(local,'rev-parse','HEAD')
                    (local/'sample').write_text('unsaved')
                    (local/'.git/FETCH_HEAD').write_text('unchanged')
                    (remote/'sample').write_text('new on origin')
                    git(remote,'commit','-qam','next')
                    self.assertEqual(fetch(app),git(remote,'rev-parse','HEAD'))
                    self.assertEqual(git(local,'rev-parse','HEAD'),original)
                    self.assertEqual((local/'sample').read_text(),'unsaved')
                    self.assertEqual((local/'.git/FETCH_HEAD').read_text(),'unchanged')

    def test_no_duplicate_patch(self):
        with self.assertRaises(ValueError):
            study['variant']('router','a',['01-r2r','01-r2r'],'release')
        with self.assertRaises(ValueError):
            study['variant']('vpnctl','b',['01-latest','02-seek'],'release')
        identity=study['edit_id']
        old=identity(b'old\n--- a/c\n+++ b/c\n@@ -5 +5 @@\n-a\n+b\n')
        changed=identity(b'new\n--- a/c\n+++ b/c\n@@ -8 +8 @@\n x\n-a\n+b\n')
        self.assertEqual(old,changed)
        self.assertNotEqual(old,identity(b'new\n--- a/c\n+++ b/c\n-a\n+d\n'))
        lost=dict(type='experiment',stage='single',name='v1',edits=[old],against='base',
                  decision='loss',asi='slower')
        self.assertEqual(blocked(dict(name='v2',edit=changed),[lost]),'slower')

    def test_resume_after_the_verdict_repairs_the_rejection_index_once(self):
        change=dict(name='one',edit='e',patch='p')
        cfg=dict(project='router',stage='single',a=dict(name='base',base='a'),
                 b=dict(name='one',changes=[change]))
        result=dict(record='router/one-id/state.jsonl',pairs=6,decision='loss',asi='slower')
        with tempfile.TemporaryDirectory() as tmp:
            with patch.dict(study['remember'].__globals__,DATA=Path(tmp)):
                for _ in range(2):
                    study['remember'](cfg,result,'profile')
            rows=study['load'](Path(tmp)/'state.jsonl')
            self.assertEqual(len(rows),1)
            self.assertEqual(blocked(change,rows),'slower')

    def test_repair_keeps_failed_patch_history(self):
        old = dict(name='speed',change=dict(name='speed',patch='v1'))
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            path = folder/'speed-test/state.jsonl'
            path.parent.mkdir()
            study['append'](path,type='config',stage='single',b=dict(changes=[old['change']]))
            self.assertFalse(study['can_repair'](folder,old))
            study['append'](path,type='status',state='failed',phase='build',complete_pairs=0)
            self.assertTrue(study['can_repair'](folder,old))
            study['append'](path,type='status',state='failed',phase='measure',complete_pairs=0)
            self.assertFalse(study['can_repair'](folder,old))
            study['append'](path,type='status',state='failed',phase='build',complete_pairs=1)
            self.assertFalse(study['can_repair'](folder,old))

    def test_holdout_not_reused_for_selection(self):
        for project, main in study['MAIN'].items():
            holdout = study['HOLDOUT'][project]
            self.assertFalse(set(main).intersection(holdout))
            self.assertNotIn(study['CONTROL'][project],main+holdout)

    def test_microphone_controls_resume_per_device_and_frontend(self):
        from suflyor import IMMEDIATE
        args=argparse.Namespace(idle=.6,pairs=2,series='test',block=90)
        used=[]
        def capture(runner, project, info, scenario, *rest):
            used.append(scenario)
            if len(used)==2:
                raise KeyboardInterrupt
            return []
        with tempfile.TemporaryDirectory() as tmp, contextlib.redirect_stdout(io.StringIO()):
            g=study['check_control'].__globals__
            with patch.dict(g,DATA=Path(tmp),heavy=lambda *a:contextlib.nullcontext(),
                            build=lambda *a:1,sample=capture):
                def check():
                    return study['check_control'](args,['boot'],None,'suflyor',dict(name='base',changes=[]))
                with self.assertRaises(KeyboardInterrupt):
                    check()
                path=Path(tmp)/check()
                scenarios = [*IMMEDIATE,'system-immediate','meeting-input']
                self.assertEqual(used,[scenarios[0],scenarios[1],*scenarios[1:],*scenarios])
                self.assertEqual(len([s for s in g['load'](path) if s['type']=='control']),2*len(scenarios))
                self.assertEqual(check(),str(path.relative_to(tmp)))
                self.assertEqual(len(used),1+2*len(scenarios))

    def test_system_control_cannot_pass_after_missing_first_sound(self):
        baseline = study['contract']('suflyor')
        self.assertNotEqual(study['contract']('suflyor',['system-immediate']),baseline)
        cold = json.dumps(dict(start='cold',scenario='system-immediate',invalid_audio='missing samples'))
        repeat = json.dumps(dict(start='repeat',scenario='system-immediate',ready_ms=1,total_ms=2,rss_kib=1))
        with patch.dict(study['sample'].__globals__,run_logged=lambda *args: [cold,repeat]):
            with self.assertRaisesRegex(study['EarlyRecording'],'system-immediate cold'):
                study['sample']('runner','suflyor',dict(binary='test'),'system-immediate',0,0,None,None)

    def test_microphone_only_session_cannot_claim_system_audio(self):
        case='meeting-input'
        self.assertNotEqual(study['contract']('suflyor',[case]),study['contract']('suflyor',['system-immediate']))
        def run(cold,repeat):
            output=[json.dumps(dict(start=start,scenario=case,active_mic=True,system=start=='repeat',
                                    held=markers[:1],markers=markers,clean_exit=True))
                    for start,markers in [('cold',cold),('repeat',repeat)]]
            with patch.dict(study['sample'].__globals__,run_logged=lambda *args: output):
                return study['sample']('runner','suflyor',dict(binary='test'),case,0,0,None,None)
        self.assertEqual(len(run([False],[True,False])),2)
        for first,second in [([True,False],[True,False]),([],[False]),([],[True])]:
            with self.assertRaises(study['EarlyRecording']):
                run(first,second)

    def test_managed_answer_needs_a_final_response_after_the_complete_question(self):
        from suflyor_managed import finished
        question = 'Сколько будет 2 + 3?'
        tile = {'tile-title':question, 'blocks':[dict(text=question,lang='user'),dict(text='5.')]}
        for label in ('AI · отвечает…', 'AI · загрузка модели'):
            self.assertIsNone(finished(dict(tile,**{'source-label':label})))
        tile['source-label'] = 'AI · готово'
        self.assertEqual(finished(tile)['answer'],'5.')
        self.assertIn('invalid_model',finished(dict(tile,**{'source-label':'ошибка'})))
        with self.assertRaises(ValueError):
            finished(dict(tile,**{'tile-title':'2 + 3?'}))
        tile['blocks'] = [dict(text='5',lang='user'),dict(text='Четыре.')]
        with self.assertRaises(ValueError):
            finished(tile)

    def test_loading_error_remains_a_failure_even_if_warm_request_succeeded(self):
        cold = json.dumps(dict(start='cold',scenario='managed-first',invalid_model='503'))
        repeat = json.dumps(dict(start='repeat',scenario='managed-first',ready_ms=1,total_ms=10,rss_kib=5))
        with patch.dict(study['sample'].__globals__,run_logged=lambda *args: [cold,repeat]):
            with self.assertRaisesRegex(study['EarlyModel'],'managed-first cold'):
                study['sample']('runner','suflyor',dict(binary='test'),'managed-first',0,0,None,None)

    def test_build_repair_does_not_unblock_other_ideas(self):
        def accepted(revisit):
            args=argparse.Namespace(series='test',pairs=6,scenarios=None,idle=.2,rounds=1,
                                    singles_only=True,profile='screen',reason='new evidence',revisit=revisit)
            seen=[]
            def trial(cli, machine, runner, task, bases):
                seen.append(task)
                return dict(decision([-2]*6),commit='test',asi='test',pairs=6)
            with tempfile.TemporaryDirectory() as tmp, contextlib.redirect_stdout(io.StringIO()):
                path=Path(tmp)
                for case in ('01-latest','02-seek'):
                    study['append'](path/'state.jsonl',type='experiment',project='vpnctl',stage='single',
                                    name=case,against='base',decision='loss',asi='slower')
                with patch.dict(study['automatic'].__globals__,DATA=path,applies=lambda *args:'',trial=trial):
                    study['automatic'](args,['abc'],None,{'vpnctl':'fixture'},'vpnctl')
            return seen
        self.assertEqual(accepted(None),['vpnctl:03-start-io'])
        self.assertEqual(accepted('vpnctl:02-seek'),['vpnctl:02-seek'])
        self.assertEqual(accepted('router:02-seek'),['vpnctl:03-start-io'])

    def test_remove_every_part_and_check_reduced_set(self):
        visits=[]
        def compare_subset(candidate, stage, subset, why):
            self.assertEqual(stage,'ablation')
            visits.append((candidate,subset))
            return decision(([-8]*6) if 'a' not in subset else ([0]*6))
        self.assertEqual(prune('a+b+c',compare_subset,lambda s:'b' in s),'a+b')
        self.assertEqual(visits,[('a+b+c','b+c'),('a+b+c','a+c'),('a+b+c','a+b'),
                                 ('a+b','b'),('a+b','a')])
        self.assertEqual(prune('a+b',compare_subset),'a')

    def test_batch_does_not_change_the_decision_or_skip_any_removal(self):
        batches=[]
        def compare_batch(jobs):
            batches.append([(name,subset) for name,_,subset,_ in jobs])
            return [decision([-10 if 'a' not in subset else 0]*6) for _,_,subset,_ in jobs]
        self.assertEqual(prune('a+b+c',None,lambda s:'b' in s,batch=compare_batch),'a+b')
        self.assertEqual(batches,[[('a+b+c','b+c'),('a+b+c','a+c'),('a+b+c','a+b')],
                                  [('a+b','b'),('a+b','a')]])

    def test_waiting_comparisons_are_serial_and_resume_in_order(self):
        run = study['independent']
        g = run.__globals__
        jobs = [(name,'combination','one') for name in ('one+two','one+three','one+four')]
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root/'logs').mkdir()
            fail_once = root/'fail'
            fail_once.touch()
            def measure(name,stage,against):
                path = root/name
                if path.exists():
                    return g['load'](path)[-1]
                with g['heavy'](name):
                    if name=='one+three' and fail_once.exists():
                        fail_once.unlink()
                        raise SystemExit(4)
                    return g['append'](path,type='experiment',record=name)
            with patch.dict(g,LAB=root,DATA=root,LOCK=root/'lock',
                            remote=lambda command:argparse.Namespace(stdout=b'ok')):
                with self.assertRaisesRegex(RuntimeError,'one\\+three'):
                    run(jobs,measure,3)
                self.assertEqual([x['record'] for x in run(jobs,measure,2)], [j[0] for j in jobs])
                with self.assertRaisesRegex(ValueError,'duplicate'):
                    run(jobs+jobs,measure,3)
                self.assertEqual([len(g['load'](root/j[0])) for j in jobs],[1,1,1])
                events = g['load'](root/'logs/locks.jsonl')
                self.assertEqual([e['state'] for e in events if e['state']!='waiting'],['start','end']*4)

    def test_serial_and_queued_comparisons_write_the_same_report(self):
        def report(pending):
            args=argparse.Namespace(series='local',pairs=6,scenarios=None,idle=.6,rounds=4,
                                    singles_only=False,profile='screen',reason='',pending=pending)
            with tempfile.TemporaryDirectory() as tmp, contextlib.redirect_stdout(io.StringIO()):
                data=Path(tmp)
                def trial(cli,machine,runner,task,bases):
                    if cli.stage=='control':
                        return 'control.jsonl'
                    name = task.split(':')[1]+'_'+cli.stage+'_'+cli.against+'.jsonl'
                    verdict = decision([-10 if cli.against=='base' else 0]*6)
                    return study['append'](data/name,type='experiment',record=name,
                                           commit='abc',asi='test',pairs=cli.pairs,**verdict)
                with patch.dict(study['automatic'].__globals__,DATA=data,trial=trial,applies=lambda *args:''):
                    study['automatic'](args,['device','boot'],None,{'vpnctl':'base'},'vpnctl')
                return next(data.glob('vpnctl-series*.md')).read_bytes()
        self.assertEqual(report(1),report(3))

    def test_external_revision_does_not_count_as_a_round(self):
        bases={'suflyor':'a'*40}
        for pending in (1,3):
            args=argparse.Namespace(series='reference',pairs=6,scenarios=None,idle=.6,rounds=1,
                                    singles_only=True,profile='screen',reason='',pending=pending,
                                    compare_from={'suflyor':'b'*40},stage='single',against='base',target=None)
            with tempfile.TemporaryDirectory() as tmp, contextlib.redirect_stdout(io.StringIO()):
                data=Path(tmp)
                machine=['machine','boot']
                def trial(cli,hw,runner,task,refs):
                    study['append'](data/'calls',task=task,base=refs['suflyor'],target=cli.target,
                                    profile=cli.profile,stage=cli.stage)
                    return dict(decision([-10]*6),commit=cli.target or 'test',asi='ok',pairs=cli.pairs)
                with patch.dict(study['automatic'].__globals__,DATA=data,trial=trial,applies=lambda *args:''):
                    study['search'](args,machine,None,bases)
                    report=study['overview'](args,machine,bases)
                    path,_=study['series'](args,machine,'suflyor',bases['suflyor'])
                    measurements=[r for r in study['load'](path) if r['type']=='experiment']
                self.assertEqual(len(measurements),1)
                calls=sorted(study['load'](data/'calls'),key=lambda row:row['stage'])
                self.assertEqual([(c['base'],c['target'],c['profile'],c['task']) for c in calls],
                                 [('b'*40,'a'*40,'release','suflyor:base'),
                                  ('a'*40,None,'screen','suflyor:01-pulse-default')])
                self.assertIn('проверено правок 1',report.read_text())
                version=study['reference_report'](path,args.compare_from['suflyor'])
                self.assertIn(version.name,report.read_text())
                self.assertIn('не входит',version.read_text())

    def test_summary_separates_finished_baseline_from_interrupted_project(self):
        args=argparse.Namespace(series='status',pairs=6,scenarios=None,idle=.6,rounds=1,
                                singles_only=False,profile='screen')
        machine = ['machine','boot']
        bases=dict(router='a',suflyor='b',vpnctl='c')
        with tempfile.TemporaryDirectory() as tmp, contextlib.redirect_stdout(io.StringIO()):
            with patch.dict(study['overview'].__globals__,DATA=Path(tmp)):
                for project in ('router','vpnctl'):
                    path,_ = study['series'](args,machine,project,bases[project])
                    path.with_suffix('.md').write_text('details')
                    study['append'](path,type='experiment',name='one')
                    study['append'](path,type='status',state='measured',
                                    recommendation='winner' if project=='router' else 'base')
                index = study['overview'](args,machine,bases)
                lines = index.read_text().splitlines()[-3:]
                self.assertIn('winner',lines[0])
                self.assertIn('не завершена',lines[1])
                self.assertIn('Сохранить исходную версию',lines[2])
                self.assertEqual(study['overview'](args,machine,bases),index)

    def test_project_queues_share_one_exclusive_resource(self):
        g = study['search'].__globals__
        def operation(args, machine, runner, bases, project):
            with g['heavy'](project):
                g['append'](g['LAB']/'executed',name=project)
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            (folder/'logs').mkdir()
            with patch.dict(g,LAB=folder,LOCK=folder/'lock',search_project=operation,
                            remote=lambda command:argparse.Namespace(stdout=b'ok')):
                study['search'](None,[],None,study['APPS'])
            self.assertEqual(set(study['APPS']),{r['name'] for r in study['load'](folder/'executed')})
            events=study['load'](folder/'logs/locks.jsonl')
            order=[e['state'] for e in events if e['state']!='waiting']
            self.assertEqual(order,['start','end']*3)

    def test_only_export_a_confirmed_winner_and_revert_on_idle_cost(self):
        args=argparse.Namespace(series='local',pairs=6,scenarios=None,idle=.6,rounds=3,
                                singles_only=False,profile='screen',reason='',packages=True)
        for fail in ('confirmation','holdout','idle','counters',None):
            def trial(cli, machine, runner, task, bases):
                if cli.stage=='control':
                    return 'control.jsonl'
                if cli.stage=='counters':
                    self.assertEqual(cli.scenarios,['counters-small','counters-large'])
                    self.assertGreaterEqual(cli.pairs,12)
                result=decision([0 if cli.stage==fail and cli.against=='base' else -10]*6)
                if fail=='idle' and cli.stage==fail:
                    result['risks']=['idle_cpu_ms']
                return dict(result,commit='test',asi='test',pairs=6,record=cli.stage+'/state.jsonl')
            with tempfile.TemporaryDirectory() as tmp, contextlib.redirect_stdout(io.StringIO()):
                data=Path(tmp)/'results'
                data.mkdir()
                with patch.dict(study['automatic'].__globals__,DATA=data,LAB=Path(tmp),
                                heavy=lambda *_:contextlib.nullcontext(),applies=lambda *args:'',trial=trial), \
                        patch('packages.collect',return_value=Path(tmp)/'packages/vpnctl-test') as export:
                    study['automatic'](args,['abc'],None,{'vpnctl':'fixture'},'vpnctl')
                self.assertEqual(export.call_count,1)
                self.assertEqual(export.call_args.args[-2:],('confirmation/state.jsonl','a' if fail else 'b'))
                report=next(data.glob('vpnctl-series*.md')).read_text()
                self.assertIn('../packages/vpnctl-test/SHA256SUMS',report)

    def test_unfinished_catalogue_keeps_holdouts_unseen(self):
        args=argparse.Namespace(series='test',pairs=6,scenarios=None,idle=.6,rounds=3,
                                singles_only=False,profile='screen',reason='')
        def trial(cli,*args):
            self.assertEqual(cli.stage,'single')
            return dict(decision([-8]*6),commit='test',asi='ok',pairs=6)
        def applies(project,base,names):
            return '' if names[0] in ('01-latest','03-start-io') else 'overlap'
        with tempfile.TemporaryDirectory() as tmp, contextlib.redirect_stdout(io.StringIO()):
            with patch.dict(study['automatic'].__globals__,DATA=Path(tmp),trial=trial,applies=applies):
                self.assertEqual(study['automatic'](args,['boot'],None,{'vpnctl':'fixture'},'vpnctl'),1)

    def test_no_survivors_is_a_finished_search_with_a_release_base(self):
        args=argparse.Namespace(series='test',pairs=6,scenarios=None,idle=.6,rounds=3,
                                singles_only=False,profile='screen',reason='',packages=True)
        def trial(cli,*unused):
            self.assertEqual(cli.stage,'single')
            return dict(decision([8]*6),commit='test',asi='slower',pairs=6)
        def build(project,spec,runner):
            self.assertEqual((spec['changes'],spec['profile'],spec['base']),([], 'release','fixture'))
            return dict(commit=spec['base'])
        with tempfile.TemporaryDirectory() as tmp, contextlib.redirect_stdout(io.StringIO()):
            data=Path(tmp)
            with patch.dict(study['automatic'].__globals__,DATA=data,trial=trial,build=build,
                            heavy=lambda _:contextlib.nullcontext(),applies=lambda *args:''), \
                    patch('packages.collect',return_value=data/'package') as export:
                self.assertEqual(study['automatic'](args,['boot'],None,{'suflyor':'fixture'},'suflyor'),0)
            path=next(data.glob('suflyor-series*.jsonl'))
            self.assertEqual(export.call_args.args[-2:],(path.name,'a'))
            result=study['load'](path)[-1]
            self.assertEqual((result['state'],result['recommendation']),('measured','base'))
        self.assertEqual(bundles([(dict(name='ok',lane='ready'),decision([-8]*6))]),('ok',[]))

    def test_pruning_cannot_restore_a_pair_rejected_on_holdout(self):
        args=argparse.Namespace(series='test',pairs=6,scenarios=None,idle=.6,rounds=3,
                                singles_only=False,profile='screen',reason='')
        reduced='03-start-io+04-paths'
        full=reduced+'+05-nic-overlap'
        def applies(project,base,names):
            return '' if set(names)<=set(full.split('+')) else 'overlap'
        removed=[]
        def trial(cli,machine,runner,task,bases):
            self.assertNotEqual(task,'vpnctl:'+reduced)
            if cli.stage=='control':
                return 'control.jsonl'
            delta=-12 if task=='vpnctl:'+full else -8
            if cli.stage=='ablation':
                removed.append(cli.against)
                if cli.against==reduced:
                    delta=0
            return dict(decision([delta]*6),commit='test',asi='ok',pairs=6)
        with tempfile.TemporaryDirectory() as tmp, contextlib.redirect_stdout(io.StringIO()):
            data=Path(tmp)
            study['append'](data/'state.jsonl',type='experiment',project='vpnctl',name=reduced,
                            stage='holdout',against='base',decision='loss',asi='previous loss')
            with patch.dict(study['automatic'].__globals__,DATA=data,trial=trial,applies=applies):
                self.assertEqual(study['automatic'](args,['boot'],None,{'vpnctl':'fixture'},'vpnctl'),0)
            self.assertIn(reduced,removed)
            result=study['load'](next(data.glob('vpnctl-series*.jsonl')))[-1]
            self.assertEqual(result['recommendation'],result['leader'])

    def test_early_icon_cannot_win_even_if_faster(self):
        # Only test the decision flow. No guest, access or samples from a real study.
        args=argparse.Namespace(series='test',pairs=6,scenarios=None,idle=.2,rounds=3,
                                singles_only=False,profile='screen',reason='')
        seen=[]
        def trial(cli, machine, runner, task, bases):
            name=task.split(':')[1]
            seen.append((name,cli.stage,cli.profile))
            if cli.stage=='control':
                if '23-session-ready' not in name:
                    raise study['EarlyRecording']('truncated')
                return 'test-only'
            faster = cli.against=='base' and '01-pulse-default' in name
            if cli.stage=='ablation' and '01-pulse-default' not in cli.against:
                faster=True
            return dict(decision([-10 if faster else 0]*6),commit='test',asi='test',pairs=6)
        with tempfile.TemporaryDirectory() as tmp, contextlib.redirect_stdout(io.StringIO()):
            with patch.dict(study['automatic'].__globals__,DATA=Path(tmp),
                            applies=lambda *args:'',trial=trial):
                self.assertEqual(study['automatic'](args,['abc'],None,{'suflyor':'fixture'},'suflyor'),0)
        self.assertIn(('01-pulse-default','control','screen'),seen)
        self.assertIn(('23-session-ready','correctness','screen'),seen)
        self.assertNotIn(('23-session-ready','single','screen'),seen)
        self.assertIn(('01-pulse-default+23-session-ready','control','release'),seen)
        self.assertIn(('01-pulse-default+23-session-ready','holdout','release'),seen)
        self.assertIn(('01-pulse-default+23-session-ready','after-idle','release'),seen)
        self.assertIn(('01-pulse-default+23-session-ready','second-source','release'),seen)

    def test_idle_rejection_of_required_repair_finishes_with_base(self):
        args=argparse.Namespace(series='test',pairs=6,scenarios=None,idle=.2,rounds=1,
                                singles_only=False,profile='screen',reason='')
        def trial(cli, machine, runner, task, bases):
            self.assertEqual(task,'suflyor:01-pulse-default')
            if cli.stage=='control':
                raise study['EarlyRecording']('truncated')
            return dict(decision([-10]*6),commit='test',asi='test',pairs=6)
        with tempfile.TemporaryDirectory() as tmp, contextlib.redirect_stdout(io.StringIO()):
            data=Path(tmp)
            study['append'](data/'state.jsonl',type='experiment',project='suflyor',
                            name='01-pulse-default+23-session-ready',stage='after-idle',
                            against='base',decision='tradeoff',asi='memory increased')
            with patch.dict(study['automatic'].__globals__,DATA=data,trial=trial,applies=lambda *a:''):
                self.assertEqual(study['automatic'](args,['boot'],None,{'suflyor':'fixture'},'suflyor'),0)
            rows=study['load'](next(data.glob('suflyor-series*.jsonl')))
            self.assertTrue(any(r['type']=='skip' and 'memory increased' in r['reason'] for r in rows))
            self.assertEqual((rows[-1]['state'],rows[-1]['recommendation']),('measured','base'))

    def test_two_separate_failures_need_two_repairs_and_separate_removals(self):
        args=argparse.Namespace(series='test',pairs=6,scenarios=None,idle=.2,rounds=3,
                                singles_only=False,profile='screen',reason='',managed_start=True)
        checks,removed=set(),set()
        def trial(cli, machine, runner, task, bases):
            name=task.split(':')[1]
            if cli.stage=='control':
                checks.add((name,cli.profile))
                if '23-session-ready' not in name:
                    raise study['EarlyRecording']('truncated')
                if '22-managed-start' not in name:
                    raise study['EarlyModel']('503')
                return 'test-only'
            if cli.stage=='ablation' and '22-managed-start' in name:
                removed.update(set(name.split('+'))-set(cli.against.split('+')))
            faster = '01-pulse-default' not in cli.against and '01-pulse-default' in name
            return dict(decision([-10 if faster else 0]*6),commit='test',asi='test',pairs=6)
        with tempfile.TemporaryDirectory() as tmp, contextlib.redirect_stdout(io.StringIO()):
            with patch.dict(study['automatic'].__globals__,DATA=Path(tmp),
                            applies=lambda *args:'',trial=trial):
                self.assertEqual(study['automatic'](args,['abc'],None,{'suflyor':'fixture'},'suflyor'),0)
                history=study['load'](next(Path(tmp).glob('suflyor-series*.jsonl')))
        candidate = '01-pulse-default+22-managed-start+23-session-ready'
        self.assertEqual(history[-1]['recommendation'],candidate)
        self.assertEqual(sum(row['type']=='experiment' for row in history),3)
        self.assertIn((candidate,'release'),checks)
        self.assertIn(('01-pulse-default+22-managed-start','screen'),checks)
        self.assertIn(('01-pulse-default+23-session-ready','screen'),checks)
        self.assertEqual(removed,set(candidate.split('+')))


if __name__=='__main__':
    unittest.main()
