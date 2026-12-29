"""Linux desktop. The echo service refuses traffic from the client namespace."""
from measure import Path, app_env, clock, cpu, json, launch, ms, os, request, resources, subprocess, until
import secrets
import shutil
import time
import tray
from contextlib import nullcontext
from desktop import Button

DEST = '203.0.113.77'
PORT = 18181
SPLIT_RULES = [
    ('block', 'ip_cidr', f'{DEST}/32', False),
    ('proxy', 'ip_cidr', f'{DEST}/32', True),
    ('direct', 'domain_suffix', 'direct.example', True),
]


def prepare(binary, home, scenario):
    data = home / '.config/vpnrouter'
    (data / 'bin').mkdir(parents=True)
    exe = data / 'bin/sing-box'
    shutil.copy2(binary.parent / 'sing-box', exe)
    subprocess.run(['sudo', '-n', 'setcap', 'cap_net_admin,cap_net_bind_service=+eip', exe], check=True)
    n = {'standard': 24, 'desktop': 24, 'old': 1, 'many': 128, 'broken': 3, 'split': 7}[scenario]
    settings = """app:
  config_mode: generated
  routing_mode: full
  ui_mode: advanced
  language: en
  bypass_russian_traffic: false
  autostart_vpn: false
update:
  auto_check: false
tun:
  interface_name: vpnbench
  auto_route: true
  ipv6_enabled: false
vless:
  active_server: "192.168.121.2"
  servers:
"""
    if scenario == 'old':
        settings = "schema_version: 6\n" + settings.replace('  autostart_vpn: false\n', '')
    else:
        settings = ('schema_version: 8\nactive_profile: "Discord_Privacy,Messengers,AI_Tools,Browsers"\n'
                    'singbox:\n  clash_api_secret: "local-fixture-only"\n' + settings)
    if scenario == 'split':
        rules = '  routing_mode: split\n  custom_rules_priority: custom_first\n  custom_rules:\n'
        for action, kind, value, enabled in SPLIT_RULES:
            rules += (f'    - action: {action}\n      type: {kind}\n'
                      f'      value: "{value}"\n      enabled: {str(enabled).lower()}\n')
        settings = settings.replace('  routing_mode: full\n', rules)
    for i in range(n):
        addr = '192.168.121.2' if i == 0 else f'192.0.2.{i}'
        settings += f"""    - name: "Lab {i:03d}"
      protocol: shadowsocks
      use_as_single_outbound: true
      server: "{addr}"
      port: {12444 if scenario=='broken' else 12443}
      method: aes-128-gcm
      password: fixture-only
"""
    (data / 'config.yaml').write_text(settings)
    return n


def traffic():
    return {nic.name: tuple(int((nic / 'statistics' / (d + '_bytes')).read_text())
                            for d in ('rx','tx')) for nic in Path('/sys/class/net').iterdir()
            if nic.name not in ('lo', 'fac')}


