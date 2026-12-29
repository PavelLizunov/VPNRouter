"""Within-pair changes (B relative to A). Lower is better."""
from math import ceil, comb
from statistics import median

FIELDS = ('ready_ms', 'action_ms', 'total_ms', 'first_cpu_ms', 'cpu_ms', 'rss_kib',
          'sum_hwm_kib', 'cgroup_peak_kib', 'idle_cpu_ms', 'idle_rss_kib',
          'initial_page_ms', 'reload_ms', 'settled_ms', 'after_speech_ms', 'audio_ms',
          'question_ms', 'model_ms', 'socket_ms', 'dispatch_ms', 'capture_ms',
          'wait_ms', 'icon_ms', 'press_to_pcm_ms', 'play_ms', 'accepted_ms',
          'idle_peak_kib', 'pre_cpu_ms', 'pre_idle_cpu_ms', 'pre_idle_ms', 'pre_rss_kib',
          'pre_idle_rss_kib', 'pre_idle_peak_kib', 'attempts', 'first_fresh', 'servers',
          'settled_cpu_ms', 'settled_rss_kib', 'post_cpu_ms','idle_ms')


def stats(values):
    mid = median(values)
    return dict(median=round(mid, 3), mad=round(median(abs(x-mid) for x in values), 3),
                p95=sorted(values)[ceil(.95*len(values))-1], maximum=max(values))


def interval(changes):
    # Distribution-free sign interval for the paired median, >= 90% coverage.
    # Never turn half a dozen noisy trials into independent cold + warm votes.
    n = len(changes)
    k = -1
    while 2 * sum(comb(n, i) for i in range(k+2)) / 2**n <= .10:
        k += 1
    if k < 0:
        return None
    ordered = sorted(changes)
    return [round(ordered[k], 3), round(ordered[-1-k], 3)]


def paired(a, b):
    changes = [y-x for x, y in zip(a, b, strict=True)]
    diff = median(changes)
    base = median(a)
    return dict(a=stats(a), b=stats(b), paired=round(diff, 3),
                pct=round(100*diff/base, 3) if base else None,
                interval=interval(changes), faster=sum(x<0 for x in changes))


def compare(pairs, scenarios, sizes):
    keys = {(p['scenario'],p['index']) for p in pairs}
    if (not scenarios or not pairs or len(set(scenarios)) != len(scenarios)
            or len(keys) != len(pairs)
            or keys != {(s,i) for s in scenarios for i in range(len(pairs)//len(scenarios))}):
        raise ValueError('measurements must include every paired scenario exactly once per index')
    groups = {}
    for scenario in scenarios:
        rows = [p for p in pairs if p['scenario'] == scenario]
        for start in ('cold', 'repeat'):
            def measurements(side):
                return [next(m for m in p[side] if m['start'] == start) for p in rows]
            a, b = measurements('a'), measurements('b')
            groups[scenario+'/'+start] = {
                key: paired([m[key] for m in a], [m[key] for m in b])
                for key in FIELDS if all(key in m for m in a+b)}
    def score(key):
        windows = [g[key] for g in groups.values()]
        diffs = [sum((next(m[key] for m in row['b'] if m['start'] == start)
                      - next(m[key] for m in row['a'] if m['start'] == start))
                     / max(groups[sc+'/'+start][key]['a']['median'], .1)
                     for sc in scenarios for row in pairs if row['scenario']==sc and row['index']==i
                     for start in ('cold', 'repeat')) * 100/len(windows)
                 for i in range(len(pairs)//len(scenarios))]
        return dict(pct=round(median(diffs), 3), interval=interval(diffs))
    metrics = {k:score(k) for k in FIELDS if all(k in g for g in groups.values())}
    # Screening only. Retention requires a new comparison, a leave-one-out
    # run and held-out scenarios. A faster marker alone never wins.
    verdict = 'noise'
    primary = 'wait_ms' if 'wait_ms' in metrics else 'total_ms'
    total = metrics[primary]
    bound = total['interval']
    if bound and bound[1] < 0 and total['pct'] <= -2:
        verdict = 'signal'
    elif bound and bound[0] > 0 and total['pct'] >= 2:
        verdict = 'loss'
    risk = []
    for key, limit in [('ready_ms',5), ('action_ms',5), ('after_speech_ms',5),
                       ('reload_ms',5), ('initial_page_ms',5), ('settled_ms',5),
                       ('first_cpu_ms',10), ('cpu_ms',10), ('rss_kib',10),
                       ('cgroup_peak_kib',10), ('idle_rss_kib',10), ('pre_idle_rss_kib',10)]:
        if key not in metrics:
            continue
        metric = metrics[key]
        if metric['interval'] and metric['interval'][0] > 0 and metric['pct'] > limit:
            risk.append(key)
    for key in ('idle_cpu_ms','pre_idle_cpu_ms'):
        window = 'pre_idle_ms' if key.startswith('pre_') else 'idle_ms'
        if window in metrics and min(g[window]['a']['median'] for g in groups.values())<5000:
            # Below one poll period this is a diagnostic sample only.
            continue
        metric = metrics.get(key)
        duration = median(g[window]['a']['median'] for g in groups.values()) if window in metrics else 0
        if (metric and metric['interval'] and metric['interval'][0]>0 and metric['pct']>20
                and median(g[key]['paired'] for g in groups.values())>max(2,duration/1000)):
            risk.append(key)
    tails = []
    for name, group in groups.items():
        metric = group[primary]
        if metric['interval'] and metric['interval'][0] > 0 and metric['pct'] > 5:
            risk.append(name)
        # Saving time before the button appears must not buy a slower first
        # click. Do not let a fast fleet or a warm launch mask the other case.
        for key in ('ready_ms','action_ms','after_speech_ms','press_to_pcm_ms'):
            part = group.get(key)
            if (part and part['interval'] and part['interval'][0] > 0
                    and part['paired'] > (5 if key=='press_to_pcm_ms' else 20)
                    and (part['pct'] or 0) > 10 and key not in risk):
                risk.append(name+'/'+key)
        # Even a very fast median cannot justify recurring long waits. Flag
        # isolated events for inspection, but do not call one outlier a loss.
        sc, start = name.split('/')
        base = metric['a']
        tolerance = max(base['median']*.25, 5*base['mad'], 25)
        stalled = []
        for p in pairs:
            if p['scenario'] != sc:
                continue
            a,b = (next(m[primary] for m in p[side] if m['start']==start) for side in 'ab')
            if b > base['p95'] and b > max(a,base['median'])+tolerance:
                stalled.append(p['index'])
        if stalled:
            tails.append(dict(group=name, count=len(stalled), indices=stalled))
        if len(stalled)>=2 and metric['b']['p95'] > base['p95']*1.2:
            risk.append(name+'/tail')
    if risk and verdict!='loss':
        verdict = 'tradeoff'
    # The app can keep the user waiting for a separate network check after
    # our request has succeeded. Keep this distinct from time to first byte.
    # Only use it to pick between otherwise comparable working combinations.
    earlier_confirmation = (
        verdict == 'noise' and 'settled_ms' in metrics
        and all(g['settled_ms']['interval'] and g['settled_ms']['interval'][1] <= -500
                and g[primary]['interval'][1] <= g[primary]['a']['median']*.05
                and g[primary]['pct'] <= 2 for g in groups.values()))
    return dict(decision=verdict, primary=primary, risks=risk, tails=tails, metrics=metrics, groups=groups,
                earlier_confirmation=earlier_confirmation, installed_bytes=sizes, installed_change=sizes[1]-sizes[0])
