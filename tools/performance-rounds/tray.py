"""A private StatusNotifier host for an actual desktop Exit between launches."""
import contextlib
import subprocess
import threading

import dbus
import dbus.service
from dbus.mainloop.glib import DBusGMainLoop
from gi.repository import GLib

WATCHER = 'org.kde.StatusNotifierWatcher'
PROPERTIES = 'org.freedesktop.DBus.Properties'


class Watcher(dbus.service.Object):
    item = None

    @dbus.service.method(WATCHER, in_signature='s', out_signature='', sender_keyword='sender')
    def RegisterStatusNotifierItem(self, service, sender=None):
        if str(service).startswith('/'):
            self.item = (sender, str(service))
        else:
            self.item = (str(service), '/StatusNotifierItem')

    @dbus.service.method(PROPERTIES, in_signature='s', out_signature='a{sv}')
    def GetAll(self, interface):
        return dict(IsStatusNotifierHostRegistered=True, ProtocolVersion=dbus.Int32(0),
                    RegisteredStatusNotifierItems=dbus.Array([],signature='s'))

    @dbus.service.method(PROPERTIES, in_signature='ss', out_signature='v')
    def Get(self, interface, name):
        return self.GetAll(interface)[name]


@contextlib.contextmanager
def session(env):
    with subprocess.Popen(['dbus-daemon','--session','--nofork','--print-address=1'],
                          stdout=subprocess.PIPE, text=True) as daemon:
        try:
            address = daemon.stdout.readline().strip()
            env['DBUS_SESSION_BUS_ADDRESS']=address
            bus = dbus.bus.BusConnection(address, mainloop=DBusGMainLoop())
            bus.request_name(WATCHER)
            host = Watcher(bus,'/StatusNotifierWatcher')
            loop = GLib.MainLoop()
            thread = threading.Thread(target=loop.run, daemon=True)
            thread.start()
            def exit_menu():
                if not host.item:
                    raise RuntimeError('no desktop tray registered')
                client = dbus.bus.BusConnection(address)
                try:
                    owner,path = host.item
                    obj = client.get_object(owner,path,introspect=False)
                    menu_path = dbus.Interface(obj,PROPERTIES).Get('org.kde.StatusNotifierItem','Menu',signature='ss')
                    obj = client.get_object(owner,menu_path,introspect=False)
                    menu = dbus.Interface(obj,'com.canonical.dbusmenu')
                    _,tree = menu.GetLayout(0,-1,['label'],signature='iias')
                    items = {str(node[1].get('label','')):node[0] for node in tree[2]}
                    choices = [value for key,value in items.items() if key.replace('_','') in ('Exit','Выход')]
                    if len(choices)!=1:
                        raise RuntimeError(f'unexpected tray menu: {list(items)}')
                    item = choices[0]
                    menu.Event(item,'clicked',dbus.Int32(0,variant_level=1),dbus.UInt32(0),
                               signature='isvu',ignore_reply=True)
                    client.flush()
                finally:
                    client.close()
            try:
                yield exit_menu
            finally:
                loop.quit()
                thread.join(2)
                bus.close()
        finally:
            daemon.terminate()
