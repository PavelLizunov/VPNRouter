"""Publish an approved coordinated stable draft and advance the Windows Corp feed."""
import argparse
import hashlib
import http.client
import json
from pathlib import Path
import re
import shlex
import subprocess
import sys
import tempfile

sys.dont_write_bytecode = True
import corp_release as corp
import prepare_release as release

HOST = "business-updates.ninitux.com"
BASE = f"https://{HOST}/windows-x64/"
STORE = Path(__file__).with_name("corp_feed_store.py")
MAX_PACKAGE = 512 * 1024 * 1024


def stable_version(version):
    release.validate_tag("v" + version)
    if "-" in version:
        raise ValueError("Candidates must never enter the stable Business feed.")
    return tuple(map(int, version.split(".")))


def entry(version, size, digest):
    stable_version(version)
    if type(size) is not int or not 0 < size <= MAX_PACKAGE or not re.fullmatch("[a-f0-9]{64}", digest):
        raise ValueError("Invalid Business package metadata.")
    name = corp.binaries("v" + version)["win-x64"]
    return dict(schema=1, edition="Business", architecture="win-x64", version=version, asset=name,
                url=BASE + name, size=size, sha256=digest)


def next_manifest(previous, update):
    latest = json.loads(previous)
    history = latest.pop("releases", [])
    if not isinstance(history, list) or len(history) > 12:
        raise ValueError("Invalid Business feed history.")
    versions = set()
    for item in [latest, *history]:
        if item != entry(item["version"], item["size"], item["sha256"]) or item["version"] in versions:
            raise ValueError("Unexpected or duplicate Business feed entry.")
        versions.add(item["version"])
    if latest == update:
        return previous
    if stable_version(update["version"]) <= max(map(stable_version, versions)):
        raise ValueError("Refusing a downgrade or replacement of an existing version.")
    data = json.dumps(dict(update, releases=[latest, *history[:11]]), separators=(",", ":")).encode() + b"\n"
    if len(data) > 16384:
        raise ValueError("Manifest exceeds the client limit.")
    return data


def fetch(name, target=None):
    # Match the installed client's no-redirect and same-origin admission rules.
    connection = http.client.HTTPSConnection(HOST, timeout=60)
    try:
        connection.request("GET", "/windows-x64/" + name, headers={"Cache-Control": "no-cache"})
        response = connection.getresponse()
        if response.status != 200:
            raise ValueError(f"Business feed returned HTTP {response.status}.")
        if target is None:
            body = response.read(16385)
            if len(body) > 16384:
                raise ValueError("Oversized public manifest.")
            return body
        with target.open("xb") as output:
            while block := response.read(1024 * 1024):
                if output.tell() + len(block) > MAX_PACKAGE:
                    raise ValueError("Oversized public package.")
                output.write(block)
    finally:
        connection.close()


def store(host, directory, operation, update, previous, *, package=None, manifest=None):
    args = ["python3", "-I", "-c", STORE.read_text(), directory, operation, update["asset"],
            str(update["size"]), update["sha256"], hashlib.sha256(previous).hexdigest()]
    command = ["ssh", "-T", "-oBatchMode=yes", "-oStrictHostKeyChecking=yes", "-oForwardAgent=no",
               "--", host, shlex.join(args)]
    if package:
        with package.open("rb") as stream:
            result = subprocess.run(command, stdin=stream, stdout=subprocess.PIPE, check=True, timeout=900)
    else:
        result = subprocess.run(command, input=manifest or b"", stdout=subprocess.PIPE, check=True, timeout=90)
    statuses = ("present", "missing") if operation == "preflight" else ("done",)
    for status in statuses:
        if result.stdout.strip() == f"feed-ok {operation} {update['sha256']} {status}".encode():
            return status
    raise ValueError("Feed host did not acknowledge the requested operation.")