def observe(binary, home, scenario, count, cold, log, idle):
    from measure import port
    number = None if scenario=='desktop' else port()
    env = dict(app_env(home), DISPLAY=':95',
               SSL_CERT_FILE=str(Path.home() / 'loopback/test.pem'),
               LIBGL_ALWAYS_SOFTWARE='1', LP_NUM_THREADS='2')
    if number:
        env['VPNROUTER_AUTOMATION_PORT']=str(number)
    challenge = '/' + secrets.token_hex(16)
    def echo():
        return request(PORT, challenge, address=DEST, timeout=.12) == ('via-lab-' + challenge).encode()
    if traffic():
        raise RuntimeError('another tunnel is present')
    try:
        echo()
    except OSError:
        pass
    else:
        raise RuntimeError('destination reachable without the tunnel')

    def metrics():
        return json.loads(request(number, '/metrics', timeout=8))['ui']
    def ready():
        if button:
            return button.available()
        state = metrics()
        if (state['is_visible'] and not state['is_connecting'] and not state['is_connected']
                and state['connect_button_text'] and state['servers_count'] == count):
            return state
    def click():
        if button:
            return button.click()
        data = request(number, '/ui/action', data=b'{"action":"connect"}', timeout=10)
        if not json.loads(data)['ok']:
            raise RuntimeError('UI did not accept the connection')

    driver = nullcontext() if number else Button()
    with driver as button, tray.session(env) as quit_menu, launch(binary, [], env, log, cold) as (proc, start, group):
        # A connection accepted synchronously inside HttpListener.Start can
        # arrive before its internal request table exists. Wait for Start to
        # return, then check the actual window and immediately use its command.
        def listening():
            status = log.read_bytes()
            if b'Failed to start automation listener' in status:
                raise RuntimeError('desktop automation listener failed')
            return b'Automation driver listening on ' in status
        if not button:
            until(proc, listening)
        try:
            ui = until(proc, ready)
        except TimeoutError:
            if button:
                button.diagnostic('ready')
            raise
        action = clock()
        click()
        accepted = ms(start)
        if scenario == 'broken':
            deadline = time.monotonic() + 4
            checks = 0
            while time.monotonic() < deadline:
                if metrics()['is_connected']:
                    raise RuntimeError('UI announced a connection to a broken peer')
                try:
                    if echo():
                        raise RuntimeError('faulted peer unexpectedly answered')
                except OSError:
                    pass
                checks += 1
                time.sleep(.025)
            result = dict(unreachable=True, exposed=False, checks=checks, **resources(group, idle))
            quit_menu()
            if proc.wait(timeout=12)!=0 or traffic():
                raise RuntimeError('broken tunnel did not shut down cleanly')
            return result
        until(proc, echo, 12, .004)
        end = clock()
        net = traffic()
        if not any(rx > 0 and tx > 0 for rx, tx in net.values()):
            raise RuntimeError(f'no traffic on TUN: {net}')
        core = home / '.config/vpnrouter/bin/sing-box'
        def installed_core(pid):
            try:
                return Path('/proc',pid,'cmdline').read_bytes().split(b'\0')[0]==bytes(core)
            except (FileNotFoundError,ProcessLookupError):
                return False
        if not any(installed_core(pid) for pid in (group/'cgroup.procs').read_text().splitlines()):
            raise RuntimeError('the installed core did not serve the request')
        if not echo():
            raise RuntimeError('second routed request failed')
        result = dict(ready_ms=round((action-start)/1e6, 3), action_ms=round((end-action)/1e6, 3),
                      total_ms=round((end-start)/1e6, 3), accepted_ms=accepted,
                      servers=count, tun=list(net.values()), first_cpu_ms=cpu(group),
                      interaction='pointer' if button else 'automation')
        if not button:
            result['dispatcher_ms']=ui['dispatcher_latency_ms']
        # Include the complete startup tail, even if the tunnel answers first.
        def connected():
            if button:
                return button.connected()
            state = metrics()
            return state['is_connected'] and not state['is_connecting']
        try:
            until(proc, connected, 12, .025)
        except TimeoutError:
            if button:
                button.diagnostic('connected')
            raise
        result['settled_ms'] = ms(start)
        # Sampling on both builds found 0.86–1.10 CPU seconds in the first
        # two seconds *after* connected. Charge that work to startup on
        # every run. For sustained idle wait past the shorter polling bursts.
        tail = resources(group,8 if idle >= 10 else 2)
        result.update(settled_cpu_ms=tail['cpu_ms'],settled_rss_kib=tail['rss_kib'],
                      post_ms=tail['idle_ms'],post_cpu_ms=tail['idle_cpu_ms'])
        result.update(resources(group, idle))
        if not echo():
            raise RuntimeError('tunnel stopped during idle')
        click()
        until(proc, lambda: not traffic() and ready(), 10, .035)
        import yaml
        saved = yaml.safe_load((home/'.config/vpnrouter/config.yaml').read_text())
        expected_mode = 'split' if scenario=='split' else 'full'
        if (len(saved['vless']['servers'])!=count or saved['app']['routing_mode']!=expected_mode
                or not saved['singbox']['clash_api_secret'] or saved['schema_version']!=8):
            raise ValueError('lost settings during activation or migration')
        if scenario=='split':
            rules = [(r['action'], r['type'], r['value'], r.get('enabled',True))
                     for r in saved['app']['custom_rules']]
            if rules!=SPLIT_RULES or saved['app']['custom_rules_priority']!='custom_first':
                raise ValueError('routing priority, rules or enabled state changed after connection')
            result['rules_checked'] = len(rules)
        quit_menu()
        if proc.wait(timeout=12)!=0 or (home/'.config/vpnrouter/running.lock').exists():
            raise ValueError('desktop failed to shut down cleanly')
        result['clean_exit'] = True
        result['schema'] = saved['schema_version']
        result['runtime_core_bytes'] = core.stat().st_size
        return result
