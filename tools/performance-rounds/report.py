"""A readable view of the campaign. JSONL is always the source of truth."""
STAGES = {'single':'Отдельно', 'integration':'Сравнение версий',
          'combination':'Вместе', 'ablation':'Удаление', 'idle':'Простой', 'counters':'Сводка и запись в базу',
          'confirmation':'Подтверждение', 'holdout':'Отложенные данные','after-idle':'После ожидания',
          'second-source':'Второй вход', 'correctness':'Исправление ошибки первого вопроса'}
VERDICTS = {'signal':'ускорение', 'noise':'шум', 'loss':'проигрыш', 'tradeoff':'есть ухудшение'}
APPS = {'router':'VPNRouter','suflyor':'Суфлёр','vpnctl':'vpnctl'}
LABELS = {
    'cold':'первый запуск', 'repeat':'повторный запуск', 'small':'3 сервера', 'large':'80 серверов',
    'counters-small':'3 сервера, новые счётчики','counters-large':'80 серверов, новые счётчики',
    'desktop':'окно, 24 сервера', 'old':'старые настройки, 1 сервер', 'many':'128 серверов',
    'split':'раздельный режим, 7 серверов', 'history':'длинная история, 37 серверов',
    'pinned':'закреплённый микрофон', 'gigaam-old':'GigaAM, старые настройки',
    'omarchy':'панель Omarchy', 'omarchy-many':'панель со 120 записями',
    'omarchy-idle':'панель после 20 с простоя', 'tail':'повторяющиеся долгие запуски',
    'system-later':'системный звук через 4 с', 'second-source':'задержка на втором входе',
    'ready_ms':'до готовности', 'action_ms':'первое действие', 'after_speech_ms':'после фразы',
    'initial_page_ms':'первая страница', 'reload_ms':'обновление', 'settled_ms':'подтверждение',
    'press_to_pcm_ms':'от нажатия до звука', 'cpu_ms':'CPU', 'first_cpu_ms':'CPU до ответа',
    'rss_kib':'память', 'cgroup_peak_kib':'пик памяти', 'idle_cpu_ms':'CPU в простое',
    'idle_rss_kib':'память в простое', 'pre_idle_cpu_ms':'CPU до нажатия',
    'pre_idle_rss_kib':'память до нажатия',
}


def verdict_text(result):
    metric = result['metrics'][result['primary']]
    limits = metric['interval']
    if result['decision']=='noise':
        if not limits:
            return 'мало пар'
        if limits[0]>0 or limits[1]<0:
            return 'изменение меньше порога 2 %'
    return VERDICTS[result['decision']]


