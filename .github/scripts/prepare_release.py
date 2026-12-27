"""Prepare a Standard GitHub release draft from an accepted source commit."""

import argparse
from contextlib import ExitStack
from concurrent.futures import ThreadPoolExecutor, as_completed
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
from threading import Event
from time import monotonic, sleep

# Importing the version validator must preserve a clean release checkout.
sys.dont_write_bytecode = True
import mac_builder
from stamp_release_version import validate_version

REPO = "PavelLizunov/VPNRouter"
ROOT = Path(__file__).resolve().parents[2]
PLATFORM_BUILDS = {
    "build-mac.yml": ("macos-build", ("-mac.dmg", "-mac.zip")),
    "build-linux.yml": ("linux-build", ("-linux-amd64.deb", "-linux-x86_64.AppImage", "-linux.tar.gz")),
    "build-android.yml": ("android-build", ("-android-arm64.apk",)),
}
UPDATE = "test-windows-update.yml"
ANDROID_LEAK = "android-leak-test.yml"
SIGN = "sign-windows.yml"
INTEGRITY = "verify-release-integrity.yml"
DEFAULT_WAIT_MINUTES = 120
TRANSFER_TIMEOUT = 60 * 60
SIGNPATH_SECRETS = {
    "SIGNPATH_API_TOKEN", "SIGNPATH_ORGANIZATION_ID", "SIGNPATH_PROJECT_SLUG",
    "SIGNPATH_SIGNING_POLICY_SLUG", "SIGNPATH_ARTIFACT_CONFIG_SLUG",
}


class PreparationError(Exception):
    pass


def command(*args, stdin=None, timeout=300):
    result = subprocess.run(args, cwd=ROOT, input=stdin, text=True, stdout=subprocess.PIPE,
                            timeout=timeout, check=True)
    return result.stdout.strip()


def gh(*args, timeout=300):
    return command("gh", *args, "--repo", REPO, timeout=timeout)


def api(endpoint, *, payload=None, paginate=False):
    args = ["gh", "api", "--hostname", "github.com", f"repos/{REPO}/{endpoint}"]
    if paginate:
        args.extend(("--paginate", "--slurp"))
    if payload is not None:
        args.extend(("--method", "POST", "-H", "X-GitHub-Api-Version: 2026-03-10", "--input", "-"))
    output = command(*args, stdin=json.dumps(payload) if payload is not None else None)
    try:
        return json.loads(output)
    except json.JSONDecodeError as error:
        raise PreparationError(f"GitHub returned no usable JSON for {endpoint}. Inspect remote state before retrying.") from error


def tag_commit(tag):
    ref = f"refs/tags/{tag}"
    lines = command("git", "ls-remote", "origin", ref, ref + "^{}")
    refs = {name: sha for sha, name in (line.split("\t") for line in lines.splitlines())}
    if not refs:
        return None
    commit = refs.get(ref + "^{}")
    if ref not in refs or not commit:
        raise PreparationError(f"{tag}: an annotated release tag is required.")
    return commit


def find_release(tag):
    pages = api("releases?per_page=100", paginate=True)
    matches = [release for page in pages for release in page if release["tag_name"] == tag]
    if len(matches) > 1:
        raise PreparationError(f"{tag}: more than one release exists.")
    return matches[0] if matches else None


def check_draft(release, tag):
    if not release or release["tag_name"] != tag or not release["draft"] or release["prerelease"] != ("-r" in tag):
        raise PreparationError(f"{tag}: expected a draft in the requested release channel.")
    return release


def check_source(tag, sha, existing_tag, candidate):
    main = api("branches/main")["commit"]["sha"]
    if existing_tag and existing_tag != sha:
        raise PreparationError(f"{tag}: existing tag points to another commit.")
    if candidate:
        release = find_release(candidate)
        candidate_sha = tag_commit(candidate)
        if not release or release["draft"] or not release["prerelease"] or not candidate_sha:
            raise PreparationError("Stable preparation requires the published prerelease candidate.")
        try:
            command("git", "cat-file", "-e", f"{candidate_sha}:.github/scripts/stamp_release_version.py")
        except subprocess.CalledProcessError as error:
            raise PreparationError(
                "The candidate tree lacks tag-version builds. Prepare and verify a new candidate from main first."
            ) from error
        if candidate_sha != sha:
            raise PreparationError("The published candidate tag must point to this checkout.")
    elif not existing_tag and main != sha:
        raise PreparationError("A new candidate must use the current accepted main commit.")
    if sha != main and api(f"compare/{sha}...{main}")["status"] != "ahead":
        raise PreparationError("The release commit must be in accepted main history.")


