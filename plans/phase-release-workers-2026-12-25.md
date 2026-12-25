# Release and worker inventory, 2026-12-25

Base is main at 35b3a775. Correct the candidate, packaging and worker notes.
Keep the stable channel, worker configuration and GitHub rules unchanged.
Check published tags, workflow names, worker capacity and local links.
Verify the remaining screenshot test against its filter. Revert this documentation
change if the snapshot proves incorrect. No build or device changes are needed.

GitHub confirmed stable v2.53.2 and candidate v2.54.0-r2 (18 assets).
Both VMs have 6 GiB configured. The Mac SDK and emulator directory were checked.
The remaining screenshot test matches the Linux filter. GitHub requires test
and grep. New local references resolve. Linux guest tools were not inspected.
