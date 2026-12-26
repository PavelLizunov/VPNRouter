#!/usr/bin/env python3
"""Build the two unprivileged Android leak-probe APKs for CI emulator testing."""

from __future__ import annotations

import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from zipfile import ZIP_DEFLATED, ZIP_STORED, ZipFile, ZipInfo


PROBE_ROOT = Path(__file__).resolve().parent / "probe"
PACKAGES = (
    ("allowed", "com.vpnrouter.leakprobe.allowed"),
    ("excluded", "com.vpnrouter.leakprobe.excluded"),
)


def run(cmd, *, cwd=None):
    print("+", " ".join(str(c) for c in cmd), flush=True)
    subprocess.run([str(c) for c in cmd], cwd=cwd, check=True)


def sdk_root():
    sdk = os.environ.get("ANDROID_HOME") or os.environ.get("ANDROID_SDK_ROOT")
    if not sdk or not Path(sdk).is_dir():
        raise RuntimeError("ANDROID_HOME / ANDROID_SDK_ROOT is not set")

    return Path(sdk)


def find_sdk_tools():
    sdk = sdk_root()
    build_tools_root = sdk / "build-tools"
    build_tools = sorted((p for p in build_tools_root.iterdir() if p.is_dir()), reverse=True)
    if not build_tools:
        raise RuntimeError(f"No Android build-tools found under {build_tools_root}")
    bt = build_tools[0]

    platforms_root = sdk / "platforms"
    platforms = sorted(
        (p for p in platforms_root.iterdir() if p.is_dir() and (p / "android.jar").is_file()),
        key=lambda p: int(p.name.removeprefix("android-")) if p.name.removeprefix("android-").isdigit() else 0,
        reverse=True,
    )
    if not platforms:
        raise RuntimeError(f"No Android platforms with android.jar found under {platforms_root}")
    android_jar = platforms[0] / "android.jar"

    clang = find_ndk_clang(sdk)
    if clang is None:
        raise RuntimeError("No executable x86_64-linux-android23-clang found in the Android NDK")
    return bt, android_jar, clang