def signing_configured():
    secrets = {item["name"] for page in api("actions/secrets?per_page=100", paginate=True)
               for item in page["secrets"] if item["name"].startswith("SIGNPATH_")}
    variables = {item["name"] for page in api("actions/variables?per_page=100", paginate=True)
                 for item in page["variables"]}
    subject = "SIGNPATH_EXPECTED_SUBJECT" in variables
    if secrets or subject:
        if not SIGNPATH_SECRETS <= secrets or not subject:
            raise PreparationError("SignPath is partially configured. Complete enrollment before staging.")
        return True
    return False


def create_draft(tag, sha, notes, existing_tag, release):
    if release:
        if not existing_tag:
            raise PreparationError(f"{tag}: an existing draft has no matching remote tag.")
        return check_draft(release, tag)
    if not notes or not notes.is_file():
        raise PreparationError("An existing notes file is required to create a draft.")

    if not existing_tag:
        ref = f"refs/tags/{tag}"
        local = command("git", "for-each-ref", "--format=%(objecttype) %(*objectname)", ref)
        if not local:
            command("git", "tag", "-a", tag, sha, "-m", f"Release {tag}")
        elif local != f"tag {sha}":
            raise PreparationError(f"{tag}: local tag conflicts with the accepted commit.")
        command("git", "-c", "credential.helper=", "-c", "credential.helper=!gh auth git-credential",
                "push", "origin", ref)
    if tag_commit(tag) != sha:
        raise PreparationError(f"{tag}: remote tag does not match the accepted commit.")
    arguments = ["release", "create", tag, "--verify-tag", "--draft", "--latest=false",
                 "--title", tag, "--notes-file", str(notes)]
    if "-r" in tag:
        arguments.append("--prerelease")
    gh(*arguments)
    # GitHub can acknowledge creation before listing the new draft. Retry
    # absence only. A conflicting response or API failure stops immediately.
    for delay in (0, 1, 2, 4, 8):
        if delay:
            sleep(delay)
        created = find_release(tag)
        if created is not None:
            return check_draft(created, tag)
    raise PreparationError(f"{tag}: draft creation returned success but is still not visible. Inspect before retrying.")


def windows_binaries(tag):
    return (f"VPNRouter-{tag}-win.zip", f"VPNRouter-update-{tag}-win.zip", f"VPNRouter-Setup-{tag}.exe")


def with_sidecars(binaries):
    return {asset for binary in binaries for asset in (binary, binary + ".sha256")}


def asset_records(release):
    assets = {asset["name"]: asset for asset in release["assets"]}
    if len(assets) != len(release["assets"]):
        raise PreparationError("Release contains duplicate asset names.")
    if any(asset["state"] != "uploaded" or asset["size"] <= 0 or asset["id"] <= 0 for asset in assets.values()):
        raise PreparationError("Release contains incomplete asset uploads.")
    return assets


def inventory_identity(assets):
    return {name: (asset["id"], asset["state"], asset["size"], asset["digest"], asset["updated_at"])
            for name, asset in assets.items()}


def dispatch(workflow, tag, inputs):
    response = api(f"actions/workflows/{workflow}/dispatches", payload={"ref": tag, "inputs": inputs})
    run_id = response.get("workflow_run_id") if isinstance(response, dict) else None
    if type(run_id) is not int or run_id <= 0:
        raise PreparationError(f"{workflow}: GitHub did not return a workflow run ID.")
    print(f"{workflow}: https://github.com/{REPO}/actions/runs/{run_id}", flush=True)
    return run_id


def verify_run(run, workflow, tag, sha):
    if (run["path"] != f".github/workflows/{workflow}" or run["event"] != "workflow_dispatch"
            or run["head_sha"] != sha or run["head_branch"] != tag):
        raise PreparationError(f"{workflow}: workflow run does not match the exact tag and source.")


def latest_run(workflow, tag, sha):
    response = api(f"actions/workflows/{workflow}/runs?branch={tag}&head_sha={sha}"
                   "&event=workflow_dispatch&per_page=1")
    runs = response["workflow_runs"]
    if runs:
        run = runs[0]
        verify_run(run, workflow, tag, sha)
        return run
    return None


