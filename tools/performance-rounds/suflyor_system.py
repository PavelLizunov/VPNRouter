"""First system-audio question after the normal startup preparation timer.

The microphone path can be fast while this second source has to load the
entire recognizer. Use the same GigaAM, reference speech and answer checks.
"""
import contextlib
import json
import os
from pathlib import Path
import re
import socket
import subprocess
import threading
import time

import suflyor as voice
from measure import app_env, clock, cpu, launch, ms, resources, until


@contextlib.contextmanager
def continuous_input(data):
    # PulseAudio's null sink can rewind into a monitor's already delivered
    # silence when a new player is created. Feed the fixture through one
    # existing short-buffer stream, with no process creation on the icon.
    import ctypes as c
    lib = c.CDLL('libpulse-simple.so.0')
    pointer, text, integer, uint = c.c_void_p, c.c_char_p, c.c_int, c.c_uint32
    class Spec(c.Structure):
        _fields_ = [('format', integer), ('rate', uint), ('channels', c.c_uint8)]
    def fn(name, result, *args):
        op = getattr(lib, 'pa_simple_'+name)
        op.restype, op.argtypes = result, args
        return op
    create = fn('new',pointer,text,text,integer,text,text,pointer,pointer,pointer,pointer)
    write = fn('write',integer,pointer,text,c.c_size_t,pointer)
    drain = fn('drain',integer,pointer,pointer)
    release = fn('free',None,pointer)
    latency = fn('get_latency',c.c_uint64,pointer,pointer)
    # PA_SAMPLE_S16LE, PA_STREAM_PLAYBACK. Silent blocks of 1 ms.
    spec = Spec(3,16000,1)
    attr = (uint*5)(0xffffffff,192,0xffffffff,32,0xffffffff)
    ready, now, end = threading.Event(),threading.Event(),threading.Event()
    silence = bytes(32)
    info = {}
    def play():
        err = integer()
        stream = create(voice.ROUTE.encode(),b'Speech fixture',1,b'test-mic',b'fixture',
                        c.byref(spec),None,c.byref(attr),c.byref(err))
        if not stream:
            info['failure'] = err.value
            ready.set()
            return
        try:
            start = clock()
            while not end.is_set() and not now.is_set():
                if write(stream,silence,len(silence),c.byref(err)) < 0:
                    info['failure'] = err.value
                    return
                if not ready.is_set() and clock()-start >= 60000000:
                    ready.set()
            if end.is_set():
                return
            info['submitted_ns'] = clock()
            info['buffer_us'] = latency(stream,c.byref(err))
            if (write(stream,data,len(data),c.byref(err)) < 0 or
                    drain(stream,c.byref(err)) < 0):
                info['failure'] = err.value
                return
            info['complete'] = True
        finally:
            release(stream)
            ready.set()
    worker = threading.Thread(target=play,daemon=True)
    def emit():
        info['asked_ns'] = clock()
        now.set()
        worker.join(8)
        if not info.get('complete'):
            raise RuntimeError(f'fixture playback failed {info}')
        info['dispatch_us'] = (info['submitted_ns']-info['asked_ns'])/1000
        return info
    worker.start()
    try:
        if not ready.wait(3) or 'failure' in info:
            raise RuntimeError(f'fixture setup failed {info}')
        yield emit
    finally:
        end.set()
        worker.join(2)


def prepare(binary, home, scenario):
    assert scenario in ('system-later', 'system-immediate')
    ctx = voice.prepare(binary, home, 'immediate' if scenario=='system-immediate' else 'gigaam')
    config = home/'.config/suflyor/config.json'
    cfg = json.loads(config.read_text())
    cfg['system_audio_device'] = 'test-mic'
    config.write_text(json.dumps(cfg))
    return ctx


def recording(group):
    for pid in (group/'cgroup.procs').read_text().splitlines():
        path = Path('/proc',pid)
        try:
            if ((path/'comm').read_text().strip() in ('parec','pacat')
                    and b'test-mic.monitor' in (path/'cmdline').read_bytes().split(b'\0')
                    and int(re.search('wchar: ([0-9]+)',(path/'io').read_text()).group(1))>=256):
                return clock()
        except (FileNotFoundError, ProcessLookupError):
            pass


def observe(binary, home, scenario, ctx, cold, log, idle):
    with contextlib.ExitStack() as stack:
        events = []
        if scenario=='system-immediate':
            sub = stack.enter_context(subprocess.Popen(['stdbuf','-oL','pactl','subscribe'],
                   env=dict(os.environ,PULSE_SERVER=voice.ROUTE,LC_ALL='C'),stdout=subprocess.PIPE))
            stack.callback(sub.terminate)
            threading.Thread(target=voice.watch_mic,args=(sub.stdout,events),daemon=True).start()
        try:
            return question(binary, home, scenario, ctx, cold, log, idle, events)
        except voice.MissingSpeech as error:
            return dict(invalid_audio=str(error))


