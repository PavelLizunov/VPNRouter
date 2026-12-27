"""Recompute the owner's Mac mini receipt from the exact draft on GitHub."""

import os
from pathlib import Path
import re
import subprocess

import mac_builder
from prepare_release import (REPO, PreparationError, api, check_draft, require_matching_assets,
                             tag_commit, validate_tag, verify_artifact_files, with_sidecars)


def verify(tag, sha, receipt, directory):
    validate_tag(tag)
    match = re.fullmatch(r"([1-9][0-9]{0,19}):[0-9a-f]{64}", receipt)
    if not match or tag_commit(tag) != sha:
        raise PreparationError("Invalid Mac receipt or remote tag.")
    release_id = int(match[1])
    draft = check_draft(api(f"releases/{release_id}"), tag)
    if draft["id"] != release_id:
        raise PreparationError("Mac receipt belongs to a different draft.")
    binaries = mac_builder.binaries(tag)
    files = with_sidecars(binaries)
    assets = {a["name"]: a for a in draft["assets"] if a["name"] in files}
    if assets.keys() != files or any(a["state"] != "uploaded" or not 0 < a["size"] <= mac_builder.MAX_FILE
                                      for a in assets.values()):
        raise PreparationError("Incomplete Mac assets.")
    for name, asset in assets.items():
        with (directory / name).open("xb") as output:
            subprocess.run(["gh", "api", "-H", "Accept: application/octet-stream",
                            f"repos/{REPO}/releases/assets/{asset['id']}"], stdout=output, check=True, timeout=300)
    digests = verify_artifact_files(directory, binaries, "Mac mini")
    require_matching_assets(digests, assets)
    if mac_builder.receipt(tag, sha, release_id, digests) != receipt:
        raise PreparationError("Draft bytes differ from the Mac mini build receipt.")
    mac_builder.inspect_bundle(directory, tag)
    print(f"Verified Mac mini DMG, ZIP and both sidecars for {tag} at {sha}.")


if __name__ == "__main__":
    if (os.environ["GITHUB_REPOSITORY"] != REPO or os.environ["GITHUB_ACTOR"] != REPO.split("/")[0]
            or os.environ["GITHUB_TRIGGERING_ACTOR"] != os.environ["GITHUB_ACTOR"]):
        raise SystemExit("Only the owner can import or retry private Mac builds.")
    verify(os.environ["GITHUB_REF_NAME"], os.environ["GITHUB_SHA"], os.environ["MINI_RECEIPT"],
           Path(os.environ["RUNNER_TEMP"]) / "mac-release")
