"""Recording in a meeting that started on the microphone alone.

The first launch has a missing saved output. Restore it for the second.
The UI and the two capture processes are observed independently. This is
a correctness check only. No intervals from here enter the speed estimate.
"""
import json
import select
import socket
import time

from measure import app_env, launch, until
import suflyor as voice
import suflyor_system as system


def prepare(binary, home, scenario):
    return voice.prepare(binary, home, 'immediate')


def observe(binary, home, scenario, ctx, cold, log, idle):
    address, pcm, text, _ = ctx
    config = home/'.config/suflyor/config.json'
    saved = json.loads(config.read_text())
    saved.update(mic_device='bench-mic', system_audio_device='absent-fixture-output' if cold else 'test-mic')
    config.write_text(json.dumps(saved))
    env = dict(app_env(home), PULSE_SERVER=voice.ROUTE)
    with (system.continuous_input(pcm), voice.serve(home, address, pcm, text),
          launch(binary, [], env, log, cold) as (proc, _, group),
          socket.socket(socket.AF_UNIX) as wire):
        def connect():
            wire.connect(str(home/'run/suflyor/shell.sock'))
            return True
        until(proc, connect)
        wire.sendall(b'{"t":"hello"}\n')
        bar = None
        pending = b''
        markers = []
        props = {}

        def call(idx, name):
            wire.sendall((json.dumps(dict(t='call', win=bar, id=idx, name=name, args=[]))+'\n').encode())

        def read(seconds, done=lambda: False):
            nonlocal bar, pending
            end = time.monotonic()+seconds
            while time.monotonic() < end and not done():
                if not select.select([wire], [], [], max(0, end-time.monotonic()))[0]:
                    break
                buf = wire.recv(65536)
                if not buf:
                    raise ValueError('unexpected shell exit')
                pending += buf
                while b'\n' in pending:
                    line, pending = pending.split(b'\n', 1)
                    event = json.loads(line)
                    if event['t']=='ret' and event.get('error'):
                        raise ValueError(event['error'])
                    if event.get('type')=='OverlayBarWindow' and event.get('visible'):
                        bar = event['win']
                    if event['t']=='ready':
                        props['ready'] = True
                    if event.get('win')==bar and event.get('name') in ('sys-recording','timer-active'):
                        props[event['name']] = event['value']
                        if event['name']=='sys-recording':
                            markers.append(event['value'])

        read(5, lambda: props.get('ready'))
        if not bar or not props.get('ready'):
            raise ValueError('missing meeting controls')
        call(1, 'timer-toggle-clicked')
        read(3, lambda: props.get('timer-active'))
        until(proc, lambda: voice.wait_for_audio(group), 8, .01)
        if not cold:
            until(proc, lambda: system.recording(group), 6, .01)
        read(.6)
        if not props.get('timer-active') or not voice.wait_for_audio(group):
            raise ValueError('no active microphone session')
        markers.clear()
        call(2, 'ptt-sys-pressed')
        read(.78)
        held = markers[:]
        live = bool(system.recording(group))
        if live == cold:
            raise ValueError('unexpected system monitor route')
        call(3, 'ptt-sys-released')
        read(.55)
        call(4, 'timer-toggle-clicked')
        read(3, lambda: props.get('timer-active') is False)
        if props.get('timer-active') is not False:
            raise ValueError('meeting did not stop')
        read(.3)
        call(5, 'quit-confirm')
        if proc.wait(timeout=10) != 0:
            raise ValueError('unclean meeting exit')
        if (live and (not held or not held[-1])) or (not live and any(markers)):
            return dict(invalid_audio='system recording state disagrees with the pinned meeting input')
        if markers and markers[-1]:
            return dict(invalid_audio='system recording state survived release')
        return dict(active_mic=True, system=live, held=held, markers=markers, clean_exit=True)
