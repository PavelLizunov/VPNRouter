# VPNRouter Headless for Arch Linux

Builds `vpnrouter-headless-0.1.0.r<run_number>.g<sha7>-<run_attempt>-x86_64.pkg.tar.zst` for the Omarchy plugin.
The package ships `/usr/lib/systemd/user/vpnrouter-headless.service`, running
Headless as the logged-in user with `--service`. The coordinated plugin starts
that unit on demand and attaches to its private Unix socket. It is not enabled
at boot. A separate system unit restores the firewall only when Super-strict mode was enabled. Older plugins can still use
`--stdio`. See [session modes](../../VPNRouter.Headless/README.md#usage).

## Subscription recovery

Choose **Auto-select** on Home to connect to a verified subscription server
and keep checking that route. When it stops carrying traffic, Headless checks
the alternatives before switching. A failed replacement retains the previous
selection. Choosing an individual server pins it again. The separate one-time
selection command also leaves a manual pin. An existing manual choice survives
the package upgrade.

## Build

Use an Arch CI container or build worker with base-devel, Python, git, libarchive,
libcap, acl and the .NET SDK selected by `global.json`. The driver supports
`DOTNET_ROOT` for a private SDK install. It runs makepkg as an unprivileged user.

```bash
python3 packaging/arch/build_package.py \
  --repo "$PWD" --source-sha "$(git rev-parse HEAD)" \
  --work-dir /absolute/path/to/new-build-directory \
  --run-number "$GITHUB_RUN_NUMBER" --run-attempt "$GITHUB_RUN_ATTEMPT"
```

`--source-sha` defaults to the checkout HEAD. The driver exports that commit,
publishes framework-dependent linux-x64, verifies pinned native archives,
assembles and inspects the package, and writes its SHA256 sidecar. The manifest
records `source_commit`, `package_version`, `package_release`, `ci_run_number`,
`ci_run_attempt`, runtime archive hashes, file inventory and build tools. The
required positive decimal `--run-number` determines pkgver; `--run-attempt`
(default 1) determines pkgrel. Identical inputs reproduce the version; later
workflow runs or rerun attempts compare newer in pacman.
`--work-dir` must be new and absolute. `--archive-cache` optionally reads an
existing directory of verified archives.

The package uses sing-box-vpnctl 1.14.10-vpnctl.2 linux-amd64 with TrustTunnel
and Mieru. Its archive hash matches
[the desktop Linux workflow](../../.github/workflows/build-linux.yml).
The [Arch CI workflow](../../.github/workflows/arch-headless.yml) builds from
`github.sha`, installs and upgrades the result with pacman, verifies capabilities,
and exercises the installed backend as a non-root wheel member with `installed_smoke.py --offline`
(protocol, first-launch diagnostics and runtime policy, without starting TUN).
The smoke script retains its separate TUN lifecycle mode for explicitly authorized
network acceptance. Its artifact is
`vpnrouter-headless-arch-0.1.0.r<run_number>.g<sha7>-<run_attempt>`.

## Install and verify

When updating an existing plugin, disconnect in its panel, disable it with
`omarchy plugin disable io.github.pavellizunov.vpnrouter`, and stop the unit if
installed (`systemctl --user stop vpnrouter-headless.service`). An older package
has no unit: use `pgrep -a -u "$(id -u)" -f '(^|[ /])VPNRouter[.]Headless([.]dll)? --stdio( |$)'`
to find a remaining legacy helper, terminate only its listed PID with
`kill -TERM PID`, and wait for exit. Service masking cannot stop a shell-owned
stdio helper. Do this before replacing old assemblies, even if the VPN was
already disconnected. If an old helper leaves a TUN briefly, wait for it to
vanish before connecting the replacement.

### First installation and approval

An administrator must obtain the restricted package from a trusted distribution
channel independently of the plugin. Verify the publisher and exact source
revision, the successful Arch workflow on main and the archive SHA256 in
administrator-controlled storage. The same-directory sidecar detects accidental
corruption only. Never authorize a digest copied from the desktop bundle or an
unverified local download. If the trusted channel cannot be established, stop.

For the first installation use the authenticated system package through the
administrator's package manager, with its dependencies. Keep the archive in a
root-only directory from verification through installation. The package must
provide `vpnrouter-headless-restricted=1` and install the system verifier
`/usr/lib/vpnrouter/install-headless`. No approval file is created by the package.
The plugin cannot perform this bootstrap. Existing legacy installations require
this same administrative upgrade. A plugin update cannot change old file rights.

For each subsequent offline update, the administrator may approve **one**
archive by placing its independently verified SHA256 in
`/etc/vpnrouter-headless.sha256` as 64 lowercase hex digits and an optional
newline. Use a regular root-owned file with mode 0644, replace it atomically in
`/etc` and remove it when approval is withdrawn. Never give write access to the
desktop account. This is a local authorization policy, not a publisher signature.
Install missing system dependencies separately before updating.

After disconnecting, reopen the panel and confirm the update through the
system prompt. The unprivileged client opens the input. The installed verifier
takes no arguments, stages at most 128 MiB in a private directory under `/run`,
closes the writer and verifies the copy before reading package metadata. It
checks identity, policy marker, dependencies and version, then passes only this
copy to pacman. A second verifier cannot run concurrently. A refused approval,
failed hook, unexpected installed version or missing runtime rights must not
be reported as success. The temporary copy is removed at normal exit, including
error exits. A rollback requires a separately verified restricted package and
an explicit administrator-managed transaction. The desktop path refuses downgrades.

### Check the installation

Expect `root:wheel:750` and `cap_net_admin,cap_net_raw=ep`. Check as an existing
local administrator, running the service without root privileges.

```bash
pacman -Q vpnrouter-headless
stat -c '%U:%G:%a' /usr/lib/vpnrouter-headless/runtime/sing-box
getcap /usr/lib/vpnrouter-headless/runtime/sing-box
systemctl --user daemon-reload
systemctl --user start vpnrouter-headless.service
{ printf '%s\n' '{"v":1,"id":"check-1","method":"snapshot","params":{}}'; sleep 2; } | \
  /usr/lib/vpnrouter-headless/VPNRouter.Headless --attach
```

Run the attach diagnostic while the plugin is disabled: there is only one
controller. With an enabled plugin, `controller_busy` is expected; use
`systemctl --user is-active vpnrouter-headless.service` instead. Do not start a
second stdio backend with the same data directory beside the service.
Update the plugin from its coordinated branch, remove any plugin-local payload
with `./setup --remove` from the installed plugin directory, rescan/enable it,
and cold-restart the shell once to load the new transport. A local payload takes
priority over this package and retains stdio lifetime. See the plugin's
[EN](https://github.com/PavelLizunov/omarchy-vpnrouter/blob/main/docs/guide.md#upgrading-an-existing-installation)
and [RU](https://github.com/PavelLizunov/omarchy-vpnrouter/blob/main/docs/guide.ru.md#обновление-существующей-установки)
upgrade sequence.

The unit is part of `graphical-session.target`: logout stops the VPN even with
user lingering enabled. Shell/plugin reload only detaches the controller. A
service crash triggers up to three restarts per minute, with a two-second delay;
the new session starts disconnected. The whole service cgroup receives SIGTERM
on stop, allowing sing-box to remove its TUN and routes.

During package upgrade, the service is runtime-masked for every existing user
manager before files are replaced, including inactive services that the panel
could otherwise start during extraction. Running services are stopped; after
capabilities are restored the transaction's masks are removed, and only
previously active services are explicitly started, disconnected. A runtime mask
that the caller set before the transaction is preserved; masks recorded by an
interrupted package transaction are recovered instead. The panel retries its attachment. Removal stops them without restarting.
An interrupted transaction may leave a runtime mask; finish/reinstall the package
or run `systemctl --user unmask --runtime vpnrouter-headless.service` before
starting it again.

Dependencies include glibc, gcc-libs, libcap, libarchive, acl, iproute2,
nftables, Python, sudo, systemd and .NET runtime >=10 and <11. During both
installation and upgrade the hook sets ownership to `root:wheel`, removes
extended ACLs and restricts execution to mode 0750 **before** assigning
`cap_net_admin,cap_net_raw+ep`. The client must already be a local administrator
in wheel. Do not grant administrative membership solely for VPN use.
A private controller socket does not restrict direct access to the executable.

Package inspection checks the exact hook, installer, user unit and firewall
files. Production requires a regular, root-owned 0750 runtime with effective
and permitted CAP_NET_ADMIN. Ancestors must be root-owned and protected
against group and other writes. Symlinks are rejected. NET_RAW is optional
for the runtime policy. Test-file policies retain their SHA checks.

A disconnected snapshot can report `capabilities.connect=true` after these
checks. A failure sets it false and includes `unavailableReason`, also shown
by HealthCheck. Reinstall the verified package on a filesystem supporting
extended attributes to repair rights. Never assign capabilities manually.
Connect and disconnect never invoke an interactive privilege prompt and
missing privileges are reported instead. NoNewPrivs/user namespaces can
prevent file capabilities from taking effect. Kill switch and DNS lockdown
remain false on Linux. The ownership lock coordinates cooperating processes of
the same UID. Installed-owner traffic routing and plugin loading require their
own end-to-end checks.

The package installs `49-vpnrouter-headless-resolved.rules` under
`/usr/share/polkit-1/rules.d`. Only an active local session can set DNS servers,
set routing domains or revert DNS on the `VPNRouter-TUN` link. Generated full
tunnels steer resolved through the virtual TUN peer with routing domain `~.`;
DHCP DNS on private LAN routes would otherwise bypass the TUN. Exclude-app and
strict-DNS sessions use the same steering. Physical-link DNS is unchanged and
resolved removes the per-link settings when the TUN disappears. A restart reapplies
them. This does not block applications using their own resolvers, and does not
enable the DNS-lockdown capability. Without resolved or this local-session grant,
steering fails without opening an authentication dialog and is logged.

## Super-strict mode

The packaged helper `/usr/lib/vpnrouter/super-strict` runs through a no-argument
sudoers grant for wheel on Arch and sudo on Debian. Only a local administrator
can enable this host-wide mode. Applications send typed endpoint data on stdin.
The helper builds its own rules and accepts no nft commands. A root-owned record
tracks the activating UID. The same UID or root can disable protection. When
recovering manually, run `sudo /usr/lib/vpnrouter/super-strict --remove` as an
administrator and turn off the saved setting before restarting the client.

An early systemd unit restores the disconnected block on boot. Stopping the
user service leaves it active. The filter covers host IP traffic, forwarded IP
traffic and bridge forwarding. This can interrupt LAN access, bridged guests and
existing connections, including remote administration. Only loopback, necessary
link control, the TUN and marked first-hop transports are allowed. The broker
resolves VPN server names over TLS to Cloudflare using its own marked socket.
Ordinary DNS follows the tunnel. No host DNS whitelist is installed.

Run `python3 packaging/arch/tests/super_strict_netns.py` for the isolated
Linux packet test. It requires user and network namespaces, nft, iproute2,
ping and /dev/net/tun. It creates no VPN connection.

## Package evidence

The manifest verifies file hashes and modes; ELF dependencies are inventoried
with readelf. Managed and native notice evidence is collected offline from the
source, SDK and [notice catalog](notices/catalog.json). Native corresponding
source coverage remains partial; this CI artifact is
not a tagged release and does not claim complete license inventory.