def find_ndk_clang(sdk: Path) -> Path | None:
    ndk_candidates = []
    for env_name in ("ANDROID_NDK_HOME", "ANDROID_NDK_ROOT", "ANDROID_NDK"):
        val = os.environ.get(env_name)
        if val:
            ndk_candidates.append(Path(val))
    ndk_dir = sdk / "ndk"
    if ndk_dir.is_dir():
        ndk_candidates.extend(sorted((p for p in ndk_dir.iterdir() if p.is_dir()), reverse=True))
    ndk_bundle = sdk / "ndk-bundle"
    if ndk_bundle.is_dir():
        ndk_candidates.append(ndk_bundle)

    for cand in dict.fromkeys(ndk_candidates):
        c = cand / "toolchains/llvm/prebuilt/linux-x86_64/bin/x86_64-linux-android23-clang"
        if not c.is_file() or not os.access(c, os.X_OK):
            continue
        # The NDK wrapper can outlive the compiler it launches on a partial install.
        try:
            subprocess.run([c, "--version"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                           timeout=10, check=True)
        except (OSError, subprocess.SubprocessError):
            continue
        return c
    return None


def build_shared_payload(work: Path, bt: Path, android_jar: Path, clang: Path):
    # 1. Compile JNI native library for x86_64
    lib_out = work / "libprobe.so"
    run([
        clang,
        "-shared",
        "-fPIC",
        "-O2",
        "-Wall",
        "-Wextra",
        "-Werror",
        PROBE_ROOT / "jni/probe.c",
        "-o",
        lib_out,
    ])

    # 2. Compile Java classes targeting bytecode 8 (compatible with Android API 23..36)
    classes_dir = work / "classes"
    classes_dir.mkdir()
    java_sources = sorted((PROBE_ROOT / "src").rglob("*.java"))
    run([
        "javac",
        "--release",
        "8",
        "-cp",
        android_jar,
        "-d",
        classes_dir,
        *java_sources,
    ])

    # 3. Convert .class files to classes.dex using d8
    dex_dir = work / "dex"
    dex_dir.mkdir()
    class_files = sorted(classes_dir.rglob("*.class"))
    run([
        bt / "d8",
        "--min-api",
        "23",
        "--lib",
        android_jar,
        "--output",
        dex_dir,
        *class_files,
    ])
    dex_file = dex_dir / "classes.dex"
    if not dex_file.is_file():
        raise RuntimeError("d8 did not produce classes.dex")

    # 4. Generate ephemeral debug signing keystore
    keystore = work / "probe-debug.keystore"
    run([
        "keytool",
        "-genkeypair",
        "-v",
        "-keystore",
        keystore,
        "-storepass",
        "android",
        "-keypass",
        "android",
        "-alias",
        "probe",
        "-keyalg",
        "RSA",
        "-keysize",
        "2048",
        "-validity",
        "30",
        "-dname",
        "CN=VPNRouter LeakProbe,O=VPNRouter,C=US",
    ])
    return lib_out, dex_file, keystore


def build_probe_apk(
    work: Path,
    bt: Path,
    android_jar: Path,
    lib_out: Path,
    dex_file: Path,
    keystore: Path,
    role: str,
    package_name: str,
    output_dir: Path,
) -> Path:
    stage = work / role
    stage.mkdir()
    manifest_tpl = (PROBE_ROOT / "AndroidManifest.xml.in").read_text(encoding="utf-8")
    manifest = stage / "AndroidManifest.xml"
    manifest.write_text(manifest_tpl.replace("__PACKAGE__", package_name), encoding="utf-8")

    linked_apk = stage / "linked.apk"
    run([
        bt / "aapt2",
        "link",
        "-I",
        android_jar,
        "--manifest",
        manifest,
        "-o",
        linked_apk,
    ])

    assembled_apk = stage / "assembled.apk"
    shutil.copy2(linked_apk, assembled_apk)
    with ZipFile(assembled_apk, "a", compression=ZIP_DEFLATED) as zf:
        zf.write(dex_file, "classes.dex")
        so_info = ZipInfo("lib/x86_64/libprobe.so")
        so_info.compress_type = ZIP_STORED
        zf.writestr(so_info, lib_out.read_bytes())

    aligned_apk = stage / "aligned.apk"
    run([bt / "zipalign", "-f", "-p", "4", assembled_apk, aligned_apk])

    final_apk = output_dir / f"leakprobe-{role}.apk"
    run([
        bt / "apksigner",
        "sign",
        "--ks",
        keystore,
        "--ks-pass",
        "pass:android",
        "--key-pass",
        "pass:android",
        "--ks-key-alias",
        "probe",
        "--out",
        final_apk,
        aligned_apk,
    ])
    run([bt / "apksigner", "verify", final_apk])
    return final_apk


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--out-dir", type=Path)
    mode.add_argument("--check-ndk", action="store_true", help="Print the probe compiler path if available")
    args = parser.parse_args()
    if args.check_ndk:
        compiler = find_ndk_clang(sdk_root())
        if compiler is None:
            return 1
        print(compiler)
        return 0

    args.out_dir.mkdir(parents=True, exist_ok=True)

    bt, android_jar, clang = find_sdk_tools()
    with tempfile.TemporaryDirectory(prefix="leakprobe-build-") as tmp:
        work = Path(tmp)
        lib_out, dex_file, keystore = build_shared_payload(work, bt, android_jar, clang)
        for role, pkg in PACKAGES:
            apk = build_probe_apk(work, bt, android_jar, lib_out, dex_file, keystore, role, pkg, args.out_dir)
            print(f"Built {apk} ({apk.stat().st_size} bytes)", flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