def question(binary, home, scenario, ctx, cold, log, idle, events):
    address, pcm, text, model = ctx
    immediate = scenario=='system-immediate'
    assert model != immediate
    env = dict(app_env(home),PULSE_SERVER=voice.ROUTE)
    source = continuous_input(pcm) if immediate else contextlib.nullcontext()
    with (source as emit, voice.serve(home,address,pcm,text) as server,
          launch(binary,[],env,log,cold) as (proc,start,group),
          socket.socket(socket.AF_UNIX) as wire):
        wire.settimeout(15)
        def connect():
            wire.connect(str(home/'run/suflyor/shell.sock'))
            return True
        until(proc,connect,15)
        wire.sendall(b'{"t":"hello"}\n')
        bar = None
        tiles,listed = set(),set()
        def call(key,name):
            wire.sendall((json.dumps(dict(t='call',win=bar,id=key,name=name,args=[]))+'\n').encode())
        def wait(predicate):
            nonlocal bar
            deadline = time.monotonic()+15
            while time.monotonic()<deadline:
                if immediate and server.error:
                    raise voice.MissingSpeech(server.error)
                event = json.loads(channel.readline())
                if event['t']=='ret' and event.get('error'):
                    raise ValueError(event['error'])
                if event.get('type')=='OverlayBarWindow' and event.get('visible'):
                    bar = event['win']
                if event.get('type')=='TileWindow':
                    tiles.add(event['win'])
                if event['t']=='show' or (event['t']=='open' and event.get('visible')):
                    listed.add(event['win'])
                if event['t'] in ('hide','close'):
                    listed.discard(event['win'])
                if predicate(event):
                    return clock()
            raise TimeoutError('no matching event')
        with wire.makefile('rb') as channel:
            wait(lambda e:e['t']=='ready')
            assert bar
            rest = {} if immediate else resources(group,4)
            press = clock()
            call(1,'ptt-sys-pressed')
            icon = wait(lambda e:e.get('name')=='sys-recording' and e.get('value') is True)
            if not immediate:
                sample = until(proc,lambda:recording(group),4,.001)
            played = clock()
            if immediate:
                timing = emit()
            else:
                subprocess.run(['pacat','--playback','--device=test-mic','--raw','--format=s16le',
                                '--rate=16000','--channels=1','--latency-msec=15'],
                               input=pcm,env=env,timeout=8,check=True)
            released = clock()
            if immediate:
                # Playback must start on the indicator, never on a second
                # readiness signal. Verify the source before ending the hold.
                if not events or not recording(group):
                    raise RuntimeError('no PCM from the selected monitor')
                sample = events[0]
            call(2,'ptt-sys-released')
            try:
                try:
                    end = wait(lambda e:e.get('win') in (tiles & listed) and e.get('name')=='blocks'
                               and server.token in str(e['value']))
                except TimeoutError as error:
                    if immediate and server.error:
                        raise voice.MissingSpeech(server.error) from error
                    raise
                assert server.prompts==1 and server.received>released and not server.error
                if immediate and (server.offset is None or sample-icon>10_000_000):
                    raise voice.MissingSpeech('recording indicator preceded monitor opening by more than 10 ms')
            except voice.MissingSpeech:
                call(3,'quit-confirm')
                if proc.wait(timeout=10)!=0:
                    raise RuntimeError('unclean exit')
                raise
            def dt(t,origin=start):
                return round((t-origin)/1e6,3)
            result = dict(ready_ms=dt(max(sample,icon)), icon_ms=dt(icon), dispatch_ms=dt(press),
                          total_ms=dt(end), action_ms=dt(end,max(sample,icon)),
                          model_ms=dt(server.received,released), question_ms=dt(server.received),
                          after_speech_ms=dt(end,released), play_ms=dt(released,played),
                          first_cpu_ms=cpu(group), prompts=server.prompts,
                          question=text, backend='gigaam' if model else 'whisper-fixture', input='system')
            if immediate:
                result.update(first_sample=server.offset, capture_ms=dt(sample),
                              fixture_dispatch_us=timing['dispatch_us'], fixture_buffer_us=timing['buffer_us'])
            else:
                result.update(audio_ms=dt(sample), press_to_pcm_ms=dt(sample,press))
            result.update({'pre_'+key:value for key,value in rest.items()})
            result['wait_ms'] = round(result['total_ms']-result['play_ms']-rest.get('idle_ms',0),3)
            result.update(resources(group,idle))
            call(3,'quit-confirm')
            if proc.wait(timeout=10)!=0:
                raise RuntimeError('unclean exit')
            return result
