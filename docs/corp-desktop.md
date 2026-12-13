# Corp desktop distribution

Use the shared build on native runners with a clean checkout of the exact
Business revision. The package builder takes the runtime identifier, release
version, full Business commit and a new output directory. CI runs this command
for each desktop platform. The PR outputs are test artifacts only.

```sh
python3 tools/build-corp.py linux-x64 2.52.1-r1 "$(git rev-parse HEAD)" "$RUNNER_TEMP/corp"
```

| Target | Artifact | Provisioning file |
| --- | --- | --- |
| Windows x64 | VPNRouterBusiness-update-vVERSION-win-x64.zip | %ProgramData%\VPNRouterBusiness\provisioning\business.json |
| Linux x64 | VPNRouterBusiness-vVERSION-linux-x64.tar.gz | $XDG_CONFIG_HOME/vpnrouter-business/provisioning/business.json |
| macOS Apple Silicon | VPNRouterBusiness-vVERSION-osx-arm64.zip | ~/Library/Application Support/VPNRouterBusiness/provisioning/business.json |

Each archive has a SHA-256 sidecar. Verify it before installing. Shared builds
contain no employee connection file. Administrators provision the existing
Business JSON separately, through a private channel. On Unix, create private
directories (0700) and install the file as the intended user (0600). On Linux
XDG_CONFIG_HOME defaults to ~/.config. A missing or invalid file prevents
connection. Never use a private installer as a shared release artifact.

The Windows ZIP updates an existing provisioned installation. Continue using
the private installer for enrollment. The Windows feed accepts newer stable
versions only. A candidate must never replace that feed.

On Linux extract the archive, run vpnrouter-business/VPNRouter.App as the
desktop user and approve the TUN privilege prompt when required. The support
directory contains the system broker and boot service for Super-strict mode.
Use the [broker installation instructions](../packaging/arch/README.md#super-strict-mode)
and configure the administrative group for the distribution before enabling
that mode. Only one system broker is needed per host.

On macOS install VPNRouter Business.app under Applications. The app is
ad-hoc signed. Follow the organization's software trust policy. First connect
requires the [managed helper](../packaging/macos/README.md). Its launch reads
the Business user directory and checks the staged config digest. The helper
and system tunnel are exclusive across editions. Stop the other edition
before switching. A change of helper build can require admin approval.

Unix updates replace the application while disconnected and preserve private
user data. The Windows updater and Windows diagnostics collector are specific
to Windows. Corp Android is outside this release matrix.