def launch_or_resume(workflow, tag, sha, inputs, *, staged=None, expected=None, start_mini=None):
    run = latest_run(workflow, tag, sha)
    if run:
        artifact_build = inputs.get("release_artifacts") == "true"
        if artifact_build and run["display_title"] != f"Windows release packages {tag}":
            return dispatch(workflow, tag, inputs)
        if run["status"] != "completed" or (run["conclusion"] == "success" and staged == expected):
            print(f"{workflow}: reusing https://github.com/{REPO}/actions/runs/{run['id']}", flush=True)
            return run["id"]
    if staged:
        raise PreparationError(f"{workflow}: inspect existing assets and exact-run provenance before retrying.")
    if workflow == mac_builder.WORKFLOW and run and run.get("display_title", "").startswith("Mac mini "):
        raise PreparationError("Inspect the previous Mac mini run before dispatching another build.")
    if start_mini and not run:
        return start_mini()
    return dispatch(workflow, tag, inputs)


def upload_mac_files(directory, tag, sha, release_id, proof, check_downloads):
    """Also usable after inspecting an interrupted upload. Never replace an asset."""
    digests = verify_artifact_files(directory, mac_builder.binaries(tag), "Mac mini")
    if mac_builder.receipt(tag, sha, release_id, digests) != proof:
        raise PreparationError("Local Mac recovery files differ from the controller receipt.")

    def existing():
        if tag_commit(tag) != sha or latest_run(mac_builder.WORKFLOW, tag, sha):
            raise PreparationError("Mac tag changed or another workflow started during staging.")
        draft = check_draft(api(f"releases/{release_id}"), tag)
        if draft["id"] != release_id:
            raise PreparationError("Mac draft ID changed.")
        # Other platforms may still have uploads in progress.
        return asset_records({"assets": [a for a in draft["assets"] if a["name"] in digests]})

    assets = existing()
    require_matching_assets(digests, assets, allow_missing=True)
    for name in sorted(digests.keys() - assets.keys()):
        check_downloads()
        command("gh", "api", "--hostname", "github.com", "--method", "POST",
                f"https://uploads.github.com/repos/{REPO}/releases/{release_id}/assets?name={name}",
                "--input", str(directory / name), "-H", "Content-Type: application/octet-stream",
                "--silent", timeout=TRANSFER_TIMEOUT)
    require_matching_assets(digests, existing())
    check_downloads()


def start_mini_build(stack, tag, sha, release_id, expected):
    actor = command("gh", "api", "--hostname", "github.com", "user", "--jq", ".login")
    if actor != REPO.split("/")[0]:
        raise PreparationError("Only the repository owner may dispatch a private Mac build.")
    poll = stack.enter_context(mac_builder.build(tag, sha))

    def stage_when_ready(check_downloads):
        directory = poll()
        if directory is None:
            return None
        workflow = mac_builder.WORKFLOW
        if tag_commit(tag) != sha or latest_run(workflow, tag, sha):
            raise PreparationError("Mac tag changed or another workflow started. Inspect the draft.")
        draft = check_draft(api(f"releases/{release_id}"), tag)
        if draft["id"] != release_id or any(a["name"] in expected for a in draft["assets"]):
            raise PreparationError("Draft changed or Mac assets already exist.")
        check_downloads()
        if directory is False:
            print("Mac mini unavailable before build. Using hosted macOS.", flush=True)
            return dispatch(workflow, tag, {"version": tag[1:], "upload_to_release": "true"})

        digests = verify_artifact_files(directory, mac_builder.binaries(tag), "Mac mini")
        receipt = mac_builder.receipt(tag, sha, release_id, digests)
        print(f"Mac mini receipt for {tag} at {sha}: {receipt}", flush=True)
        with mac_builder.recovery_copy(directory, tag, sha, receipt) as saved:
            upload_mac_files(saved, tag, sha, release_id, receipt, check_downloads)
            return dispatch(workflow, tag, {"version": tag[1:], "upload_to_release": "false",
                                            "mini_receipt": receipt})

    return stage_when_ready


def completed_run(workflow, run_id, tag, sha):
    run = api(f"actions/runs/{run_id}")
    verify_run(run, workflow, tag, sha)
    attempt = run.get("run_attempt")
    if run.get("id") != run_id or type(attempt) is not int or attempt <= 0:
        raise PreparationError(f"{workflow}: invalid workflow run or attempt identity.")
    if run["status"] != "completed":
        return None
    if run["conclusion"] != "success":
        raise PreparationError(f"{workflow} {run_id}: {run['conclusion']}. Inspect before retrying.")
    return run


