"""PTT from the first actionable Omarchy shell snapshot through the answer tile.

PulseAudio is a real 16 kHz mono capture route. The isolated OpenAI-compatible
service checks the beginning, end and content of every measured utterance.
"""
import array
import contextlib
import http.server
import io
import json
import os
from pathlib import Path
import re
import secrets
import socket
import subprocess
import threading
import time
import wave

from measure import app_env, clock, cpu, launch, ms, port, resources, until

WORDS = ['Сколько будет два плюс три?', 'Какая погода будет завтра утром?',
         'В каком году родился Пушкин?', 'Почему сегодня так холодно?',
         'Как работает солнечная батарея?']
ROUTE = 'unix:/run/user/1000/pulse/native'
PANELS = ('omarchy','omarchy-idle','omarchy-many','omarchy-immediate')
IMMEDIATE = ('immediate','omarchy-immediate','pinned-immediate')


class MissingSpeech(ValueError):
    pass


def prepare(binary, home, scenario):
    immediate = scenario in IMMEDIATE
    if scenario in PANELS:
        import panel
        panel.prepare(binary,home)
        # When testing the very first sample, capture raw audio through the
        # Whisper receiver. Normal end-to-end trials use real local GigaAM.
        scenario = 'immediate' if immediate else scenario.replace('omarchy','gigaam')
    folder = home / '.config' / ('overlay-mvp' if scenario == 'legacy' else 'suflyor')
    folder.mkdir(parents=True)
    address = port()
    endpoint = f'http://127.0.0.1:{address}/v1'
    model = scenario in ('gigaam','gigaam-old','gigaam-many','gigaam-idle')
    cfg = dict(ai_provider='local', ai_local_ownership='external',
               ai_local_base_url=endpoint, ai_local_model='local-bench',
               response_language='ru', ui_language='ru', stt_language='ru',
               meeting_context='Обсуждаем географию, погоду и наблюдения метеостанции.',
               trigger_keywords='прогноз барометр термометр',
               stt_provider='gigaam' if model else 'whisper', stt_whisper_url=endpoint,
               stt_gigaam_dir=str(Path.home() / 'models/gigaam'), stt_gigaam_gpu=False)
    if scenario not in ('legacy','gigaam-old'):
        (folder / 'setup-wizard.complete').touch()
        cfg['config_version'] = 2
    if scenario in ('pinned','gigaam-old','pinned-immediate'):
        cfg['mic_device'] = 'bench-mic'
    (folder / 'config.json').write_text(json.dumps(cfg))
    question = {'legacy':2,'many':2,'pinned':3,'gigaam-old':5}.get(scenario,4)
    track = str(question) if question < 4 else f'voice{question}'
    pcm = (Path.home()/f'questions/{track}.pcm').read_bytes()
    # No long lead-in from speech synthesis can hide a late microphone.
    if immediate:
        region = speech_region(pcm)
        pcm = pcm[max(pcm.index(region)-96,0):]
    amount = {'many':220,'legacy':13,'gigaam-many':120,'standard':40,'gigaam':40,
              'gigaam-idle':40}.get(scenario,0)
    for i in range(amount):
        directory = folder/'recordings'/f'session-{i:04d}'
        directory.mkdir(parents=True)
        # A mixture of finalized legacy WAVs and sessions saved in Opus.
        if i%4 == 0:
            with wave.open(str(directory/'mic.wav'),'wb') as f:
                f.setparams((1, 2, 16000, 0, 'NONE', ''))
                f.writeframes(pcm)
        else:
            (directory/'mic.opus').write_bytes((Path.home()/'questions/sample.opus').read_bytes())
    if scenario == 'legacy':
        file = folder/'recordings/session-0000/mic.wav'
        data = bytearray(file.read_bytes())
        data[4:8]=data[40:44]=bytes(4)
        file.write_bytes(data)
    return address, pcm, WORDS[question-1], model


def words(text):
    return re.findall(r'[а-яёa-z0-9]+',text.lower().replace('ё','е'))


def speech_region(pcm):
    samples = array.array('h',pcm)
    first = next(i for i,x in enumerate(samples) if abs(x)>160)
    last = len(samples)-next(i for i,x in enumerate(reversed(samples)) if abs(x)>160)
    return pcm[first*2:last*2]


