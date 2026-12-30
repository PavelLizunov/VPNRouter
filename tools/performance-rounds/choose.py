"""Choose from reviewable patches. A repeat or an ablation never counts as a new idea."""
from itertools import combinations
from statistics import median
from report import verdict_text


REJECTED = ('loss', 'incorrect', 'discard', 'tradeoff')
VALIDATION = ('confirmation', 'holdout', 'idle', 'after-idle', 'second-source', 'counters')


def compatible(items):
    names = {item['name'] for item in items}
    return all(not names.intersection(item.get('excludes', [])) for item in items)


def blocked(item, previous):
    # Match the stable idea, not just the diff hash. Editing context lines
    # should not bring a disproven approach back into the queue.
    for old in reversed(previous):
        if old['type']=='counterexample' and (old['name']==item['name'] or
                old['edit']==item.get('edit')):
            return old['reason']
        if old['type'] != 'experiment':
            continue
        if old.get('status') == 'revert' and old.get('commit') in item.get('revisits', []):
            return old['description']
        if (old.get('stage') in ('single', *VALIDATION) and old.get('against') == 'base'
                and '+' not in old.get('name', '')
                and (old.get('name') == item['name'] or item.get('patch') in old.get('patches', [])
                     or item.get('edit') in old.get('edits', []))
                and old.get('decision') in REJECTED):
            return old['asi']
    return None


def blocked_group(group, leader, previous):
    """A bad interaction rejects the combination, never either part in isolation."""
    names = {h['name'] for h in group}
    edits = {h['edit'] for h in group if 'edit' in h}
    for old in reversed(previous):
        if old.get('type')!='experiment' or old.get('decision') not in REJECTED:
            continue
        reference = old.get('against')
        stage = old.get('stage')
        if not ((stage=='combination' and reference==leader) or
                (stage in VALIDATION and reference in (leader,'base'))):
            continue
        if (names==set(old['name'].split('+')) or
                (len(edits)==len(group) and edits==set(old.get('edits',[])))):
            return f"{old['name']} / {reference} — {old['asi']}"
    return None


def typical(result, key, side='a'):
    values = [g[key][side]['median'] for g in result['groups'].values() if key in g]
    return median(values) if values else 0


