"""Validate the Business source paired with a Standard tag and its shared packages."""
import ast
import base64
import json
from pathlib import Path, PurePosixPath
import re
import stat
import tarfile
import zipfile

ROOT = Path(__file__).resolve().parents[2]
WORKFLOW = "build-corp.yml"
LAYOUT = {
    "win-x64": ("VPNRouterBusiness-update-{}-win-x64.zip", "app"),
    "linux-x64": ("VPNRouterBusiness-{}-linux-x64.tar.gz", "vpnrouter-business"),
    "osx-arm64": ("VPNRouterBusiness-{}-osx-arm64.zip", "VPNRouter Business.app/Contents/MacOS"),
}


def binaries(tag):
    return {rid: pattern.format(tag) for rid, (pattern, _) in LAYOUT.items()}


def annotation(tag, commit):
    return f"Release {tag}\n\nBusiness-Commit: {commit}"


def pinned_commit(api, tag, standard):
    ref = api(f"git/ref/tags/{tag}")["object"]
    if ref["type"] != "tag":
        raise ValueError("Coordinated releases require an annotated tag.")
    obj = api(f"git/tags/{ref['sha']}")
    binding = re.findall(r"^Business-Commit: ([a-f0-9]{40})$", obj["message"], re.MULTILINE)
    if (obj["tag"] != tag or obj["object"]["type"] != "commit" or obj["object"]["sha"] != standard
            or len(binding) != 1 or obj["message"].count("Business-Commit:") != 1):
        raise ValueError(f"{tag}: missing or ambiguous source pairing. Prepare a new coordinated candidate.")
    return binding[0]


def check_pins(builder):
    # Read literal data only. The coordinator must never execute Business source.
    constants = {node.targets[0].id: ast.literal_eval(node.value)
                 for node in ast.parse(builder).body if isinstance(node, ast.Assign)
                 and isinstance(node.targets[0], ast.Name) and node.targets[0].id in ("CORE", "TARGETS")}
    targets = constants.get("TARGETS", {})
    if set(targets) != set(LAYOUT):
        raise ValueError("Expected exactly three Business desktop targets.")
    for rid, path, version, checksum in (
        ("win-x64", "build.ps1", "$SingBoxVersion", "$SingBoxSha256"),
        ("linux-x64", ".github/workflows/build-linux.yml", "SINGBOX_VPNCTL_VER", "SINGBOX_VPNCTL_SHA256"),
        ("osx-arm64", "build-mac.sh", "SB_DARWIN_VER", "SB_DARWIN_SHA256"),
    ):
        source = (ROOT / path).read_text(encoding="utf-8-sig")
        for key, expected in ((version, constants.get("CORE")), (checksum, targets[rid][2])):
            values = re.findall(r'(?m)^[ \t]*(?:\[string\])?' + re.escape(key) + r'[ \t]*=[ \t]*"([^"]+)"', source)
            if values != [expected]:
                raise ValueError(f"{rid}: Business and Standard native core pins differ for {key}.")


def resolve(api, tag, standard, existing, candidate=None):
    head = api("branches/business")["commit"]["sha"]
    selected = pinned_commit(api, candidate, standard) if candidate else head
    if existing:
        previous = pinned_commit(api, tag, standard)
        if candidate and previous != selected:
            raise ValueError("Stable and candidate Business commits differ.")
        selected = previous
    if not re.fullmatch("[0-9a-f]{40}", selected):
        raise ValueError("Invalid Business commit.")
    if selected != head and api(f"compare/{selected}...{head}")["status"] != "ahead":
        raise ValueError("The selected commit is outside accepted business history.")
    builder = api(f"contents/tools/build-corp.py?ref={selected}")
    if builder["type"] != "file" or builder["encoding"] != "base64":
        raise ValueError("The accepted Business builder is unavailable.")
    check_pins(base64.b64decode(builder["content"]).decode("utf-8-sig"))
    return selected


def inspect_package(path, tag):
    """Read only package metadata and the managed core, never extract or run code."""
    rid = next(key for key, name in binaries(tag).items() if name == path.name)
    prefix = LAYOUT[rid][1] + "/"
    extension = ".exe" if rid == "win-x64" else ""
    required = {prefix + name for name in ("VPNRouter.App" + extension, "sing-box" + extension,
                                            "VPNRouter.App.dll", "VPNRouter.Core.dll",
                                            "vpnrouter-business-update.json")}
    if rid == "osx-arm64":
        required.add(prefix + "vpnrouter-privileged")
    if rid == "linux-x64":
        required.add("support/vpnrouter-super-strict")
    roots = {prefix.split("/")[0]}
    if rid == "linux-x64":
        roots.add("support")
    seen = set()
    payload = {}

    def inspect(name, size, read):
        file = PurePosixPath(name)
        if (not file.parts or file.parts[0] not in roots or ":" in name or ".." in file.parts or "\\" in name or str(file) != name
                or name.casefold() in seen or file.name.lower().removeprefix("._") in
                {"business.json", "config.json", "config.yaml", "appsettings.json"}):
            raise ValueError("Unexpected private, duplicate or unsafe Business entry.")
        seen.add(name.casefold())
        if name in required:
            if size <= 0:
                raise ValueError("Empty Business package member.")
            required.remove(name)
        if name in (prefix + "VPNRouter.Core.dll", prefix + "vpnrouter-business-update.json"):
            if size > (4096 if name.endswith(".json") else 64 * 1024 * 1024):
                raise ValueError("Oversized Business package metadata.")
            payload[file.name] = read()

    if path.suffix == ".zip":
        with zipfile.ZipFile(path) as archive:
            for entry in archive.infolist():
                if stat.S_ISLNK(entry.external_attr >> 16):
                    raise ValueError("Unexpected link in Business ZIP.")
                if not entry.is_dir():
                    inspect(entry.filename, entry.file_size, lambda: archive.read(entry))
    else:
        with tarfile.open(path, "r|gz") as archive:
            for entry in archive:
                if entry.isfile():
                    inspect(entry.name, entry.size, lambda: archive.extractfile(entry).read())
                elif not entry.isdir():
                    raise ValueError("Unexpected special file in Business tarball.")
    if required:
        raise ValueError(f"{rid}: incomplete Business application.")
    receipt = json.loads(payload["vpnrouter-business-update.json"])
    if receipt != dict(schema=1, edition="Business", architecture=rid, version=tag[1:], provisioning="external"):
        raise ValueError(f"{rid}: wrong Business update identity.")
    return payload["VPNRouter.Core.dll"]
