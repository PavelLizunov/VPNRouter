#!/bin/bash
# Run in the isolated single-tenant guest only. Keep the repository clean.
set -euo pipefail
test "$(hostname)" = perf-lab
test -f /run/first-action-lab
runner=$(cd "$(dirname "$0")" && pwd)
project=$1 base=$2 dest=$3
shift 3
export PATH="$HOME/.cargo/bin:$HOME/.dotnet:$PATH"
export DOTNET_ROOT="$HOME/.dotnet" DOTNET_CLI_TELEMETRY_OPTOUT=1
export CARGO_BUILD_JOBS=8 CARGO_INCREMENTAL=0 CARGO_NET_OFFLINE=true RUSTUP_TOOLCHAIN=1.101.0
case "$project" in
    router) repo=VPNRouter; exe=VPNRouter.App ;;
    vpnctl) repo=vpnctl; exe=vpnctld ;;
    suflyor) repo=suflyor; exe=bin/overlay-host ;;
    *) exit 64 ;;
esac
cd "$HOME/work/$repo"
test -z "$(git status --porcelain --untracked-files=no)" || { echo 'tracked edits in lab' >&2; exit 2; }
git checkout -q --detach "$base"
if (( $# )); then
    # Trial trees are private to the lab, reproducible from the recorded patches.
    index=$(mktemp -d)
    trap 'rm -r -- "$index"' EXIT
    export GIT_INDEX_FILE="$index/index"
    git read-tree "$base"
    for file; do git apply --cached --whitespace=error "$runner/cases/$project/$file.patch"; done
    tree=$(git write-tree)
    unset GIT_INDEX_FILE
    export GIT_AUTHOR_NAME='First action' GIT_AUTHOR_EMAIL='bench@localhost'
    export GIT_COMMITTER_NAME="$GIT_AUTHOR_NAME" GIT_COMMITTER_EMAIL="$GIT_AUTHOR_EMAIL"
    export GIT_AUTHOR_DATE="$(git show -s --format=%cI "$base")"
    export GIT_COMMITTER_DATE="$GIT_AUTHOR_DATE"
    commit=$(git commit-tree "$tree" -p "$base" -m "Trial $project $*")
    git checkout -q --detach "$commit"
fi
export VPNCTL_BUILD_SHA=$(git rev-parse HEAD)
out="$HOME/bin/$dest"
if [[ $project == vpnctl && ! -d "$out.migrations" ]]; then
    migrations=$(mktemp -d "$HOME/bin/schema.XXXXXXXX")
    cp crates/inventory/migrations/*.sql "$migrations/"
    mv -T "$migrations" "$out.migrations"
fi
if ! test -x "$out/$exe"; then
    tmp=$(mktemp -d "$HOME/bin/stage.XXXXXXXX")
    trap 'rm -rf -- "${index:-}" "$tmp"' EXIT
    case "$project" in
        router)
            dotnet publish VPNRouter.App/VPNRouter.App.csproj -c Release -r linux-x64 --self-contained true \
                -p:RuntimeIdentifiers=linux-x64 -p:NuGetAudit=false -o "$tmp" -m:6
            # Match the release workflow of this commit, including when a
            # later release updates its bundled core. Never time a stale one.
            workflow=.github/workflows/build-linux.yml
            version=$(awk -F'"' '/SINGBOX_VPNCTL_VER=/{print $2;exit}' "$workflow")
            expected=$(awk -F'"' '/SINGBOX_VPNCTL_SHA256=/{print $2;exit}' "$workflow")
            [[ $version =~ ^[0-9][a-zA-Z0-9.+-]*$ && $expected =~ ^[0-9a-f]{64}$ ]]
            archive="$HOME/archives/sing-box.tar.gz"
            if ! echo "$expected  $archive" | sha256sum --check --status; then
                archive="$HOME/archives/sing-box-$version-linux-amd64.tar.gz"
                if ! test -s "$archive"; then
                    curl --fail --location --silent --show-error --retry 2 \
                        "https://github.com/PavelLizunov/sing-box-vpnctl/releases/download/v$version/sing-box-$version-linux-amd64.tar.gz" \
                        -o "$archive.partial"
                    echo "$expected  $archive.partial" | sha256sum --check --status
                    mv "$archive.partial" "$archive"
                fi
                echo "$expected  $archive" | sha256sum --check --status
            fi
            tar -xOf "$archive" "sing-box-$version-linux-amd64/sing-box" >"$tmp/sing-box"
            chmod +x "$tmp/sing-box"
            cp packaging/linux/{VPNRouter.sh,vpnrouter.desktop} "$tmp/"
            cp VPNRouter.App/Assets/penguin_mascot_tile.png "$tmp/icon.png"
            sed -e "s|{VERSION}|$VPNCTL_BUILD_SHA|g" -e 's|{REPO}|PavelLizunov/VPNRouter|g' \
                packaging/linux/README.txt >"$tmp/README.txt"
            chmod +x "$tmp/VPNRouter.sh" "$tmp/VPNRouter.App"
            ;;
        vpnctl)
            export PATH="$HOME/toolchains/go1.26.1/bin:$PATH"
            export CFLAGS='-march=x86-64 -mtune=generic'
            export CFLAGS_x86_64_unknown_linux_musl="$CFLAGS" AWS_LC_SYS_CFLAGS_x86_64_unknown_linux_musl="$CFLAGS"
            export RUSTFLAGS='-C target-cpu=x86-64 -C target-feature=-avx,-avx2,-bmi1,-bmi2'
            cargo build --release --target x86_64-unknown-linux-musl --locked --offline \
                -p vpnctld --bin vpnctld -p vpnctl --bin vpnctl
            cp -a daemon/assets "$tmp/"
            install -m 755 scripts/serverscamp-replacement-probe.py "$tmp/"
            # The daemon and CLI alone are not a deployable control plane.
            # Use the verified managed core, including the exact upstream
            # archive hash required by this checkout, and its statistics tool.
            artifacts="$tmp/node-artifacts"
            mkdir "$artifacts"
            expected=$(awk -F'"' '/EXPECTED_SHA=/{print $2;exit}' tools/singbox-attr-patch/build.sh)
            if echo "$expected  $HOME/archives/sing-box.tar.gz" | sha256sum --check --status; then
                tar -xOf "$HOME/archives/sing-box.tar.gz" --wildcards '*/sing-box' >"$artifacts/sing-box"
                chmod +x "$artifacts/sing-box"
            else
                OUT="$artifacts/sing-box" TARGET_ARCH=x86_64 tools/singbox-attr-patch/build.sh
            fi
            "$artifacts/sing-box" version | grep -Fx "Revision: $(awk -F'"' '/^SOURCE_REV=/{print $2;exit}' tools/singbox-attr-patch/build.sh)"
            tools/singbox-stats-helper/build.sh "$artifacts/singbox-stats-helper"
            (cd tools/singbox-stats-helper && go mod verify)
            cp target/x86_64-unknown-linux-musl/release/{vpnctl,vpnctld} "$tmp/"
            strip --strip-unneeded "$tmp"/{vpnctl,vpnctld}
            ;;
        suflyor)
            # ort-sys needs its verified binary cache enabled, even with all
            # crates present. Use the repository's normal packaging script.
            unset CARGO_NET_OFFLINE
            export SHERPA_ONNX_ARCHIVE_DIR="$HOME/archives"
            export SUFLYOR_TTS_TARGET_DIR="$HOME/targets/tts"
            export CARGO_TARGET_DIR="$HOME/targets/suflyor-release"
            if [[ $PERF_PROFILE == screen ]]; then
                export CARGO_TARGET_DIR="$HOME/targets/suflyor"
                export CARGO_PROFILE_RELEASE_LTO=false CARGO_PROFILE_RELEASE_CODEGEN_UNITS=16
            fi
            bundle="$HOME/archives/omarchy/$dest"
            bash scripts/build-omarchy-package.sh "$bundle"
            tar -C "$tmp" --strip-components=1 -xf "$bundle"/*.tar.zst
            ;;
    esac
    test -x "$tmp/$exe"
    mv -T "$tmp" "$out"
fi
installed_tree=
if [[ $project == suflyor ]]; then
    # The installer writes two versioned plugin trees. Reproduce the project's
    # isolated XDG installer check without reloading a desktop or a live service.
    stage=$(mktemp -d)
    trap 'rm -rf -- "${index:-}" "$stage"' EXIT
    installed_tree="$stage/home"
    mkdir -m 700 "$installed_tree"
    "$runner/install-speech" "$installed_tree" "$out"
fi
python3 - "$out" "$exe" "$project" "$installed_tree" <<'PY'
import hashlib, json, pathlib, subprocess, sys
root = pathlib.Path(sys.argv[1])
binary = root / sys.argv[2]
git = lambda rev: subprocess.check_output(['git','rev-parse',rev],text=True).strip()
files = sorted(p for p in root.rglob('*') if p.is_file() and not p.is_symlink())
def sha256(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()
manifest = {str(p.relative_to(root)):sha256(p) for p in files}
extra = {}
if sys.argv[3] == 'router':
    # The desktop copies the core and the bundled Linux profile catalogues.
    extra = {'runtime/sing-box':root/'sing-box'}
    extra.update({'runtime/'+p.name:p for p in (root/'profiles').glob('*.json')
                  if p.name in ('default-linux.json','default.json')})
if sys.argv[3] == 'suflyor':
    extra = {'model/'+p.name:p for p in (pathlib.Path.home()/'models/gigaam').glob('*') if p.is_file()}
    if 'model/model.int8.onnx' not in extra:
        raise RuntimeError('local speech model missing')
manifest.update({name:sha256(p) for name,p in extra.items()})
payload = files
if sys.argv[4]:
    home = pathlib.Path(sys.argv[4])
    payload = [p for sub in ('.local/lib/suflyor-omarchy','.config/omarchy/plugins')
               for p in (home/sub).rglob('*') if p.is_file() and not p.is_symlink()]
    if not {'suflyord','suflyor-tts','suflyor-teratts','manifest.json'} <= {p.name for p in payload}:
        raise RuntimeError('missing installed speech runtime')
def size(paths):
    # Versioned Omarchy trees can share inodes. Count a hard-linked file once.
    return sum({(s.st_dev,s.st_ino):s.st_size for s in map(pathlib.Path.stat,paths)}.values())
def allocated(paths):
    return sum({(s.st_dev,s.st_ino):s.st_blocks*512 for s in map(pathlib.Path.stat,paths)}.values())
text = json.dumps(manifest,sort_keys=True).encode()
(root.parent / (root.name+'.manifest.json')).write_bytes(text)
print(json.dumps(dict(commit=git('HEAD'),tree=git('HEAD^{tree}'),binary=str(binary),
    sha256=sha256(binary),manifest_sha256=hashlib.sha256(text).hexdigest(),
    installed=size(payload)+size(extra.values()),allocated=allocated(payload)+allocated(extra.values()),
    package=size(files),payload=size(payload),
    extra=size(extra.values()),files=len(files))))
PY