class Service(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        self.reply(dict(data=[dict(id='local-bench',object='model')]))

    def reply(self, data, code=200):
        if isinstance(data, bytes):
            body, mime = data, 'text/event-stream'
        else:
            body, mime = json.dumps(data,ensure_ascii=False).encode(), 'application/json'
        self.send_response(code)
        self.send_header('Content-Type',mime)
        self.send_header('Content-Length',str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):
        service = self.server
        body = self.rfile.read(int(self.headers.get('Content-Length',0)))
        if self.path.endswith('/audio/transcriptions'):
            wav = body[body.index(b'RIFF'):]
            with wave.open(io.BytesIO(wav)) as reader:
                assert (reader.getframerate(),reader.getnchannels(),reader.getsampwidth()) == (16000,1,2)
                pcm = reader.readframes(reader.getnframes())
            service.heard = clock()
            if os.getenv('PERF_DEBUG'):
                (service.home/'captured.pcm').write_bytes(pcm)
            offset = pcm.find(service.region)
            service.offset = offset // 2 if offset>=0 else None
            if offset < 0:
                service.error = 'recorded samples do not contain the complete speech'
                return self.reply({'error':service.error},422)
            return self.reply({'text':service.question})
        if self.path.endswith('/chat/completions'):
            request = json.loads(body)
            messages = request.get('messages',[])
            content = json.dumps(messages[-1:],ensure_ascii=False)
            expected = words(service.question)
            got = words(content)
            valid = any(got[i:i+len(expected)]==expected for i in range(len(got)))
            if valid:
                service.received = clock()
                service.prompts += 1
            elif os.getenv('PERF_DEBUG'):
                with (service.home/'messages.log').open('a') as f:
                    f.write(content[-800:]+'\n')
            answer = service.token if valid else 'OK'
            if not request.get('stream'):
                return self.reply(dict(choices=[dict(message=dict(content=answer,role='assistant'),
                                                    finish_reason='stop')]))
            lines = [dict(choices=[dict(index=0,delta=dict(role='assistant',content=answer))]),
                     dict(choices=[dict(index=0,delta={},finish_reason='stop')])]
            payload = ''.join('data: '+json.dumps(item)+'\n\n' for item in lines)
            return self.reply((payload+'data: [DONE]\n\n').encode())
        self.send_error(404)


@contextlib.contextmanager
def serve(home,address,pcm,question):
    server = http.server.ThreadingHTTPServer(('127.0.0.1',address), Service)
    server.token = 'Reply'+secrets.token_hex(8)
    server.region, server.question, server.home = speech_region(pcm),question,home
    server.heard = server.received = server.error = server.offset = None
    server.prompts = 0
    thread = threading.Thread(target=server.serve_forever, args=(.02,), daemon=True)
    thread.start()
    try:
        yield server
    finally:
        server.shutdown()
        server.server_close()
        thread.join()


def watch_mic(pipe, events):
    for line in pipe:
        if b"Event 'new' on source-output" in line:
            events.append(clock())


def wait_for_audio(group):
    # Observe the application's recorder. A simultaneous system audio test or
    # the icon becoming active must not satisfy the microphone condition.
    for pid in (group/'cgroup.procs').read_text().splitlines():
        try:
            if (Path('/proc',pid,'comm').read_text().strip() in ('parec','pacat')
                    and {b'bench-mic', b'@DEFAULT_SOURCE@'}.intersection(
                        Path('/proc',pid,'cmdline').read_bytes().split(b'\0'))):
                data=Path('/proc',pid,'io').read_text()
                if int(re.search('wchar: ([0-9]+)',data).group(1))>=256:
                    return clock()
        except (FileNotFoundError,ProcessLookupError):
            pass


def observe(binary, home, scenario, ctx, cold, log, idle):
    address,pcm,question,model = ctx
    env = dict(app_env(home),PULSE_SERVER=ROUTE)
    path = home / 'run/suflyor/shell.sock'
    executable,args = binary,[]
    if scenario in PANELS:
        import panel
        path = home/'run/observer.sock'
        executable,args = panel.command(home,env)
    stream = socket.socket(socket.AF_UNIX)
    stream.settimeout(15)
    def connect():
        stream.connect(str(path))
        return True
    def send(**data):
        stream.sendall((json.dumps(data)+'\n').encode())
    def receive():
        if server.error:
            raise MissingSpeech(server.error)
        try:
            line = wire.readline()
        except TimeoutError as error:
            if server.error:
                raise MissingSpeech(server.error) from error
            raise TimeoutError('no matching response from the application') from error
        if not line:
            raise ValueError('shell closed before delivering the answer')
        if os.getenv('PERF_DEBUG'):
            trace.write(line)
        event = json.loads(line)
        if event.get('t')=='ret' and event.get('error'):
            raise ValueError(event['error'])
        return event
    events = []
    with contextlib.ExitStack() as stack:
        server = stack.enter_context(serve(home,address,pcm,question))
        subscriber = stack.enter_context(subprocess.Popen(['stdbuf','-oL','pactl','subscribe'],
                   env=dict(os.environ,PULSE_SERVER=ROUTE,LC_ALL='C'),stdout=subprocess.PIPE))
        stack.callback(subscriber.terminate)
        threading.Thread(target=watch_mic,args=(subscriber.stdout,events),daemon=True).start()
        trace = stack.enter_context((home/'shell.log').open('wb'))
        proc,start,group = stack.enter_context(launch(executable,args,env,log,cold))
        stack.enter_context(stream)
        until(proc,connect,20,.0005)
        opened = ms(start)
        send(t='hello')
        wire = stack.enter_context(stream.makefile('rb'))
        bar = None
        while True:
            event = receive()
            if event['t']=='open' and event['type']=='OverlayBarWindow' and event['visible']:
                bar = event['win']
            if event['t']=='ready':
                break
        if not bar:
            raise RuntimeError('no actionable bar')
        idle_start = {}
        if scenario in ('gigaam-idle','omarchy-idle'):
            # Includes the 2.5 s startup task, the 15 s unused-model expiry
            # and a margin. The next real question must still be answered.
            idle_start = {'pre_'+key:value for key,value in resources(group,20).items()}
        # The icon can lead or trail the first samples. Observe both independently.
        observed = []
        def record_first_audio():
            deadline = time.monotonic() + 4
            while not events and time.monotonic() < deadline:
                time.sleep(.0005)
            while time.monotonic() < deadline:
                sample = wait_for_audio(group)
                if sample:
                    observed.append(sample)
                    return
                time.sleep(.001)
        tracker = threading.Thread(target=record_first_audio,daemon=True)
        tracker.start()
        stack.callback(tracker.join)
        def require_audio():
            tracker.join()
            if not observed or not events:
                raise TimeoutError('no PCM from the selected microphone')
            return observed[0]
        pressed = clock()
        send(t='call',win=bar,id=1,name='ptt-mic-pressed',args=[])
        while True:
            event = receive()
            if event.get('t')=='prop' and event['name']=='mic-recording' and event['value']:
                break
        icon = clock()
        if scenario not in IMMEDIATE:
            first = require_audio()
        played = clock()
        playback = stack.enter_context(subprocess.Popen(['pacat','--playback','--device=test-mic','--raw','--format=s16le',
                        '--rate=16000','--channels=1','--latency-msec=15'],
                       env=dict(os.environ,PULSE_SERVER=ROUTE),stdin=subprocess.PIPE))
        feeder = threading.Thread(target=playback.communicate,args=(pcm,),daemon=True)
        feeder.start()
        if scenario in IMMEDIATE:
            first = require_audio()
        feeder.join(7)
        if playback.poll()!=0:
            playback.kill()
            raise RuntimeError('test microphone playback did not complete')
        released = clock()
        send(t='call',win=bar,id=2,name='ptt-mic-released',args=[])
        tiles,visible = set(),set()
        deadline = time.monotonic()+20
        while time.monotonic()<deadline:
            event = receive()
            if event['t']=='open' and event['type']=='TileWindow':
                tiles.add(event['win'])
            if event['t']=='show' or (event['t']=='open' and event.get('visible')):
                visible.add(event['win'])
            if (event.get('win') in tiles & visible and event.get('name')=='blocks'
                    and server.token in str(event['value'])):
                break
        else:
            raise TimeoutError(server.error or 'missing validated answer on a tile')
        end = clock()
        if not server.received or server.prompts!=1 or (not model and server.offset is None):
            raise ValueError('invalid first question')
        if scenario in IMMEDIATE and events[0]-icon > 10_000_000:
            raise MissingSpeech('recording indicator preceded microphone opening by more than 10 ms')
        def elapsed(a,b=start):
            return round((a-b)/1e6,3)
        result=dict(socket_ms=opened, dispatch_ms=elapsed(pressed), icon_ms=elapsed(icon),
                    capture_ms=elapsed(events[0]), audio_ms=elapsed(first),ready_ms=elapsed(max(icon,first)),
                    press_to_pcm_ms=elapsed(first,pressed), start_audio_ms=elapsed(played),
                    question_ms=elapsed(server.received), after_speech_ms=elapsed(end,released),
                    play_ms=elapsed(released,played), action_ms=elapsed(end,max(icon,first)),
                    model_ms=elapsed(server.received,released), total_ms=elapsed(end),
                    first_cpu_ms=cpu(group), prompts=server.prompts, first_sample=server.offset,
                    question=question, backend='gigaam' if model else 'whisper-fixture')
        result.update(idle_start)
        result['wait_ms'] = round(result['total_ms']-result['play_ms']-idle_start.get('pre_idle_ms',0),3)
        result.update(resources(group,idle))
        if scenario in PANELS and os.getenv('PERF_DEBUG'):
            panel.capture(home,cold)
        send(t='call',win=bar,id=3,name='quit-confirm',args=[])
        if proc.wait(timeout=12) != 0:
            raise RuntimeError('overlay did not exit cleanly')
        folder = home/'.config/suflyor'
        cfg = json.loads((folder/'config.json').read_text())
        if cfg['ai_local_base_url'] != f'http://127.0.0.1:{address}/v1':
            raise ValueError('saved provider changed')
        if scenario=='legacy':
            with wave.open(str(folder/'recordings/session-0000/mic.wav')) as f:
                if f.getnframes()!=len(pcm)//2:
                    raise ValueError('truncated recording not repaired')
        return result