def require_same_attempt(workflow, run, tag, sha):
    # A rerun keeps its run ID, even when the previous attempt succeeded.
    latest = completed_run(workflow, run["id"], tag, sha)
    if latest is None or latest["run_attempt"] != run["run_attempt"]:
        raise PreparationError(f"{workflow}: workflow attempt changed during preparation.")


def wait_for_runs(runs, tag, sha, *, deadline, on_poll=None, check_downloads=None):
    pending = dict(runs)
    succeeded = {}
    while pending and monotonic() < deadline:
        finished = {}
        for workflow, run_id in sorted(pending.items(), key=lambda pair: callable(pair[1])):
            # The private Mac runs alongside the hosted jobs. Only the
            # foreground controller may stage files or dispatch verification.
            if callable(run_id):
                run_id = run_id(check_downloads)
                if run_id is None:
                    continue
                pending[workflow] = run_id
            run = completed_run(workflow, run_id, tag, sha)
            if run is not None:
                finished[workflow] = run
                del pending[workflow]
        succeeded.update(finished)
        if on_poll is not None:
            on_poll(finished)
        if pending:
            sleep(max(0, min(10, deadline - monotonic())))
    if pending:
        details = ", ".join(f"{workflow} ({run_id})" for workflow, run_id in pending.items())
        raise PreparationError(f"Timed out waiting for {details}. Rerun the same command to resume healthy runs.")
    return succeeded


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def verify_artifact_files(directory, binaries, artifact):
    expected = with_sidecars(binaries)
    if {path.name for path in directory.iterdir()} != expected:
        raise PreparationError(f"{artifact}: workflow artifact does not contain the exact expected assets.")
    for name in expected:
        file = directory / name
        if not file.is_file() or file.is_symlink() or file.stat().st_size == 0:
            raise PreparationError(f"{name}: expected a nonempty regular file.")
    digests = {name: digest(directory / name) for name in expected}
    for name in binaries:
        text = (directory / (name + ".sha256")).read_text(encoding="utf-8-sig").strip()
        match = re.fullmatch(r"([0-9a-fA-F]{64})(?:[ \t]+\*?([^\r\n]+))?", text)
        if not match or match[2] not in (None, name) or match[1].lower() != digests[name]:
            raise PreparationError(f"{name}: workflow artifact checksum or sidecar filename differs.")
    return {name: "sha256:" + value for name, value in digests.items()}


def require_matching_assets(digests, assets, *, allow_missing=False):
    for name, expected_digest in digests.items():
        if allow_missing and name not in assets:
            continue
        if name not in assets or assets[name].get("digest") != expected_digest:
            raise PreparationError(f"{name}: draft asset differs from the verified workflow artifact.")


def download_artifact(run, artifact, working, check_active):
    # Stop only our read-only child. Reap it before removing its private directory.
    args = ("gh", "run", "download", str(run["id"]), "--name", artifact, "--dir", working, "--repo", REPO)
    check_active()
    deadline = monotonic() + TRANSFER_TIMEOUT
    # gh also creates a temporary ZIP. Keep it in scope if gh is interrupted.
    env = dict(os.environ, TMPDIR=working, TMP=working, TEMP=working)
    with subprocess.Popen(args, cwd=ROOT, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, env=env) as process:
        try:
            while True:
                remaining = deadline - monotonic()
                if remaining <= 0:
                    raise subprocess.TimeoutExpired(args, TRANSFER_TIMEOUT)
                try:
                    code = process.wait(timeout=min(1, remaining))
                    break
                except subprocess.TimeoutExpired:
                    check_active()
        finally:
            if process.poll() is None:
                process.kill()
                process.wait()
        if code:
            raise subprocess.CalledProcessError(code, args)


def windows_digests(run, tag, working, check_active):
    artifact = f"windows-release-{tag}-{run['run_attempt']}"
    download_artifact(run, artifact, working, check_active)
    return verify_artifact_files(Path(working), windows_binaries(tag), artifact)


def stage_windows(run, tag, sha, release_id, working, digests, check_downloads):
    if signing_configured() or tag_commit(tag) != sha:
        raise PreparationError("Signing policy or tag changed while the Windows packages built.")
    require_same_attempt(UPDATE, run, tag, sha)
    assets = asset_records(check_draft(api(f"releases/{release_id}"), tag))
    require_matching_assets(digests, assets, allow_missing=True)
    missing = sorted(digests.keys() - assets.keys())
    if missing:
        check_downloads()
        gh("release", "upload", tag, *(str(Path(working) / name) for name in missing),
           timeout=TRANSFER_TIMEOUT)


