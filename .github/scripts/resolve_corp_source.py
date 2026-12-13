"""Resolve the accepted pair from a hosted release workflow, without mutable inputs."""
import os
from pathlib import Path

from prepare_release import REPO, api, validate_tag
from corp_release import resolve


def main():
    tag = os.environ["GITHUB_REF_NAME"]
    validate_tag(tag)
    if os.environ["GITHUB_REF_TYPE"] != "tag" or os.environ["GITHUB_REPOSITORY"].lower() != REPO.lower():
        raise SystemExit("Select a release tag in the canonical repository.")
    commit = resolve(api, tag, os.environ["GITHUB_SHA"], existing=True)
    if "EXPECTED_CORP" in os.environ and os.environ["EXPECTED_CORP"] != commit:
        raise SystemExit("Business tag binding changed during verification.")
    with Path(os.environ["GITHUB_OUTPUT"]).open("a", encoding="utf-8") as output:
        output.write(f"commit={commit}\nversion={tag[1:]}\n")
    print(f"{tag}: Business source {commit}")


if __name__ == "__main__":
    main()
