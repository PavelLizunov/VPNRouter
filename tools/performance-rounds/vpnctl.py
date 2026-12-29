"""Complete, fresh admin overview backed by the real daemon and SQLite.

Only the remote end of the existing read-only SSH telemetry command is a fixture.
No daemon flags disable its pollers, migration, rendering, or statistics writes.
"""
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import shlex
import shutil
import sqlite3
import time
import uuid

from measure import app_env, clock, cpu, launch, ms, port, request, resources, until

MIGRATIONS = Path(os.getenv('PERF_MIGRATIONS') or Path.home() / 'work/vpnctl/crates/inventory/migrations')
PROTOCOLS = ('vless+reality', 'hysteria2')
SCENARIOS = {'small': (3, 4, 96), 'large': (80, 5, 720),
             'delayed': (4, 4, 96), 'legacy': (12, 6, 168), 'history': (37, 15, 2880)}
DAY_P95 = (20, 120, 140)
WEEK_P95 = (200, 220, 240)


def flow_count(i):
    # A correct total does not prove that the right row got each observation.
    return 1 + i % 5


def schema(db, legacy):
    # Run real migrations and write their SQLx checksums. The legacy copy is
    # deliberately missing recent migrations, which the tested binary must apply.
    db.execute("""CREATE TABLE _sqlx_migrations (
        version BIGINT PRIMARY KEY, description TEXT NOT NULL,
        installed_on TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
        success BOOLEAN NOT NULL, checksum BLOB NOT NULL, execution_time BIGINT NOT NULL)""")
    for file in sorted(MIGRATIONS.glob('*.sql')):
        version, description = file.stem.split('_', 1)
        if legacy and int(version) > 78:
            break
        sql = file.read_bytes()
        db.executescript(sql.decode())
        db.execute("""INSERT INTO _sqlx_migrations(version,description,success,checksum,execution_time)
                       VALUES (?,?,1,?,0)""",
                   (int(version), description.replace('_', ' '), hashlib.sha384(sql).digest()))
    db.commit()


