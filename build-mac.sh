#!/usr/bin/env bash

set -euo pipefail

if [ -z "${1:-}" ]; then
    echo "Usage: $0 <version>"
    echo "Example: $0 2.4.7"
    exit 1
fi

VERSION="$1"
MACOS_MIN=12.0
REPO_DIR="$(cd "$(dirname "$0")" && pwd)"
[[ "$VERSION" =~ ^[0-9]+[.][0-9]+[.][0-9]+(-r[1-9][0-9]*)?$ ]] || exit 2
OUT="$(cd "${2:-/tmp}" && pwd -P)"
WORK="$(mktemp -d "$OUT/vpnrouter-build.XXXXXX")"
trap 'rm -rf -- "$WORK"' EXIT
PUBLISH_DIR="$WORK/publish"
APP="$WORK/VPNRouter.app"
STAGE="$WORK/stage"
DMG="$WORK/VPNRouter-v${VERSION}-mac.dmg"
ZIP="$WORK/VPNRouter-v${VERSION}-mac.zip"

echo "[1/5] Preparing private workspace..."
for file in "$DMG" "$ZIP"; do
    dest="$OUT/${file##*/}"
    if [[ -e "$dest" || -L "$dest" ]]; then
        echo "Refusing to replace $dest. Select an empty output directory." >&2
        exit 1
    fi
done

echo "[2/5] dotnet publish (osx-arm64, self-contained)..."
dotnet publish "$REPO_DIR/VPNRouter.App/VPNRouter.App.csproj" \
    -c Release -r osx-arm64 --self-contained -p:RuntimeIdentifiers=osx-arm64 \
    --disable-build-servers -o "$PUBLISH_DIR" 2>&1 | tail -10

# Match build.ps1: strip runtime debugger and symbol files not used at runtime.
rm -f "$PUBLISH_DIR"/*.pdb \
    "$PUBLISH_DIR/createdump" \
    "$PUBLISH_DIR/libmscordaccore.dylib" \
    "$PUBLISH_DIR/libmscordbi.dylib"

echo "[3/5] Building .app bundle..."
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -R "$PUBLISH_DIR/." "$APP/Contents/MacOS/"
chmod +x "$APP/Contents/MacOS/VPNRouter.App"
cp "$REPO_DIR/VPNRouter.App/Assets/AppIcon.icns" "$APP/Contents/Resources/AppIcon.icns"

echo "    sing-box-vpnctl: downloading darwin-universal release..."
SB_DARWIN_VER="1.14.10-vpnctl.2"
SB_DARWIN_SHA256="3135aa8bd57b1460aa05fcb3ca0871ae9781291bba374d7e16df3c51f09c2040"
SB_DARWIN_ZIP="$WORK/sing-box-${SB_DARWIN_VER}-darwin-universal.zip"
if [[ -n "${VPNROUTER_MAC_CACHE:-}" && -f "$VPNROUTER_MAC_CACHE/${SB_DARWIN_ZIP##*/}" ]]; then
  cp "$VPNROUTER_MAC_CACHE/${SB_DARWIN_ZIP##*/}" "$SB_DARWIN_ZIP"
else
  curl -qfsSL --retry 2 --connect-timeout 15 --max-time 180 -o "$SB_DARWIN_ZIP" \
    "https://github.com/PavelLizunov/sing-box-vpnctl/releases/download/v${SB_DARWIN_VER}/sing-box-${SB_DARWIN_VER}-darwin-universal.zip"
fi
if command -v sha256sum >/dev/null 2>&1; then
  echo "${SB_DARWIN_SHA256}  ${SB_DARWIN_ZIP}" | sha256sum -c -
else
  echo "${SB_DARWIN_SHA256}  ${SB_DARWIN_ZIP}" | shasum -a 256 -c -
