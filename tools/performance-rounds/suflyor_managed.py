"""Extra correctness check with the production managed engine and a local GGUF.

Start the user's question on a cold process. Check the final arithmetic answer,
which is different from the transcript. Never time HTTP health as an answer.
"""
import contextlib
import hashlib
import http.client
import json
from pathlib import Path
import re
import socket
import subprocess
import threading
import time

import suflyor as voice
from measure import app_env, clock, cpu, launch, ms, request, resources, size, until

MODEL = 'gemma-4-12B-it-qat-UD-Q4_K_XL.gguf'
WEIGHTS = '90fd44e29e0d7cffeb0fd00dc73cfdab9ed0b0e95306ecf7821ea634c940c370'
ENGINE = '67f633e359f8ccd2dd7463cd32d3d59b5094e2541aeb901002aa358f1930c41c'


def prepare(binary, home, scenario):
    assert scenario == 'managed-first'
    assets = Path.home()/'models/gemma-test'
    for file, expected in [(assets/MODEL, WEIGHTS), (assets/'llama-b13726/llama-server', ENGINE)]:
        with file.open('rb') as stream:
            if hashlib.file_digest(stream,'sha256').hexdigest()!=expected:
                raise ValueError('unexpected local model or engine')
    voice.prepare(binary,home,'gigaam')
    config = home/'.config/suflyor/config.json'
    cfg = json.loads(config.read_text())
    cfg.update(ai_local_base_url='http://127.0.0.1:8080/v1', ai_local_model=MODEL,
               ai_local_context='8k', ai_local_ownership='managed',
               meeting_context='Короткие вопросы по математике.', trigger_keywords='')
    config.write_text(json.dumps(cfg))
    folder = home/'suflyor-local-ai/llama.cpp'
    folder.mkdir(parents=True)
    subprocess.run(['cp','-al',str(assets)+'/.',str(folder)],check=True)
    (folder/'.llama-build').write_text('b13726')
    (folder/'.update-check').write_text(str(int(time.time())))
    return (Path.home()/'questions/voice1.pcm').read_bytes(), size(assets)


def no_listener():
    with socket.socket() as test:
        test.settimeout(1)
        if test.connect_ex(('127.0.0.1',8080))==0:
            raise RuntimeError('managed engine port is already in use')


def wait_model(end, start, ready):
    while not end.wait(.1) and ms(start)<180000:
        try:
            models = json.loads(request(8080,'/v1/models',timeout=.4))
            if MODEL not in [i['id'] for i in models['data']]:
                continue
            if json.loads(request(8080,'/health',timeout=.4))['status']=='ok':
                ready.update(llm_ms=ms(start), model=MODEL)
                return
        except (OSError, ValueError, RuntimeError, KeyError, http.client.HTTPException):
            pass


def finished(props):
    question = props.get('tile-title','')
    answer = '\n'.join(b.get('text','') for b in props.get('blocks',[]) if b.get('lang')!='user')
    if props.get('source-label') in ('ошибка','error'):
        return dict(invalid_model='visible error',question=question,notice=answer)
    if props.get('source-label')!='AI · готово' or props.get('followup-busy'):
        return
    if not re.search(r'сколько\s+будет\s*(?:два|2)\s*(?:плюс|\+)\s*(?:три|3)',question,re.I):
        raise ValueError('incomplete arithmetic question')
    if not re.search(r'\b(?:пять|5)\b',answer,re.I):
        raise ValueError('incorrect answer')
    return dict(question=question,answer=answer,visible=True)


def observe(binary, home, scenario, ctx, cold, log, idle):
    pcm, extra = ctx
    env = dict(app_env(home),PULSE_SERVER=voice.ROUTE)
    no_listener()
    with contextlib.ExitStack() as stack:
        proc,start,group = stack.enter_context(launch(binary,[],env,log,cold))
        end,ready = threading.Event(),{}
        monitor = threading.Thread(target=wait_model,args=(end,start,ready),daemon=True)
        monitor.start()
        stack.callback(monitor.join)
        stack.callback(end.set)
        wire = stack.enter_context(socket.socket(socket.AF_UNIX))
        wire.settimeout(15)
        def connect():
            wire.connect(str(home/'run/suflyor/shell.sock'))
            return True
        until(proc,connect,15)
        wire.sendall(b'{"t":"hello"}\n')
        channel = stack.enter_context(wire.makefile('rb'))
        bar,tiles,visible = None,{},set()
        def event():
            nonlocal bar
            e = json.loads(channel.readline())
            if e['t']=='ret' and e.get('error'):
                raise ValueError(e['error'])
            win = e.get('win')
            if e.get('type')=='OverlayBarWindow' and e.get('visible'):
                bar = win
            if e.get('type')=='TileWindow':
                tiles[win] = e.get('props',{})
            if e['t']=='show' or (e['t']=='open' and e.get('visible')):
                visible.add(win)
            if e['t'] in ('close','hide'):
                visible.discard(win)
            if win in tiles and e['t']=='prop':
                tiles[win][e['name']] = e.get('value')
            return e
        def call(n,name):
            wire.sendall((json.dumps(dict(t='call',win=bar,id=n,name=name,args=[]))+'\n').encode())
        while event()['t']!='ready':
            pass
        assert bar
        press = clock()
        call(1,'ptt-mic-pressed')
        while True:
            e = event()
            if e.get('name')=='mic-recording' and e.get('value') is True:
                break
        icon = ms(start)
        until(proc,lambda:voice.wait_for_audio(group),4,.001)
        first = ms(start)
        subprocess.run(['pacat','--playback','--device=test-mic','--raw','--format=s16le',
                        '--rate=16000','--channels=1','--latency-msec=15'],
                       input=pcm,env=env,timeout=8,check=True)
        released = ms(start)
        call(2,'ptt-mic-released')
        wire.settimeout(180)
        transcript = None
        while ms(start)<210000:
            win = event().get('win')
            if win not in visible or win not in tiles:
                continue
            if transcript is None and 'сколько' in tiles[win].get('tile-title','').lower():
                transcript = ms(start)
            result = finished(tiles[win])
            if result:
                break
        else:
            raise TimeoutError('no completed answer')
        total = ms(start)
        first_cpu = cpu(group)
        # An error during loading is only attributed to readiness if the
        # expected model does finish loading in the very same application.
        until(proc,lambda:ready,180,.1)
        if 'invalid_model' in result:
            if not transcript or total>=ready['llm_ms']:
                raise ValueError('managed answer failed outside the startup race')
            result['invalid_model'] = f"question at {transcript:g} ms, error at {total:g} ms, model at {ready['llm_ms']:g} ms"
        result.update(icon_ms=icon,ready_ms=first,audio_ms=first,question_ms=transcript,
                      dispatch_ms=(press-start)/1e6,total_ms=total,after_speech_ms=total-released,
                      action_ms=total-first,first_cpu_ms=first_cpu,backend='gigaam',
                      model_components_bytes=extra,**ready,**resources(group,idle))
        call(3,'quit-confirm')
        if proc.wait(timeout=12)!=0:
            raise RuntimeError('unclean managed exit')
    no_listener()
    messages = log.read_text(errors='replace')
    result['prompts'] = messages.count('AI stream → provider')
    if result['prompts']!=1:
        raise ValueError('expected exactly one submitted answer request')
    if 'invalid_model' in result and 'AI stream HTTP 503' not in messages:
        raise ValueError('no evidence of the loading error')
    return result
