"""Separate check for work still outstanding when the first complete page arrives.

Use unique deltas on restart. Old counters and double application can otherwise
pass a check that only counts rows. A snapshot reads all totals at one instant.
The ordinary first-page measurements do not touch the running database.
"""
from collections import Counter
from contextlib import closing
import json
import sqlite3
import time

from measure import app_env, cpu, launch, ms, port, request, resources, until
import vpnctl


def prepare(binary, home, scenario):
    return vpnctl.prepare(binary, home, scenario.removeprefix('counters-'))


def expected(home, ids, grants, repeat):
    users, servers, sessions, flows = set(), set(), set(), Counter()
    uptime = 1511 if repeat else 1500
    for i, sid in enumerate(ids):
        reply = home/'replies'/str(i+1)
        raw = json.loads(reply.read_text())
        marker, stats = raw['stats']['ok']['raw'].split('\n')
        tick = json.loads(stats)
        count = vpnctl.flow_count(i)
        flows[sid, None, 0, 0, count] = 1 + repeat
        upload = download = 0
        for j in range(grants):
            index = i*grants+j
            uid = f'guest-{index:04d}'
            if j < count:
                sessions.add((sid, uid, 1))
                flows[sid, uid, 0, 0, 1] = 1 + repeat
            value = tick['users'][uid]
            if repeat:
                up, down = 37+index, 83+2*index
                value['upload_total'] += up
                value['download_total'] += down
                flows[sid, uid, up, down, 0] = 1
            users.add((sid, uid, value['upload_total'], value['download_total']))
            upload += value['upload_total']
            download += value['download_total']
        servers.add((sid, upload, download, uptime))
        if repeat:
            tick.update(uptime_seconds=uptime, server_upload_total=upload, server_download_total=download)
            raw['stats']['ok']['raw'] = marker+'\n'+json.dumps(tick)
            reply.write_text(json.dumps(raw)+'\n')
    totals = (len(servers), len(users), sum(u[2] for u in users), sum(u[3] for u in users),
              len(sessions), flows.total(), sum(r[2]*n for r,n in flows.items()),
              sum(r[3]*n for r,n in flows.items()))
    return uptime, totals, servers, users, sessions, flows


def snapshot(db, uptime):
    return db.execute("""SELECT
        (SELECT count(*) FROM vpn_server_counter_baselines WHERE uptime_seconds=?),
        (SELECT count(*) FROM vpn_user_counter_baselines),
        (SELECT coalesce(sum(upload_total),0) FROM vpn_user_counter_baselines),
        (SELECT coalesce(sum(download_total),0) FROM vpn_user_counter_baselines),
        (SELECT count(*) FROM vpn_user_sessions),
        (SELECT count(*) FROM vpn_connection_stats),
        (SELECT coalesce(sum(upload_bytes),0) FROM vpn_connection_stats),
        (SELECT coalesce(sum(download_bytes),0) FROM vpn_connection_stats)""", (uptime,)).fetchone()


def verify(db, state):
    uptime, totals, servers, users, sessions, flows = state
    if snapshot(db, uptime) != totals:
        raise ValueError('incomplete persisted telemetry')
    for sql, wanted in (
            ('server_id,upload_total,download_total,uptime_seconds FROM vpn_server_counter_baselines', servers),
            ('server_id,user_id,upload_total,download_total FROM vpn_user_counter_baselines', users),
            ('server_id,user_id,conn_count_peak FROM vpn_user_sessions', sessions),
            ('server_id,user_id,upload_bytes,download_bytes,active_connections FROM vpn_connection_stats', flows)):
        if Counter(db.execute('SELECT '+sql)) != Counter(wanted):
            raise ValueError('incorrect attribution in '+sql.split()[-1])


def observe(binary, home, scenario, ctx, cold, log, idle):
    ids, seed = ctx
    grants = vpnctl.SCENARIOS[scenario.removeprefix('counters-')][1]
    state = expected(home, ids, grants, not cold)
    uptime, target = state[:2]
    number = port()
    env = app_env(home)
    env.update(PATH=str(home/'bin')+':'+env['PATH'], VPNCTLD_DEPLOY_KEY=str(home/'deploy-key'),
               VPNCTLD_BACKUP_DIR=str(home/'backups'), VPNCTLD_NODE_LOCK_DIR=str(home/'locks'))
    db_path = home/'inventory.db'
    args = ['--db', db_path, '--addr', f'127.0.0.1:{number}']
    with launch(binary, args, env, log, cold) as (proc, start, group):
        health = until(proc, lambda: json.loads(request(number, '/api/v1/health')))
        ready = ms(start)
        if health['status'] != 'ok':
            raise ValueError('daemon not ready')
        with closing(sqlite3.connect(db_path.as_uri()+'?mode=ro', uri=True, timeout=3)) as db:
            pages = []
            while ms(start) < 14000:
                body = request(number, '/admin/overview', timeout=20)
                page_end = ms(start)
                values = snapshot(db, uptime)
                observed = ms(start)
                fresh = vpnctl.overview(body, ids, grants)
                pages.append(dict(ms=page_end, fresh=fresh, values=values, observed_ms=observed))
                if fresh == len(ids):
                    break
                time.sleep(.015)
            else:
                raise TimeoutError('missing current telemetry on overview')
            while values != target and ms(start)-page_end < 5000:
                time.sleep(.001)
                values = snapshot(db, uptime)
                observed = ms(start)
            if values != target:
                raise TimeoutError('missing committed counters')
            data = dict(ready_ms=ready, action_ms=round(observed-ready,3), total_ms=observed,
                        answered_ms=page_end, commit_gap_ms=round(observed-page_end,3),
                        first_cpu_ms=cpu(group), pages=pages, first_fresh=pages[0]['fresh'],
                        attempts=len(pages), initial_page_ms=pages[0]['ms'], servers=len(ids),
                        fresh=fresh, counters=len(state[3]), target=target, build=health['build'],
                        initial_db_sha256=seed, **resources(group,idle))
            verify(db, state)
            if vpnctl.overview(request(number, '/admin/overview'), ids, grants) != len(ids):
                raise ValueError('lost telemetry after counter update')
        proc.terminate()
        if proc.wait(timeout=10) != 0:
            raise ValueError('daemon did not stop cleanly')
    with closing(sqlite3.connect(db_path.as_uri()+'?mode=ro', uri=True, timeout=3)) as db:
        verify(db, state)
    return data