class Report:
    def __init__(self,path,project,base):
        self.path = path.with_suffix('.md')
        self.project = project
        self.title = f'# {APPS[project]} · {base[:12]}'
        self.rows = {}
        self.details = []

    def describe(self,key):
        labels = dict(LABELS, legacy='прежняя база, 12 серверов' if self.project=='vpnctl' else 'старые настройки')
        return ' · '.join(labels.get(part,part) for part in key.split('/'))

    def add(self,stage,name,against,result,reason):
        key = stage, name, against
        if key in self.rows:
            return
        primary = result['primary']
        metric = result['metrics'][primary]
        limits = metric['interval']
        interval = 'мало пар' if not limits else f'{limits[0]:+.1f}…{limits[1]:+.1f}'
        name_link = f"[{name}]({result['record']})" if result.get('record') else name
        worst = ', '.join(self.describe(risk) for risk in result['risks'])
        label = verdict_text(result) + (f' ({worst})' if worst else '')
        # Older receipts used the speech label in every project's decision note.
        if self.project!='suflyor':
            reason = reason.replace('первое действие без диктовки', 'от готовности до ответа')
        if result.get('earlier_confirmation'):
            label += ' по HTTP, раньше подтверждено подключение'
        reference = 'исходная версия' if against=='base' else against
        self.rows[key] = (f"| {STAGES[stage]} | {name_link} | {reference} | {metric['pct']:+.2f} | "
                          f"{interval} | {result['installed_change']/2**20:+.2f} | {label} |")
        tails = result.get('tails',[])
        if tails:
            events = ', '.join(self.describe(t['group']) + ' — ' + ', '.join(str(i+1) for i in t['indices']) for t in tails)
            reason += '\n\nДолгое ожидание в отдельных парах. ' + events
        installed = ' → '.join(f'{size/2**20:.2f}' for size in result['installed_bytes'])
        part = [f"### {STAGES[stage]} · {name} · сравнение с вариантом «{reference}»", '',
                f"Версия `{result['commit']}`. Пар на сценарий — {result['pairs']}. "
                f"Установка со всеми компонентами приложения — {installed} МиБ.", '',reason,'',
                f"Решение — {label}. Парное изменение {metric['pct']:+.2f} %, интервал {interval} %.", '',
                '| Запуск | До готовности | До ответа | Ожидание | Разброс | p95 ожидания | CPU | Память, МиБ | CPU простоя | Память простоя, МиБ |',
                '| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |']
        for scenario,group in result['groups'].items():
            def item(key,field='median',scale=1):
                if key not in group:
                    return '—'
                return ' → '.join(f'{group[key][side][field]/scale:.1f}' for side in 'ab')
            values = [self.describe(scenario),item('ready_ms'),item('total_ms'),item(primary),item(primary,'mad'),item(primary,'p95'),
                      item('cpu_ms'),item('rss_kib',scale=1024),
                      item('idle_cpu_ms'),item('idle_rss_kib',scale=1024)]
            part.append('| '+' | '.join(values)+' |')
        # A fast launch can conceal a slower first use. Put the measured
        # interaction and the whole group's peak beside each decision.
        fields = [('action_ms','После готовности'), ('press_to_pcm_ms','От нажатия до звука'),
                  ('icon_ms','Индикатор'), ('after_speech_ms','После фразы'),
                  ('pre_idle_cpu_ms','CPU до нажатия'), ('pre_idle_rss_kib','Память до нажатия, МиБ'),
                  ('initial_page_ms','Первая страница'), ('reload_ms','Обновление страницы'),
                  ('first_cpu_ms','CPU до ответа'), ('idle_ms','Длина простоя'),
                  ('cgroup_peak_kib','Пик группы, МиБ')]
        cols = [(key,title) for key,title in fields if key in result['metrics']]
        if cols:
            part.extend(['','| Запуск | '+' | '.join(title for _,title in cols)+' |',
                         '| --- |'+' ---: |'*len(cols)])
            for scenario,group in result['groups'].items():
                values = [' → '.join(f"{group[key][s]['median'] / (1024 if key.endswith('_kib') else 1):.1f}"
                                    for s in 'ab') for key,_ in cols]
                part.append('| '+' | '.join([self.describe(scenario),*values])+' |')
        if 'settled_ms' in result['metrics']:
            part.extend(['', 'От запуска до подтверждения подключения в окне, мс', ''])
            for scenario,group in result['groups'].items():
                values = ' → '.join(f"{group['settled_ms'][side]['median']:.1f}" for side in 'ab')
                part.append(f"* {self.describe(scenario)} — {values}")
        if 'first_fresh' in result['metrics']:
            part.extend(['', 'Медиана числа свежих узлов на первой странице и числа чтений до полной сводки', ''])
            for scenario,group in result['groups'].items():
                reads = ' → '.join(f"{group['first_fresh'][s]['median']:g} из {group['servers'][s]['median']:g}"
                                   f" ({group['attempts'][s]['median']:g})" for s in 'ab')
                part.append(f"* {self.describe(scenario)} — {reads}")
        self.details.extend(part+[''])
        self.save()

    def save(self,summary='Серия в работе. Окончательное решение ещё не принято.'):
        speech = self.project=='suflyor'
        deduction = 'Для ожидания вычитаем время диктовки и заданной паузы. ' if speech else ''
        duration = 'Время до ответа включает речь. ' if speech else ''
        lines = [self.title,'',summary,'',
                 'В таблице указано парное изменение времени ожидания. Минус означает ускорение. '
                 f'{deduction}'
                 'При удалении сравниваем полный набор с набором без одной правки. '
                 'Выигрыш полного набора говорит в пользу этой правки. Ссылки ведут на исходные замеры.','',
                 '| Этап | Вариант | С чем сравнили | Изменение, % | Интервал, % | Изменение установки, МиБ | Итог |',
                 '| --- | --- | --- | ---: | ---: | ---: | --- |',
                 *self.rows.values(),'','## По сценариям','',
                 f'Время в миллисекундах. Медиана до и после изменения. {duration}'
                 'CPU — сумма процессорного времени группы процессов. Память — сумма RSS, '
                 'пик группы включает файловый кэш. В сравнении времени используем парный интервал '
                 'для медианы с покрытием от 90 %. Для изменения вердикта нужны минимум 2 % '
                 'и интервал по одну сторону нуля. Итоговый выбор учитывает и возможные ухудшения. '
                 'Разброс указан как медиана абсолютных отклонений от медианы. '
                 'При количестве пар меньше двадцати p95 совпадает с максимумом.','',*self.details]
        tmp = self.path.with_suffix('.md.tmp')
        tmp.write_text('\n'.join(lines),encoding='utf-8')
        tmp.replace(self.path)
