"""Process-tree measurements on a dedicated Linux guest with delegated cgroup v2."""
import contextlib
import http.client
import json
import os
from pathlib import Path
import signal
import socket
import subprocess
import tempfile
import time

clock = time.perf_counter_ns


def ms(origin):
    return round((clock() - origin) / 1e6, 3)


def size(directory):
    return sum(p.stat().st_size for p in directory.rglob('*') if p.is_file() and not p.is_symlink())


def port():
    with socket.socket() as s:
        s.bind(('127.0.0.1', 0))
        return s.getsockname()[1]


def request(number, path, *, address='127.0.0.1', data=None, timeout=15, headers=None):
    conn = http.client.HTTPConnection(address, number, timeout=timeout)
    try:
        conn.request('GET' if data is None else 'POST', path, body=data, headers=headers or {})
        response = conn.getresponse()
        body = response.read()
        if response.status != 200:
            raise RuntimeError(f'{path}: {response.status} ({len(body)} bytes)')
        return body
    finally:
        conn.close()


def until(process, action, seconds=15, interval=.002):
    end = time.monotonic() + seconds
    last = None
    while time.monotonic() < end:
        if process.poll() is not None:
            raise RuntimeError(f'process exited ({process.returncode}) before readiness')
        try:
            value = action()
            if value:
                return value
        except (OSError, http.client.HTTPException) as error:
            last = error
        time.sleep(interval)
    raise TimeoutError(f'no usable response after {seconds}s') from last


def app_env(home):
    runtime = home / 'run'
    runtime.mkdir(exist_ok=True, mode=0o700)
    return dict(HOME=str(home), XDG_CONFIG_HOME=str(home / '.config'),
                XDG_DATA_HOME=str(home / '.local/share'), XDG_CACHE_HOME=str(home / '.cache'),
                XDG_RUNTIME_DIR=str(runtime), PATH='/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin',
                LANG='C.UTF-8', TZ='UTC')


def cpu(group):
    return int((group / 'cpu.stat').read_text().split()[1]) / 1000


def memory(group):
    rss = peak = 0
    for pid in (group / 'cgroup.procs').read_text().splitlines():
        try:
            for line in Path('/proc', pid, 'status').read_text().splitlines():
                if line.startswith('VmRSS:'):
                    rss += int(line.split()[1])
                if line.startswith('VmHWM:'):
                    peak += int(line.split()[1])
        except ProcessLookupError:
            pass
        except FileNotFoundError:
            pass
    return dict(rss_kib=rss, sum_hwm_kib=peak,
                cgroup_peak_kib=int((group / 'memory.peak').read_text()) // 1024)


@contextlib.contextmanager
def launch(binary, args, env, log, cold, cwd=None):
    """No resource sampling process inside the measured cgroup."""
    current = Path('/proc/self/cgroup').read_text().strip().split('::')[-1]
    if '/app.slice/' not in current:
        raise RuntimeError('run under systemd-run --user --scope on the bench guest')
    parent = Path('/sys/fs/cgroup' + current).parent
    group = parent / f'first-action-{os.getpid()}-{clock()}'
    group.mkdir()
    proc = None
    finished = False
    try:
        with log.open('wb') as out:
            if cold:
                # Guest kernel only. This runner must never drop host caches.
                if not Path('/run/first-action-lab').is_file() or socket.gethostname() != 'perf-lab':
                    raise RuntimeError('cold measurements require the dedicated guest')
                subprocess.run(['sudo', '-n', 'sh', '-c', 'sync; echo 3 >/proc/sys/vm/drop_caches'],
                               check=True)
            start = clock()
            proc = subprocess.Popen([binary, *args], env=env, cwd=cwd or binary.parent,
                                    stdout=out, stderr=out, stdin=subprocess.DEVNULL, start_new_session=True,
                                    preexec_fn=lambda: (group / 'cgroup.procs').write_text('0'))
            yield proc, start, group
            finished = True
    finally:
        forced = proc is not None and proc.poll() is None
        if forced:
            proc.terminate()
            try:
                proc.wait(timeout=4)
            except subprocess.TimeoutExpired:
                proc.kill()
                proc.wait()
        # Give terminating helpers a chance to exit. Forced cleanup is for
        # fixture isolation only, never a passing shutdown measurement.
        for _ in range(25):
            if not (group / 'cgroup.procs').read_text().strip():
                break
            time.sleep(.02)
        leftovers = (group / 'cgroup.procs').read_text().split()
        if leftovers:
            (group / 'cgroup.kill').write_text('1')
        for _ in range(100):
            try:
                group.rmdir()
                break
            except OSError:
                time.sleep(.02)
        else:
            raise RuntimeError('process group did not drain')
        if finished and (forced or leftovers):
            raise RuntimeError(f'unclean application exit, remaining processes: {len(leftovers)}')


def resources(group, idle):
    before = cpu(group)
    mem = memory(group)
    begin = clock()
    time.sleep(idle)
    end = cpu(group)
    elapsed = ms(begin)
    after = memory(group)
    return dict(cpu_ms=round(before, 3), **mem, idle_ms=elapsed,
                idle_cpu_ms=round(end-before, 3), idle_rss_kib=after['rss_kib'],
                idle_peak_kib=after['cgroup_peak_kib'])


def pair(project, binary, scenario, idle):
    module = __import__(project)
    with tempfile.TemporaryDirectory(prefix='first-action-') as tmp:
        home = Path(tmp)
        ctx = module.prepare(binary, home, scenario)
        for cold in [True, False]:
            log = home / 'process.log'
            try:
                result = module.observe(binary, home, scenario, ctx, cold, log, idle)
                result.update(start='cold' if cold else 'repeat', scenario=scenario)
                print(json.dumps(result, sort_keys=True), flush=True)
            except BaseException as error:
                # The generated fixture contains no personal data. Do not stream raw logs.
                if os.environ.get('PERF_DEBUG'):
                    import shutil
                    shutil.copytree(home, Path.home() / f'failed-{os.getpid()}',
                                    ignore=shutil.ignore_patterns('*.sock', 'run', 'bin', '*.lock'))
                if (project=='suflyor' and scenario in module.IMMEDIATE
                        and isinstance(error,module.MissingSpeech)):
                    print(json.dumps(dict(scenario=scenario,start='cold' if cold else 'repeat',
                                          invalid_audio=str(error))),flush=True)
                    return
                raise


if __name__ == '__main__':
    import sys
    project, binary, scenario, idle = sys.argv[1:]
    pair(project, Path(binary).resolve(), scenario, float(idle))