fi
unzip -q -o "$SB_DARWIN_ZIP" -d "$WORK"
cp "$WORK/sing-box-${SB_DARWIN_VER}-darwin-universal/sing-box" "$APP/Contents/MacOS/sing-box"
rm -f "$SB_DARWIN_ZIP"
chmod +x "$APP/Contents/MacOS/sing-box"
xattr -d com.apple.quarantine "$APP/Contents/MacOS/sing-box" 2>/dev/null || true
echo "    sing-box-vpnctl bundled ($(stat -f%z "$APP/Contents/MacOS/sing-box" 2>/dev/null || stat -c%s "$APP/Contents/MacOS/sing-box") bytes)"

cat > "$WORK/smoke.json" <<'JSON'
{
  "log": { "level": "info" },
  "dns": { "servers": [{ "tag": "default", "type": "udp", "server": "1.1.1.1" }], "rules": [] },
  "inbounds": [],
  "outbounds": [{ "type": "direct", "tag": "direct" }],
  "route": { "rules": [], "final": "direct" }
}
JSON
"$APP/Contents/MacOS/sing-box" check -c "$WORK/smoke.json"

echo "    vpnrouter-privileged: compiling managed helper..."
clang -std=c11 -O2 -Wall -Wextra -Werror -arch arm64 -mmacosx-version-min="$MACOS_MIN" \
    -D_FORTIFY_SOURCE=2 -fstack-protector-strong \
    -I "$REPO_DIR/packaging/macos" \
    -o "$APP/Contents/MacOS/vpnrouter-privileged" \
    "$REPO_DIR/packaging/macos/vpnrouter-privileged.c"
# Check the linked binary as well as the requested compiler target.
helper_min="$(otool -arch arm64 -l "$APP/Contents/MacOS/vpnrouter-privileged" |
    awk '$1 == "minos" { print $2 }')"
if [[ "$helper_min" != "$MACOS_MIN" ]]; then
    echo "Expected helper deployment target $MACOS_MIN, got '$helper_min'." >&2
    exit 1
fi
chmod +x "$APP/Contents/MacOS/vpnrouter-privileged"
cp "$REPO_DIR/packaging/macos/sudoers.template" "$APP/Contents/MacOS/sudoers.template"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key><string>VPNRouter</string>
    <key>CFBundleDisplayName</key><string>Virtual Penguin Network</string>
    <key>CFBundleIdentifier</key><string>com.vpnrouter.app</string>
    <key>CFBundleVersion</key><string>${VERSION}</string>
    <key>CFBundleShortVersionString</key><string>${VERSION}</string>
    <key>CFBundleExecutable</key><string>VPNRouter.App</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleIconFile</key><string>AppIcon</string>
    <key>LSMinimumSystemVersion</key><string>${MACOS_MIN}</string>
    <key>NSHighResolutionCapable</key><true/>
    <key>LSUIElement</key><false/>
</dict>
</plist>
PLIST
plutil "$APP/Contents/Info.plist" > /dev/null

echo "[4/5] Staging DMG contents..."
mkdir -p "$STAGE"
cp -R "$APP" "$STAGE/"
ln -s /Applications "$STAGE/Applications"

if [ ! -f "$REPO_DIR/VPNRouter.App/Assets/InstallGuide.html" ]; then
    echo "ERROR: InstallGuide.html missing from repo. Don't ship DMG without it."
    exit 2
fi
cp "$REPO_DIR/VPNRouter.App/Assets/InstallGuide.html" "$STAGE/InstallGuide.html"

echo "    Contents:"
ls -la "$STAGE"

echo "[5/5] Creating DMG + zip..."
# Build HFS+ directly. create -srcfolder mounts an intermediate volume
# under /Volumes, which is unavailable to the private worker.
hdiutil makehybrid -hfs -hfs-volume-name "VPNRouter ${VERSION}" -o "$WORK/source.dmg" "$STAGE"
hdiutil convert "$WORK/source.dmg" -format UDZO -o "$DMG"
ditto -c -k --keepParent "$APP" "$ZIP"

hdiutil verify "$DMG"
unzip -tq "$ZIP"
for file in "$DMG" "$ZIP"; do
    # Atomic no-replace publication on the same volume.
    ln "$file" "$OUT/"
    ls -la "$OUT/${file##*/}"
done