def choose(items, history):
    if not history:
        return items[0], 'Первая гипотеза из профиля приложения'
    last, result = history[-1]
    # User input time in the voice fixture is imposed, not a CPU bottleneck.
    ready = typical(result,'ready_ms','b')
    action = typical(result,'after_speech_ms','b') or typical(result,'action_ms','b')
    lag = max(0, typical(result,'settled_ms','b') - typical(result,'total_ms','b'))
    delay = dict(ready=ready, action=action, settled=lag)
    label = 'после фразы' if 'after_speech_ms' in result['metrics'] else 'от готовности до ответа'
    text = (f"{last['name']} — {verdict_text(result)}. "
            f"До готовности {ready:.1f} мс, {label} {action:.1f} мс")
    if lag:
        text += f", ещё {lag:.1f} мс до подтверждения"
    recording = next((h for h in items if h.get('gate')=='immediate'), None)
    if recording:
        return recording, text + '. Проверить потерю начала записи до отбора ускорений'
    # Prefer a bounded trigger when both load policies can be tried. The
    # unconditional trigger can allocate extra memory after a long idle.
    both = max((h for h in items if h.get('family')=='both-inputs'),
               key=lambda h:h.get('startup_only',False),default=None)
    if both and any('second-source' in r['risks'] for _,r in history):
        return both, (text + '. Ускорение микрофона ухудшило первый ответ на системном звуке. '
                      'Проверить общую подготовку модели для обоих источников.')
    # Compare opposite scheduling choices on the same model implementation.
    for candidate,measured in history:
        if candidate.get('family')!='during-speech' or measured['decision']!='signal':
            continue
        alternative = next((h for h in items if h.get('source') and h['source']==candidate.get('source')
                            and h['name'] in candidate.get('excludes',[]) and h.get('model')),None)
        if alternative:
            ms = typical(measured,'after_speech_ms','b')
            return alternative, (text+f". При подготовке модели во время записи после фразы осталось {ms:.1f} мс. "
                                 'Проверить цену другой очередности загрузки для старта и памяти')
    # A full self-contained image can spend a substantial part of its size on
    # unused framework code. Compare the smaller alternative before bundling.
    reachable = next((h for h in items if h.get('family')=='reachable'),None)
    if reachable:
        for item,measured in history:
            if (item['name'] in reachable.get('excludes',[]) and measured['decision']=='signal'
                    and measured['installed_change'] > .2*measured['installed_bytes'][0]):
                size = measured['installed_change']/2**20
                return reachable,(text+f". У {item['name']} установка выросла на {size:.1f} МиБ. "
                                  'Проверить сборку только вызываемого кода зависимостей')
    # Readiness is different for the three apps. Use the last completed
    # comparison to choose between moving work, removing it and reducing it.
    retry = next((h for h in items if h.get('family')=='snapshot'),None)
    if retry:
        for name,g in sorted(result['groups'].items(),key=lambda pair:
                pair[1].get('servers',{}).get('b',{}).get('median',0),reverse=True):
            if 'attempts' in g and g['attempts']['b']['maximum']>1:
                fresh = g['first_fresh']['b']['median']
                count = g['servers']['b']['median']
                return retry, (text + f'. Были повторные чтения {name}. При первом чтении свежие данные '
                               f'у {fresh:g} из {count:g} по медиане. '
                               'Проверить, можно ли избежать повторного чтения страницы')
    # Look at the small inventory independently. The larger one can dominate
    # the absolute dashboard time even when startup is most of the small wait.
    startup = next((h for h in items if h['lane']=='ready'),None)
    if startup and len(history)>=3 and not any(h['lane']=='ready' for h,_ in history):
        for name,g in result['groups'].items():
            if ('attempts' in g and g['servers']['b']['median']<10
                    and g['ready_ms']['b']['median']>.5*g['total_ms']['b']['median']):
                return startup,(text+f'. В {name} более половины времени до полной сводки '
                                'уходит на запуск службы. Проверить работу до открытия порта')
    # The last possible read can still be stale. Try reducing the cost of
    # gathering fresh observations without changing the pool or the network.
    sweep = next((h for h in items if h.get('family')=='sweep'),None)
    if sweep and any(h.get('family')=='snapshot' for h,_ in history):
        for name,g in result['groups'].items():
            if ('attempts' in g and g['servers']['b']['median']>=30
                    and g['attempts']['b']['median']>1):
                fresh = g['first_fresh']['b']['median']
                count = g['servers']['b']['median']
                return sweep,(text+f'. В {name} на первой странице свежие показатели у {fresh:g} '
                              f'из {count:g} узлов. Проверить задержку на стороне сбора данных')
    model = typical(result,'model_ms','b')
    if both and both.get('startup_only') and model > ready:
        return both, (text + f'. До передачи вопроса после фразы проходит {model:.1f} мс. '
                      'Проверить подготовку обоих входов только до срабатывания таймера.')
    overlap = next((h for h in items if h.get('family')=='during-speech'),None)
    if overlap and model > ready:
        return overlap, (text + f'. От конца речи до передачи вопроса проходит {model:.1f} мс. '
                         'Проверить загрузку во время записи и убедиться, что начало звука осталось целым')
    panel = next((h for h in items if h.get('family')=='panel'),None)
    if panel:
        start = typical(result,'dispatch_ms','b')-typical(result,'socket_ms','b')
        press = typical(result,'press_to_pcm_ms','b')
        if start > max(press,40):
            return panel,(text + f'. До доступной кнопки с запуска панели ещё {start:.1f} мс, '
                          f'от нажатия до звука {press:.1f} мс. Проверить подключение панели к службе')
    alternatives = [item for item in items if not compatible([last,item])]
    if alternatives and (result['decision']!='noise' or result.get('earlier_confirmation')
                         or result['installed_change'] > 1024*1024):
        return alternatives[0], text + '. Проверить другой способ устранить эту же работу'
    # A slow refresh with fresh telemetry isolates database/rendering costs
    # from the race against the first sweep. Try removing work before just
    # tuning how many independent queries we run at a time.
    refresh = max((g['reload_ms']['b']['median'] for g in result['groups'].values()
                   if 'reload_ms' in g and g['servers']['b']['median']>=30), default=0)
    window = next((h for h in items if h.get('family') in
                   ('quality-window','nic-packet','overview-reads')),None)
    if refresh > 120 and window:
        return window,(text + f'. Повторное чтение с готовыми данными занимает до {refresh:.1f} мс '
                       'по медианам большой базы. Проверить стоимость отчётов и передачи строк')
    # Look at both parts. If early attempts on one part did not help, switch
    # parts before spending the rest of the budget there.
    misses = {lane:sum(h['lane']==lane and r['decision']!='signal' for h,r in history[-3:])
              for lane in delay}
    def score(item):
        lane = item['lane']
        return delay[lane] / (1 + misses[lane])
    selected = max(items, key=score)
    return selected, text + '. Приоритет по оставшемуся времени и последним неудачным попыткам'


def ranking(result):
    # Lower is better. The final decision always uses a separate comparison.
    x = result['metrics']
    time = x.get('wait_ms', x['total_ms'])['pct']
    ready = x['ready_ms']['pct']
    cpu = max(0,x['cpu_ms']['pct'])
    memory = max(0,x['rss_kib']['pct'])
    status = x['settled_ms']['pct'] if 'settled_ms' in x else 0
    added = 100*max(0,result['installed_change']) / max(1,result['installed_bytes'][0])
    return .75*time + .25*ready + .15*cpu + .1*memory + .10*status + .05*added


