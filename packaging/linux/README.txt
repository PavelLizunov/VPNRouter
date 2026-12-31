VPNRouter v{VERSION} (Linux BETA)
================================

First-time setup:

1. Extract:
     tar -xzf VPNRouter-v{VERSION}-linux.tar.gz
     cd VPNRouter

2. Make launcher executable (tar should preserve this, but just in case):
     chmod +x VPNRouter.sh VPNRouter.App

3. Run:
     ./VPNRouter.sh

4. Optional — menu entry:
     cp vpnrouter.desktop ~/.local/share/applications/
     cp icon.png ~/.local/share/icons/hicolor/256x256/apps/vpnrouter.png
     update-desktop-database ~/.local/share/applications/


Elevation (passwordless since v2.28.0)
--------------------------------------
The .deb package runs /opt/vpnrouter/sing-box directly. Its
post-install hook applies and checks these POSIX capabilities:

    cap_net_admin + cap_net_bind_service

These let sing-box create a TUN adapter and bind low ports as your
usual user. Update a package managed by dpkg through APT. Reinstall
the package if the program reports that it cannot verify sing-box.
The installed directory and executable must remain owned by root.

Manual installations under /opt/vpnrouter or /usr/local/vpnrouter
require an administrator-approved update helper. The archive includes
it. If a previous manual installation is missing the helper, extract the
current archive as administrator into the same directory. Use
--strip-components=1 when extracting directly into that directory.
Updates in your own writable directory do not need this helper.

tar.gz users: run setcap once to unlock passwordless mode —

     sudo setcap cap_net_admin,cap_net_bind_service=+eip ~/.config/vpnrouter/bin/sing-box

AppImage users: AppImage is a read-only squashfs so setcap on the
embedded binary is impossible. An unsandboxed AppImage falls back to
the host pkexec, which pops a GUI password prompt via your desktop
polkit agent.

Do not wrap the AppImage in bubblewrap or a user namespace when using
host TUN mode. In particular, NixOS appimageTools.wrapType2 cannot
grant the launched sing-box permission to create the host TUN
interface: a visible file capability does not override NoNewPrivs or
the user-namespace boundary. Use a native package that deploys and
grants capability to a verified sing-box binary outside that sandbox.

If both capability and pkexec are unavailable (headless distro with no
polkit agent), you can still run VPNRouter.App, but Connect will fail
with a clear error. Install a polkit agent (e.g. policykit-1) or apply
setcap manually to proceed.


GNOME users — tray icon
-----------------------
GNOME doesn't show system-tray icons by default. Install the
AppIndicator / KStatusNotifierItem Support extension from
https://extensions.gnome.org/extension/615/appindicator-support/ to see
the VPNRouter tray icon. KDE / XFCE / Cinnamon work out of the box.


sing-box binary
---------------
All Linux packages include sing-box next to VPNRouter.App. The portable
tar.gz and AppImage builds deploy it into ~/.config/vpnrouter/bin/ on
first run. The .deb keeps the protected copy in /opt/vpnrouter.


What's not in this BETA
-----------------------
  * Zapret DPI bypass (Windows-only for now — winws.exe via Cygwin)
  * Telegram proxy (Python-embeddable path is Windows-only)
  * systemd service / boot autostart — the .deb does NOT install a systemd
    unit; session autostart via the .desktop entry works
  * DNS-leak lockdown / firewall kill-switch (Windows + macOS only; not on Linux)
  * AppImage self-update - download a new AppImage to replace the old one.
    Use APT for the .deb package. A writable tar.gz install can update in place.

The bundled Linux core supports TrustTunnel, Mieru, and the native DNSTT and
Soar DNS transports.


Questions / bugs
----------------
https://github.com/{REPO}/issues
