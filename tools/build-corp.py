"""Build one credential-free Corp desktop package on its native CI runner."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import plistlib
import re
import shutil
import subprocess
import sys
import tarfile
import tempfile
import zipfile

CORE = "1.14.7-vpnctl.1"
TARGETS = {
    "win-x64": ("win32", "windows-amd64", "fcc976802f0be5cbcd2f3898d6c324f01811ad2bb5a9ba9240aeb2f4e4f8883b"),
    "linux-x64": ("linux", "linux-amd64", "d806b49984a2e889a067cfc586bc3fdbcfbbc1a4811209c6872ce769c20f5a67"),
    "osx-arm64": ("darwin", "darwin-universal", "07dea36abba57ad1f3ffb5f422b33b8b39f0bf3a956fe56cb6e3063c1f77c938"),
}
RULES = {
    "geoip-ru": ("sing-geoip/c948ee42f8a031c96bda72b172dc97a9906083d5/geoip-ru.srs",
                 "77bc1d9328af24e5e79cac3e0c6e6964695a7049c4d65e4beea858f0845595eb"),
    "geosite-ru": ("sing-geosite/a1acd56b4c569db733db89c6d66ab9a3423f5a8e/geosite-tld-ru.srs",
                   "35a0d291b85d581ffd3350100db60ff0a5522827816a4fdcd32c7edc6f358dd7"),
}
SHARED = ["-p:VPNRouterEdition=Business", "-p:BusinessSharedUpdate=true"]


def run(*args, **kwargs):
    subprocess.run(args, check=True, **kwargs)


def digest(path):
    result = hashlib.sha256()
    with path.open("rb") as source:
        for block in iter(lambda: source.read(1024 * 1024), b""):
            result.update(block)
    return result.hexdigest()


def download(url, path, expected):
    run("curl", "--proto", "=https", "--proto-redir", "=https", "-fsSL", "--retry", "3",
        "--max-time", "180", "-o", path, url)
    if digest(path) != expected:
        raise ValueError(f"Checksum mismatch for {path.name}")


def native_runtime(work, app, rid):
    _, native, expected = TARGETS[rid]
    stem = f"sing-box-{CORE}-{native}"
    archive = work / (stem + (".tar.gz" if rid == "linux-x64" else ".zip"))
    download(f"https://github.com/PavelLizunov/sing-box-vpnctl/releases/download/v{CORE}/{archive.name}",
             archive, expected)
    binary = "sing-box.exe" if rid == "win-x64" else "sing-box"
    # Read only the pinned binary and its accompanying license / runtime DLLs.
    if archive.suffix == ".zip":
        with zipfile.ZipFile(archive) as z:
            for name in z.namelist():
                if re.fullmatch(re.escape(stem) + r"/(?:sing-box(?:\.exe)?|LICENSE|[\w.-]+\.dll)", name):
                    file = Path(name).name
                    (app / ("LICENSE.sing-box" if file == "LICENSE" else file)).write_bytes(z.read(name))
    else:
        with tarfile.open(archive) as z:
            (app / binary).write_bytes(z.extractfile(f"{stem}/{binary}").read())
    exe = app / binary
    exe.chmod(0o755)
    if f"sing-box version {CORE}" not in subprocess.check_output([exe, "version"], text=True).splitlines():
        raise ValueError("Native runtime identity mismatch")
    (app / "geo").mkdir(exist_ok=True)
    for name, (relative, sha) in RULES.items():
        download("https://raw.githubusercontent.com/SagerNet/" + relative, app / "geo" / (name + ".srs"), sha)


def mac_bundle(bundle, app, version):
    resources = bundle / "Contents/Resources"
    resources.mkdir()
    shutil.copyfile("VPNRouter.App/Assets/AppIcon.icns", resources / "AppIcon.icns")
    run("clang", "-std=c11", "-O2", "-Wall", "-Wextra", "-Werror", "-DVPNROUTER_BUSINESS=1",
        "-D_FORTIFY_SOURCE=2", "-fstack-protector-strong", "-Ipackaging/macos",
        "-o", app / "vpnrouter-privileged", "packaging/macos/vpnrouter-privileged.c")
    shutil.copyfile("packaging/macos/sudoers.template", app / "sudoers.template")
    info = dict(CFBundleIdentifier="com.vpnrouter.business", CFBundleName="VPNRouter Business",
                CFBundleExecutable="VPNRouter.App", CFBundlePackageType="APPL", CFBundleIconFile="AppIcon.icns",
                CFBundleShortVersionString=version, CFBundleVersion=version, NSHighResolutionCapable=True)
    (bundle / "Contents/Info.plist").write_bytes(plistlib.dumps(info))
    run("codesign", "--force", "--deep", "--sign", "-", bundle)
    run("codesign", "--verify", "--deep", "--strict", bundle)


def package(work, rid, version):
    mac = rid == "osx-arm64"
    win = rid == "win-x64"
    bundle = work / ("VPNRouter Business.app" if mac else "app")
    app = bundle / "Contents/MacOS" if mac else bundle
    run("dotnet", "publish", "VPNRouter.App/VPNRouter.App.csproj", "-c", "Release",
        "-r", rid, "--self-contained", "true", *SHARED, "-o", app)
    (app / "appsettings.json").unlink(missing_ok=True)
    for file in app.rglob("*"):
        if file.is_symlink() or file.name.lower() in {"business.json", "config.yaml", "config.json"}:
            raise ValueError("Unexpected private file or link in shared application")
    native_runtime(work, app, rid)
    receipt = dict(schema=1, edition="Business", architecture=rid, version=version, provisioning="external")
    (app / "vpnrouter-business-update.json").write_text(json.dumps(receipt), encoding="utf-8")
    env = dict(os.environ, VPNROUTER_BUSINESS_SHARED_PAYLOAD_DIR=str(app))
    if mac:
        mac_bundle(bundle, app, version)
        archive = work / f"VPNRouterBusiness-v{version}-{rid}.zip"
        run("ditto", "-c", "-k", "--keepParent", bundle, archive)
    elif win:
        archive = work / f"VPNRouterBusiness-update-v{version}-{rid}.zip"
        shutil.make_archive(str(archive.with_suffix("")), "zip", work, "app")
        env["VPNROUTER_BUSINESS_SHARED_UPDATE_ZIP"] = str(archive)
    else:
        archive = work / f"VPNRouterBusiness-v{version}-{rid}.tar.gz"
        with tarfile.open(archive, "w:gz") as tar:
            tar.add(app, arcname="vpnrouter-business")
            for name in ("vpnrouter-super-strict", "vpnrouter-super-strict.service",
                         "vpnrouter-super-strict.sudoers", "vpnrouter-super-strict.conf"):
                tar.add("packaging/arch/" + name, arcname="support/" + name)
    run("dotnet", "test", "VPNRouter.Tests/VPNRouter.Tests.csproj", "-c", "Release", *SHARED,
        "--filter", "FullyQualifiedName~BusinessUpdatePackagingContractTests.Shared|"
        "FullyQualifiedName~BusinessPolicyLaunchTests", env=env)
    return archive


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("rid", choices=TARGETS)
    parser.add_argument("version")
    parser.add_argument("commit")
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    if sys.platform != TARGETS[args.rid][0] or os.environ.get("BusinessConnectionFile"):
        raise ValueError("A native worker with no private connection input is required")
    if not re.fullmatch(r"(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:-r[1-9][0-9]*)?", args.version):
        raise ValueError("Invalid release version")
    if subprocess.check_output(["git", "rev-parse", "HEAD"], text=True).strip() != args.commit:
        raise ValueError("Unexpected Business revision")
    if subprocess.check_output(["git", "status", "--porcelain"]):
        raise ValueError("Build requires a clean checkout")
    args.output.mkdir(parents=True, exist_ok=False)
    source = Path("VPNRouter.Core/AppVersion.cs")
    original = source.read_bytes()
    stamped, count = re.subn(rb'(public static readonly string Version = ")[^"]+(";)',
                             lambda m: m[1] + args.version.encode("ascii") + m[2], original)
    if count != 1:
        raise ValueError("Unexpected version declaration")
    with tempfile.TemporaryDirectory() as tmp:
        try:
            source.write_bytes(stamped)
            archive = package(Path(tmp), args.rid, args.version)
            if source.read_bytes() != stamped:
                raise ValueError("Version changed during build")
        finally:
            source.write_bytes(original)
        run("git", "diff", "--exit-code", "--quiet", "HEAD")
        (args.output / (archive.name + ".sha256")).write_text(
            f"{digest(archive)}  {archive.name}\n", encoding="ascii")
        shutil.move(str(archive), str(args.output / archive.name))


if __name__ == "__main__":
    main()