def fill(db, scenario, epoch):
    count, grants, history = SCENARIOS[scenario]
    def when(seconds):
        return datetime.fromtimestamp(epoch - seconds, timezone.utc).strftime('%Y-%m-%dT%H:%M:%S.000Z')
    def rows(table, fields, source):
        marks = ','.join('?' for _ in fields.split(','))
        db.executemany(f'INSERT INTO {table}({fields}) VALUES ({marks})', source)
    db.execute('PRAGMA foreign_keys=ON')
    ids = [f'lab-{i:03d}' for i in range(count)]
    now = when(3)
    rows('servers', 'id,address,ssh_user,hoster,created_at,updated_at',
         ((sid, f'192.0.2.{i+1}', 'bench', 'generic', when(900000), now) for i, sid in enumerate(ids)))
    rows('server_kernels', 'server_id,kernel_id', ((s, 'sing-box') for s in ids))
    rows('server_protocols', 'server_id,protocol_id', ((s, p) for s in ids for p in PROTOCOLS))
    rows('users', 'id,uuid,sub_token,created_at',
         ((f'guest-{i:04d}', str(uuid.UUID(int=i+1)), f'{i+1:032x}', when(900000))
          for i in range(count * grants)))
    rows('grants', 'user_id,server_id,created_at',
         ((f'guest-{i:04d}', ids[i // grants], when(840000)) for i in range(count * grants)))
    rows('audit_log', 'ts,actor,action,target,payload',
         ((when(800000), 'system', 'server.deploy', s, '{}') for s in ids))
    rows('admin_alerts', 'created_at,kind,summary',
         [(now, 'server.singbox.up', 'lab-inventory-ready')])
    state = json.dumps(dict(current=dict(status='available', vantage='lab', checked_at=now,
                                        last_success_at=now), successes=4, failures=0, incident=None))
    rows('service_path_states', 'server_id,target_identity,checked_at,state_json',
         ((s, 'lab', now, state) for s in ids))
    stamps = [when(3+600*i) for i in reversed(range(170))]
    rows('node_health', 'sample_id,ts,server_id,sing_box_active,fail2ban_active,disk_used_mib,'
         'disk_total_mib,mem_available_mib,mem_total_mib,load_1min_x100,listening_ports_json,'
         'kernel_versions_json,nic_iface,nic_rx_bytes,nic_tx_bytes,sing_box_nrestarts',
         ((f'{s}-{i}', t, s, 1, 1, 128, 8192, 512, 1024, 30, '[443]',
           '{"sing-box":"1.14.10"}', 'eth0', 2048000*(i+1), 4096000*(i+1), 0)
          for i, t in enumerate(stamps) for s in ids))
    stamps = [when(3+3600*i) for i in reversed(range(168))]
    rows('server_quality_samples', 'ts,server_id,vantage,target_count,available_targets,'
         'attempts,successes,tcp_rtt_ms_json,control_attempts,control_successes,'
         'control_rtt_ms_json,target_identity,measurement_epoch',
         ((t, s, 'lab', 2, 2, 4, 4, f'[14,16,17,{latencies[i%3]}]', 2, 2, '[13,16]', 'lab', 'lab-epoch')
          for j,t in enumerate(stamps) for latencies in [WEEK_P95 if j < len(stamps)-24 else DAY_P95]
          for i,s in enumerate(ids)))
    stamps = [when(3+120*i) for i in reversed(range(history))]
    rows('protocol_assurance_samples', 'ts,server_id,protocol_id,client_kind,stage,state,latency_ms',
         ((t, s, PROTOCOLS[i % 2], 'client-route', 'transfer',
           'blocked' if i < history-2 and i % 13 == 0 else 'verified', 35)
          for i, t in enumerate(stamps) for s in ids))
    db.commit()
    if db.execute('pragma foreign_key_check').fetchone():
        raise RuntimeError('inconsistent fixture')
    return ids


def telemetry(home, scenario, keys=Path.home()/'inventory'):
    # The synthetic hosts have no SSH server, private key or routable addresses.
    # Only the read-only sweep defined by the project can receive an answer.
    if keys is not None:
        for file in ('deploy-key','deploy-key.pub'):
            shutil.copy2(keys/file, home/file)
    path = home / 'bin/ssh'
    path.parent.mkdir()
    servers,grants,_ = SCENARIOS[scenario]
    replies = home/'replies'
    replies.mkdir()
    for i in range(servers):
        users = {f'guest-{i*grants+j:04d}':dict(upload_total=256,download_total=1024)
                 for j in range(grants)}
        data = dict(connections=[dict(id=f'flow-{i}-{j}', upload=128, download=512,
                    start='2026-01-01T00:00:00Z', metadata=dict(
                        network='tcp', sourceIP='198.51.100.77',user=f'guest-{i*grants+j%grants:04d}'))
                    for j in range(flow_count(i))])
        stats = dict(server_upload_total=256*grants, server_download_total=1024*grants,
                     uptime_seconds=1500, users=users)
        reply = dict(clash=dict(ok=dict(raw=json.dumps(data),wait_ms=1)),
                     stats=dict(ok=dict(raw='vpnctl-generation:\n'+json.dumps(stats),wait_ms=1)), mobile=None)
        (replies/str(i+1)).write_text(json.dumps(reply)+'\n')
    slow = 'if [ "$host" = 1 ]; then sleep 0.7; fi' if scenario == 'delayed' else ''
    path.write_text(f"""#!/bin/sh
for value do
  case "$value" in *@192.0.2.*) host=${{value##*.}};; esac
  last=$value
done
case "$last" in
 *VPNCTL_SWEEP_V1*)
   test -n "$host" || exit 1
   {slow}
   IFS= read -r reply <{shlex.quote(str(replies))}/"$host" || exit 1
   printf '%s\\n' "$reply" ;;
 *) exit 1 ;;
esac
""")
    path.chmod(0o700)


def prepare(binary, home, scenario):
    telemetry(home, scenario)
    epoch = int(os.getenv('PERF_EPOCH') or time.time())
    side = os.getenv('PERF_SEED')
    target = home / 'inventory.db'
    if side:
        # Only the disposable guest runs paired jobs. All are serialized by
        # the same machine lock, including both halves of the comparison.
        if not Path('/run/first-action-lab').is_file() or side not in ('first','second'):
            raise ValueError('unexpected paired inventory request')
        seed = Path(__file__).with_name('.inventory-seed.db')
    if side == 'second':
        seed.replace(target)
        ids = [f'lab-{i:03d}' for i in range(SCENARIOS[scenario][0])]
    else:
        # SQL migrations and generated history are fixture setup. The real
        # application receives a closed file, with its normal sync settings.
        source = sqlite3.connect(':memory:')
        try:
            schema(source, scenario == 'legacy')
            ids = fill(source, scenario, epoch)
            out = sqlite3.connect(target)
            try:
                source.backup(out)
            finally:
                out.close()
        finally:
            source.close()
        if side == 'first':
            shutil.copyfile(target, seed)
    with target.open('rb') as f:
        return ids, hashlib.file_digest(f, 'sha256').hexdigest()


def check_scores(body, ids):
    # The final RTT in each sample changes p95 without changing its median
    # or jitter. The 24 h and 7 d scores differ, including on the small fleet.
    rows = re.findall(rb'<tr data-quality-server="([^"]+)"[^>]*>(.*?)</tr>',body,re.S)
    if len(rows)!=len(ids) or {key for key,_ in rows}!={s.encode() for s in ids}:
        raise ValueError('missing or repeated server in the rankings')
    for sid,row in rows:
        i = int(sid.rsplit(b'-',1)[1])%3
        values = [int(n) for n in re.findall(rb'>(\d+)/100<',row)]
        latency = re.findall(rb'>(\d+) ms<',row)
        if values != [100-i,95-i,100] or latency != [str(DAY_P95[i]).encode()]:
            raise ValueError(f'incorrect day/week/SSH scores or p95: {sid} {values} {latency}')


def check_flows(body, ids, fresh, flows):
    rows = re.findall(rb'<td><a class="ed-grid__id" href="/admin/servers/([^"]+)"(.*?)</tr>', body, re.S)
    if len(rows) != len(ids) or {sid for sid, _ in rows} != {s.encode() for s in ids}:
        raise ValueError('missing or repeated fleet row')
    observed = []
    for sid, row in rows:
        found = re.search(rb'</td><td><b>(\d+)</b></td><td class="num">', row)
        if found:
            n = int(found[1])
            if n != flow_count(int(sid.rsplit(b'-', 1)[1])):
                raise ValueError(f'wrong live data for {sid!r}')
            observed.append(n)
    if len(observed) != fresh or flows != ([sum(observed)] if observed else []):
        raise ValueError('fleet observations disagree with the live total')


def overview(body, ids, grants):
    def values(pattern):
        return [int(n) for n in re.findall(pattern, body)]
    count = len(ids)
    totals = values(rb'class="ed-sumbar__stat"><b>(\d+)</b>')
    qualities = re.findall(rb'data-quality-server="([^"]+)"', body)
    fresh = values(rb'data-fresh-nodes="(\d+)"')
    eligible = values(rb'data-total-nodes="(\d+)"')
    flows = values(rb'data-total-nodes="\d+"><b>(\d+)</b>')
    if totals[:4] != [count, count * grants, count * grants, 2]:
        raise ValueError(f'incorrect server, user, grant or protocol totals {totals[:4]}')
    check_scores(body, ids)
    if (body.count(b'title="sing-box 1.14.10"')!=count
            or body.count(b'837.9 MiB')<count or body.count(b'complete coverage')<count):
        raise ValueError('incomplete kernel versions or 24-hour NIC deltas')
    paths = re.findall(rb'data-path-server="([^"]+)"', body)
    if (sorted(paths) != sorted(qualities)
            or body.count(b'data-client-transfer="client_verified"') != 2 * count
            or body.count(b'data-path-status="available"') != 2 * count
            or values(rb'data-server-grant-count="(\d+)"') != [grants] * (2 * count)
            or b'lab-inventory-ready' not in body):
        raise ValueError('service paths, grants or alert panel incomplete')
    if eligible != [count] or len(fresh) != 1 or not body.rstrip().endswith(b'</html>'):
        raise ValueError(f'incomplete overview: {eligible=} {fresh=}')
    check_flows(body, ids, fresh[0], flows)
    return fresh[0]


def changed_inventory(home, number, ids):
    # Exercise an operator edit after the first complete response. Replaying
    # the earlier HTML or the old data snapshot must fail this check.
    db = sqlite3.connect(home/'inventory.db', timeout=5)
    try:
        with db:
            db.execute("DELETE FROM service_path_states WHERE server_id=?", (ids[-1],))
            db.execute("UPDATE admin_alerts SET summary='lab-inventory-changed' WHERE summary='lab-inventory-ready'")
            db.execute("DELETE FROM grants WHERE user_id='guest-0000'")
    finally:
        db.close()
    updated = request(number, '/admin/overview')
    if (b'lab-inventory-changed' not in updated or b'lab-inventory-ready' in updated
            or updated.count(b'data-path-status="unknown"') != 2
            or updated.count(b'data-server-grant-count="3"') != 2):
        raise ValueError('stale path, grant or alert after a database edit')
    for path in ['/admin/activity','/admin/live']:
        other = request(number,path)
        if not other.rstrip().endswith(b'</html>') or ids[0].encode() not in other:
            raise ValueError('missing data on '+path)


def observe(binary, home, scenario, ctx, cold, log, idle):
    ids, seed_hash = ctx
    number = port()
    env = app_env(home)
    env.update(PATH=str(home / 'bin') + ':' + env['PATH'], VPNCTLD_DEPLOY_KEY=str(home/'deploy-key'),
               VPNCTLD_BACKUP_DIR=str(home/'backups'), VPNCTLD_NODE_LOCK_DIR=str(home/'locks'))
    args = ['--db', home / 'inventory.db', '--addr', f'127.0.0.1:{number}']
    with launch(binary, args, env, log, cold) as (proc, start, group):
        health = until(proc, lambda: json.loads(request(number, '/api/v1/health')))
        ready = clock()
        if health['status'] != 'ok' or not health['build'] or health['build'] == 'unknown':
            raise ValueError('health did not return build information')
        first = None
        attempts = 0
        while True:
            page = request(number, '/admin/overview', timeout=30)
            end = clock()
            used = cpu(group)
            attempts += 1
            if os.getenv('PERF_DEBUG'):
                (home / 'overview.html').write_bytes(page)
            fresh = overview(page, ids, SCENARIOS[scenario][1])
            if first is None:
                first = (round((end-start)/1e6, 3), fresh)
            if fresh == len(ids):
                break
            if ms(start) > 12000:
                raise TimeoutError(f'{fresh}/{len(ids)} nodes reported fresh telemetry')
            time.sleep(.015)
        result = dict(build=health['build'], ready_ms=round((ready-start)/1e6, 3),
                      action_ms=round((end-ready)/1e6, 3), total_ms=round((end-start)/1e6, 3),
                      initial_page_ms=first[0], first_fresh=first[1], first_cpu_ms=used,
                      servers=len(ids), attempts=attempts, fresh=fresh, page_bytes=len(page),
                      initial_db_sha256=seed_hash)
        result.update(resources(group, idle))
        then = clock()
        page = request(number, '/admin/overview')
        result['reload_ms'] = ms(then)
        if overview(page, ids, SCENARIOS[scenario][1]) != len(ids):
            raise ValueError('telemetry was lost after initial load')
        # The operational page does not display the byte-counter table.
        # Independently verify the background work before calling startup complete.
        db = sqlite3.connect(home/'inventory.db',timeout=5)
        try:
            actual = db.execute('SELECT count(*) FROM vpn_user_counter_baselines').fetchone()[0]
            if actual != len(ids)*SCENARIOS[scenario][1]:
                raise ValueError(f'incomplete byte counters: {actual}')
            result['counters']=actual
        finally:
            db.close()
        if scenario == 'delayed' and not cold:
            changed_inventory(home,number,ids)
            result['mutation_checked'] = True
        proc.terminate()
        if proc.wait(timeout=8) != 0:
            raise ValueError('daemon did not stop cleanly')
        if scenario == 'legacy':
            db = sqlite3.connect(home/'inventory.db')
            try:
                migrated = dict(db.execute('SELECT version,checksum FROM _sqlx_migrations WHERE success'))
                for file in MIGRATIONS.glob('*.sql'):
                    version = int(file.stem.split('_',1)[0])
                    if migrated.get(version) != hashlib.sha384(file.read_bytes()).digest():
                        raise ValueError('incomplete migration')
                result['migrated_to'] = max(migrated)
            finally:
                db.close()
        return result