def adds_value(result):
    return result['decision']=='signal' or result.get('earlier_confirmation',False)


def paired_reads(history):
    """A faster query can require more work if it races the first sweep.

    Only revisit it as part of a *new* pair when a measured alternative
    actually reduces the number of reads. Never retry a rejected single.
    """
    faster, fresher = [], []
    for item, result in history:
        fleet = [g for g in result['groups'].values()
                 if 'attempts' in g and 'reload_ms' in g and g['servers']['b']['median']>=30]
        if not fleet:
            continue
        if (result['decision']=='tradeoff'
                and all(g['attempts']['interval'] and g['attempts']['interval'][0]>0
                        and g['reload_ms']['interval'] and g['reload_ms']['interval'][1]<0
                        and g['reload_ms']['pct']<=-10 for g in fleet)):
            faster.append((median(g['reload_ms']['paired'] for g in fleet),item))
        if (item.get('family') in ('snapshot','sweep') and result['decision'] in ('signal','noise')
                and any(g['attempts']['paired']<0 and g['first_fresh']['paired']>0 for g in fleet)):
            fresher.append(item)
    for _, item in sorted(faster,key=lambda rec:rec[0]):
        for snapshot in fresher:
            if compatible([item,snapshot]):
                yield [item,snapshot]


def complementary_reads(history):
    # Two different mechanisms can jointly eliminate the last page reload
    # even if neither of them reached the last node by itself.
    snapshots = []
    sweeps = []
    for item,result in history:
        if result['decision'] not in ('signal','noise'):
            continue
        improved = {name for name,g in result['groups'].items() if 'attempts' in g
                    and g['servers']['b']['median']>=30 and g['first_fresh']['paired']>0
                    and g['attempts']['a']['median']>1}
        if improved and item.get('family')=='snapshot':
            snapshots.append((item,improved))
        if improved and item.get('family')=='sweep':
            sweeps.append((item,improved))
    for a,left in snapshots:
        for b,right in sweeps:
            if left & right:
                yield [a,b]


def combination_reason(name, history):
    parts = set(name.split('+'))
    for snapshot,sweep in complementary_reads(history):
        if parts=={snapshot['name'],sweep['name']}:
            return ('Перенос чтения и изменение сбора данных по отдельности увеличили число '
                    'свежих строк. Проверить, хватит ли их вместе для полной сводки с первого чтения.')
    for fast, fresh in paired_reads(history):
        if parts=={fast['name'],fresh['name']}:
            return (f"{fast['name']} быстрее обновляет готовую сводку, но при запуске нужны "
                    f"лишние чтения. {fresh['name']} уменьшает число чтений. Проверить, "
                    "окупится ли первый вариант в этом сочетании по времени и затратам CPU.")
    return 'Проверка совместного эффекта относительно лидера'


def prune(best, evaluate, valid=lambda subset: True, *, batch=None, allowed=lambda subset: True):
    """Test each removal. Return None if a rejected subset prevents justification."""
    while '+' in best:
        members = best.split('+')
        removable = []
        subsets = ['+'.join(c for c in members if c!=part) for part in members]
        jobs = [(best,'ablation',subset,'Проверка необходимости '+part)
                for subset,part in zip(subsets,members)]
        results = batch(jobs) if batch else [evaluate(*job) for job in jobs]
        refused = False
        for subset,result in zip(subsets,results,strict=True):
            if adds_value(result):
                continue
            if not allowed(subset):
                refused = True
            elif valid(subset):
                removable.append((ranking(result),subset))
        if not removable:
            return None if refused else best
        best = max(removable)[1]
    return best


def bundles(history, applicable=lambda names: True, allowed=lambda group, leader: True):
    eligible = sorted(((h,r) for h,r in history if r['decision'] in ('signal','noise')),
                      key=lambda pair: (pair[1]['decision']!='signal', ranking(pair[1])))
    if not eligible:
        return None, []
    first = eligible[0][0]
    # Include a cross-phase pair and a triple. Two changes that duplicate the
    # leader's work can still be useful together without the leader.
    others = [h for h,r in eligible[1:] if compatible([first,h])]
    def names(group):
        return '+'.join(sorted(h['name'] for h in group))
    candidates = []
    tried = set()
    def propose(groups):
        for group in groups:
            name = names(group)
            if name in tried or not compatible(group):
                continue
            tried.add(name)
            if allowed(group,first['name']) and applicable(name.split('+')):
                candidates.append(name)
                return True
        return False
    propose([first,h] for h in others)
    propose([first,h] for h in others if h['lane']!=first['lane'])
    propose([first,h] for h in others if h['lane']=='settled')
    propose([first,a,b] for a,b in combinations(others,2))
    runners = [h for h,_ in eligible[1:]]
    propose(combinations(runners,2))
    propose(complementary_reads(history))
    propose(paired_reads(history))
    while len(candidates)<3 and propose([first,h] for h in others):
        pass
    return first['name'], candidates