def verified_release(tag, standard, fingerprint, *, public=False):
    current = release.api("releases/latest") if public else release.find_release(tag)
    if not current or current["tag_name"] != tag or current["prerelease"] or (public and current["draft"]):
        raise ValueError("Expected the selected stable release and channel.")
    if (current["draft"] and current.get("published_at")) or (
            "<!-- verify-release-integrity: FAILED -->" in (current.get("body") or "")):
        raise ValueError("Refusing to republish a withdrawn or flagged release.")
    business = corp.pinned_commit(release.api, tag, standard)
    assets = release.asset_records(current)
    if (assets.keys() != release.expected_inventory(tag) or
            release.stable_fingerprint(tag, standard, business, current["id"], assets) != fingerprint):
        raise ValueError("Source or release assets differ from the verified stable draft.")
    return current, assets


def publish(tag, fingerprint, host, directory):
    release.validate_tag(tag)
    stable_version(tag[1:])
    if not re.fullmatch(r"[A-Za-z0-9_][A-Za-z0-9_.-]*", host) or not directory.startswith("/"):
        raise ValueError("Specify a trusted SSH alias and absolute feed directory.")
    standard = release.command("git", "rev-parse", "HEAD")
    if release.command("git", "status", "--porcelain", "--untracked-files=all"):
        raise ValueError("Use the clean verified stable checkout.")
    current, assets = verified_release(tag, standard, fingerprint)
    name = corp.binaries(tag)["win-x64"]
    update = entry(tag[1:], assets[name]["size"], assets[name]["digest"].removeprefix("sha256:"))
    previous = fetch("latest.json")
    manifest = next_manifest(previous, update)
    with tempfile.TemporaryDirectory(prefix="vpnrouter-stable-") as working:
        package = Path(working) / name
        release.gh("release", "download", tag, "--pattern", name, "--pattern", name + ".sha256",
                   "--dir", working, timeout=release.TRANSFER_TIMEOUT)
        hashes = release.verify_artifact_files(Path(working), (name,), "Windows Corp stable")
        release.require_matching_assets(hashes, assets)
        corp.inspect_package(package, tag)
        state = store(host, directory, "preflight", update, previous)
        if current["draft"]:
            latest = release.api("releases/latest")["tag_name"]
            release.validate_tag(latest)
            if stable_version(latest[1:]) >= stable_version(tag[1:]):
                raise ValueError("Refusing to move GitHub Latest backwards.")
            checked, _ = verified_release(tag, standard, fingerprint)
            if not checked["draft"]:
                raise ValueError("Draft state changed during preflight.")
            release.gh("release", "edit", tag, "--draft=false", "--prerelease=false", "--latest")
        # A retry after publication may only finish delivery of the same public Latest.
        verified_release(tag, standard, fingerprint, public=True)
        if state == "missing":
            store(host, directory, "stage", update, previous, package=package)
        mirror = Path(working) / "public.zip"
        fetch(name, mirror)
        if mirror.stat().st_size != update["size"] or release.digest(mirror) != update["sha256"]:
            raise ValueError("Public Business ZIP differs. The feed was not advanced.")
        if manifest != previous:
            verified_release(tag, standard, fingerprint, public=True)
            store(host, directory, "activate", update, previous, manifest=manifest)
        if fetch("latest.json") != manifest:
            raise ValueError("Public Business manifest differs after activation.")
        print(f"{tag}: verified GitHub Latest and Windows Business feed.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tag")
    parser.add_argument("--verified-inventory", required=True)
    parser.add_argument("--feed-host", required=True, help="Existing SSH alias with feed directory write access")
    parser.add_argument("--feed-directory", default="/srv/vpnrouter-business-updates/windows-x64")
    args = parser.parse_args()
    try:
        publish(args.tag, args.verified_inventory, args.feed_host, args.feed_directory)
    except subprocess.SubprocessError:
        sys.exit("Transfer or publication command failed. Check the release and feed before retrying.")
    except (release.PreparationError, ValueError, OSError, http.client.HTTPException) as error:
        sys.exit(f"Stable delivery stopped: {error}")


if __name__ == "__main__":
    main()