def platform_digests(workflow, run, tag, check_active):
    prefix, suffixes = PLATFORM_BUILDS[workflow]
    artifact = f"{prefix}-{tag}-{run['run_attempt']}"
    binaries = tuple(f"VPNRouter-{tag}{suffix}" for suffix in suffixes)
    with TemporaryDirectory(prefix="vpnrouter-release-") as working:
        download_artifact(run, artifact, working, check_active)
        return verify_artifact_files(Path(working), binaries, artifact)


def collect_build_digests(runs, tag, sha, release_id, signed, *, deadline):
    # Background transfers only read successful build artifacts. Keep the
    # Windows upload and every read of the shared draft on the main thread.
    downloads = {}
    digests = {}
    cancelled = Event()

    def check_active():
        if cancelled.is_set():
            raise PreparationError("Draft preparation cancelled.")

    def check_downloads():
        for task in downloads:
            if task.done():
                task.result()  # Surface errors even while tests are still queued.

    # Reserve a transfer slot for Windows. Its files must stay available
    # until the foreground upload finishes, including on a resumed draft.
    with (TemporaryDirectory(prefix="vpnrouter-release-") as working,
          ThreadPoolExecutor(max_workers=2) as platforms,
          ThreadPoolExecutor(max_workers=1) as windows):
        def collect(task):
            workflow, run = downloads.pop(task)
            verified = task.result()
            if workflow == UPDATE:
                stage_windows(run, tag, sha, release_id, working, verified, check_downloads)
            digests.update(verified)

        def on_poll(finished):
            # Queue newly available reads before a possible foreground upload.
            check_downloads()
            ready = [task for task in downloads if task.done()]
            for workflow, run in finished.items():
                if workflow in PLATFORM_BUILDS:
                    task = platforms.submit(platform_digests, workflow, run, tag, check_active)
                elif workflow == UPDATE and not signed:
                    task = windows.submit(windows_digests, run, tag, working, check_active)
                else:
                    continue
                downloads[task] = (workflow, run)
            for task in ready:
                collect(task)

        try:
            completed = wait_for_runs(runs, tag, sha, deadline=deadline, on_poll=on_poll,
                                      check_downloads=check_downloads)
            for task in as_completed(tuple(downloads)):
                collect(task)
        finally:
            cancelled.set()
            for task in downloads:
                task.cancel()
    return digests, completed


def require_same_attempts(completed, tag, sha):
    for workflow, run in completed.items():
        require_same_attempt(workflow, run, tag, sha)


def validate_tag(tag):
    if not tag.startswith("v"):
        raise PreparationError("Expected vX.Y.Z or vX.Y.Z-rN.")
    try:
        validate_version(tag[1:])
    except ValueError as error:
        raise PreparationError(f"{tag}: {error}") from error


