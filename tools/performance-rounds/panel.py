"""Additional user-path check with the actual Omarchy service, bar and shell."""
from pathlib import Path
import json
import os
import shutil
import subprocess

TOOLS = Path.home() / 'toolchains/qs'


def prepare(binary, home):
    shell = home / 'shell'
    shell.mkdir()
    for part in ('Commons', 'Ui'):
        shutil.copytree(TOOLS/'shell'/part, shell/part)
    subprocess.run([Path(__file__).with_name('install-speech'),home,binary.parents[1]],
                   check=True,timeout=30)
    registry = home/'.config/omarchy/plugins/io.github.pavellizunov.suflyor'
    entry = json.loads((registry/'manifest.json').read_text())['entryPoints']['service']
    plugin = (registry/entry).resolve().parent
    if not plugin.is_relative_to(registry) or not (plugin/'bin/suflyord').is_file():
        raise ValueError('incomplete installed plugin')
    # This shell imports a local plugin directory. Use exactly the versioned
    # sources and executable wrapper selected by the installed manifest.
    shutil.copytree(plugin, shell/'plugin')
    shutil.copyfile(Path(__file__).with_name('panel.qml'),shell/'shell.qml')


def command(home, env):
    env.update(WAYLAND_DISPLAY=os.environ['WAYLAND_DISPLAY'], QT_QPA_PLATFORM='wayland',
               OMARCHY_PATH=str(TOOLS))
    return Path('/usr/bin/dbus-run-session'),[TOOLS/'start','--no-color','-p',home/'shell']


def capture(home,cold):
    bundle = Path.home()/'toolchains/sway/usr'
    dest = home / ('cold.png' if cold else 'repeat.png')
    subprocess.run([bundle/'bin/grim',dest],check=True,env=dict(os.environ,
                   LD_LIBRARY_PATH=str(bundle/'lib/x86_64-linux-gnu')))
