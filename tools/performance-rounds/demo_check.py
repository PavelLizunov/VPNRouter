"""Check both languages, inventory sizes, read-only mode and shutdown on loopback."""
import os
import pathlib
import re
import selectors
import subprocess
import sys
import urllib.error
import urllib.request
app=pathlib.Path(sys.argv[1]).resolve()
os.environ['PERF_MIGRATIONS']=str(app/'demo/schema')
sys.path.insert(0,str(app/'demo'))
import vpnctl as fixture

local=urllib.request.build_opener(urllib.request.ProxyHandler({}))

def run(sc):
    env=dict(PATH='/usr/bin:/bin',LANG='C.UTF-8',HOME=str(pathlib.Path.home()))
    print('launch',sc,flush=True)
    with subprocess.Popen([app/'try-vpnctl',sc],cwd=app,env=env,stdin=subprocess.DEVNULL,stdout=subprocess.PIPE) as proc:
        try:
            with selectors.DefaultSelector() as sel:
                sel.register(proc.stdout,selectors.EVENT_READ)
                if not sel.select(timeout=30): raise TimeoutError('daemon not responding')
            line=proc.stdout.readline().decode()
            print(line.rstrip(),flush=True)
            url=proc.stdout.readline().decode().strip()
            assert re.fullmatch(r'http://127.0.0.1:\d+/admin/overview',url),url
            print('loopback',url,flush=True)
            ids=[f'lab-{i:03d}' for i in range(fixture.SCENARIOS[sc][0])]
            def get(url,**kwargs):
                with local.open(url,timeout=10,**kwargs) as r: return r.read()
            ru=get(url)
            assert b'lang="ru"' in ru and len(re.findall(rb'data-quality-server="',ru))==len(ids)
            page=get(urllib.request.Request(url,headers={'Accept-Language':'en-US'}))
            fresh=fixture.overview(page,ids,fixture.SCENARIOS[sc][1])
            assert fresh==len(ids)
            assert len(get(url.replace('/overview','/assets/admin.css')))>1000
            try: get(url,data=b'')
            except urllib.error.HTTPError as ex: assert ex.code in (405,501)
            else: raise ValueError('writable')
            print('complete rows',fresh,'page bytes',len(page),'read-only',flush=True)
        finally:
            proc.terminate()
            assert proc.wait(timeout=12)==0,proc.returncode
        try: get(url)
        except urllib.error.URLError: pass
        else: raise RuntimeError('service leaked')
for sc in ('small','large'): run(sc)