def prepare(tag, notes, candidate, wait_minutes=DEFAULT_WAIT_MINUTES, *, mac="github"):
    validate_tag(tag)
    if ("-r" in tag) == bool(candidate):
        raise PreparationError("Supply --from-candidate for stable tags only.")
    if candidate:
        validate_tag(candidate)
        if candidate.rpartition("-r")[0] != tag:
            raise PreparationError("Stable preparation requires a candidate of the same base version.")
    canonical = {f"https://github.com/{REPO}".lower(), f"git@github.com:{REPO}".lower(),
                 f"ssh://git@github.com/{REPO}".lower()}
    for options in ((), ("--push",)):
        remote = command("git", "remote", "get-url", *options, "origin").removesuffix(".git").lower()
        if remote not in canonical:
            raise PreparationError("origin must point to the canonical Standard repository.")
    if command("git", "status", "--porcelain", "--untracked-files=all"):
        raise PreparationError("Release preparation requires a clean source checkout.")

    sha = command("git", "rev-parse", "HEAD")
    existing_tag = tag_commit(tag)
    check_source(tag, sha, existing_tag, candidate)
    signed = signing_configured()
    release = create_draft(tag, sha, notes, existing_tag, find_release(tag))
    release_id = release["id"]
    assets = asset_records(release)
    groups = {workflow: with_sidecars(f"VPNRouter-{tag}{suffix}" for suffix in suffixes)
              for workflow, (_, suffixes) in PLATFORM_BUILDS.items()}
    windows = with_sidecars(windows_binaries(tag))
    inventory = windows.union(*groups.values())
    if assets.keys() - inventory:
        raise PreparationError("The draft contains unexpected assets.")

    version = tag[1:]
    deadline = monotonic() + wait_minutes * 60
    with ExitStack() as stack:
        def start_mini():
            return start_mini_build(stack, tag, sha, release_id, groups[mac_builder.WORKFLOW])

        runs = {}
        for workflow, expected in groups.items():
            runs[workflow] = launch_or_resume(
                workflow, tag, sha, {"version": version, "upload_to_release": "true"},
                staged=assets.keys() & expected, expected=expected,
                start_mini=start_mini if workflow == mac_builder.WORKFLOW and mac == "mini" else None,
            )
        runs["test.yml"] = launch_or_resume("test.yml", tag, sha, {})
        runs[ANDROID_LEAK] = launch_or_resume(ANDROID_LEAK, tag, sha, {})
        runs[UPDATE] = launch_or_resume(UPDATE, tag, sha, {"release_artifacts": str(not signed).lower()})
        if signed:
            signed_zip_assets = with_sidecars(windows_binaries(tag)[:2])
            runs[SIGN] = launch_or_resume(SIGN, tag, sha, {"version": version},
                                          staged=assets.keys() & signed_zip_assets, expected=signed_zip_assets)
        digests, completed = collect_build_digests(runs, tag, sha, release_id, signed, deadline=deadline)
    mac_run = completed[mac_builder.WORKFLOW]
    proof = mac_builder.receipt(tag, sha, release_id, digests)
    if mac_run.get("display_title") not in (f"Hosted macOS {tag}", f"Mac mini {tag} {proof}"):
        raise PreparationError("Mac build receipt differs from the exact release and workflow artifact.")
    require_same_attempts(completed, tag, sha)
    current = asset_records(check_draft(api(f"releases/{release_id}"), tag))
    if not signed and current.keys() != inventory:
        missing = ", ".join(sorted(inventory - current.keys())) or "none"
        unexpected = ", ".join(sorted(current.keys() - inventory)) or "none"
        raise PreparationError(f"Draft asset inventory differs. Missing: {missing}. Unexpected: {unexpected}.")
    require_matching_assets(digests, current)
    if signed:
        raise PreparationError("Signed ZIPs staged. The installer requires an approved signing and provenance gate.")

    if digests.keys() != inventory:
        raise PreparationError("Verified artifact inventory differs from the expected release files.")
    if signing_configured() != signed or tag_commit(tag) != sha:
        raise PreparationError("Signing policy or tag changed during draft preparation.")
    integrity = dispatch(INTEGRITY, tag, {"tag": tag, "auto_draft_on_failure": "false"})
    verified = wait_for_runs({INTEGRITY: integrity}, tag, sha, deadline=monotonic() + wait_minutes * 60)
    require_same_attempts(completed | verified, tag, sha)
    latest = latest_run(mac_builder.WORKFLOW, tag, sha)
    if not latest or (latest["id"], latest["run_attempt"]) != (mac_run["id"], mac_run["run_attempt"]):
        raise PreparationError("A different macOS workflow or attempt is now current.")
    after = asset_records(check_draft(api(f"releases/{release_id}"), tag))
    if inventory_identity(current) != inventory_identity(after) or tag_commit(tag) != sha:
        raise PreparationError("The tag or draft assets changed during integrity verification.")
    print(f"Prepared draft {tag} at {sha} with {len(current)} verified assets.")
    print(f"https://github.com/{REPO}/releases/tag/{tag}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tag", help="vX.Y.Z-rN candidate or vX.Y.Z stable")
    parser.add_argument("--mac-builder", choices=("github", "mini"),
                        help="macOS builder (default: local vpnrouter.macBuilder or github)")
    parser.add_argument("--notes", type=Path, help="release notes file for a new draft")
    parser.add_argument("--from-candidate", help="verified candidate tag for an authorized stable cut")
    parser.add_argument("--wait-minutes", type=int, default=DEFAULT_WAIT_MINUTES,
                        help="workflow wait budget in minutes (default: %(default)s)")
    args = parser.parse_args()
    if args.wait_minutes < 1:
        parser.error("--wait-minutes must be positive")
    notes = args.notes.resolve() if args.notes else None
    try:
        mac = args.mac_builder or command("git", "config", "--local", "--default", "github", "vpnrouter.macBuilder")
        if mac not in ("github", "mini"):
            raise PreparationError("Unknown vpnrouter.macBuilder. Expected github or mini.")
        prepare(args.tag, notes, args.from_candidate, args.wait_minutes, mac=mac)
    except (PreparationError, OSError, ValueError, subprocess.SubprocessError) as error:
        print(f"Preparation stopped: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
