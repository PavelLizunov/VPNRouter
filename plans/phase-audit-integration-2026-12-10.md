# Integrate the December audit fixes

Base: `a0d1d70257f4b6b9ad9d60833aa17928042a840e`. Risk: medium where Android service
admission and route generation overlap. Rollback: abandon the integration
branch or revert a rejected integration before a release.

## Why

The eight audit pull requests pass separately. The Android startup paths,
generated TUN configuration, and release ledger conflict when combined.

## What and how

Integrate the following reviewed heads as merge parents on a task branch.
Keep both Android restore-source validation and first-TUN network admission.
Retain both the actual TUN interface helper and the dual-stack settings.
Reconcile all defect ledger updates without duplicates or status downgrades.

| PR | Head |
| --- | --- |
| #798 | `5182be0dfdf69011e46337e0b3f162d724635364` |
| #799 | `5763c78e34ee5cb0c70dc1e63ecd200736388407` |
| #800 | `221582d424e57f4c65118d6d7e843dcc10b743d3` |
| #801 | `5f1ee107ed47f36f97ef609b8f2f46499ceed050` |
| #802 | `a8f951b30f543db1430b0f87f3085bf41a109c80` |
| #803 | `28634dcecff68db0fc001195f917b7be4e861f93` |
| #804 | `4bdcdce1af4ccee6578839675fd2aaf3c072e27b` |
| #805 | `04a0ae8be61f5d348655023188f7e70d54639673` |

## Verification

1. Run the Release build and Android compile in hosted CI on the integrated head.
2. Run the full hosted test suite, Android lifecycle contracts and update checks.
3. Review the combined conflict diff, ledger and merge ancestry.
4. Review the Android admission sequence and affected Windows paths.
5. Use the integrated headless and platform checks. Live device and release
   acceptance are separate.
6. Confirm the combined TUN name, dual-stack settings and Android guards.

## Outcome

Integrated all eight heads. The #800 and #801 merges kept the distinct
ledger entries from both sides. The #804 merge kept cached-source validation
for Android restores and verified-network admission for explicit starts, including
the check immediately before first TUN establishment. The TUN config uses the
shared interface naming helper and the full address list, including IPv6 in
dual-stack mode.

The combined diff passed the whitespace and conflict-marker checks. Static
inspection checked 13 Android lifecycle source-order assertions against the
merged files. Hosted builds and test suites are pending on the integration PR.
The Android and Windows live checks were not run for this integration.
