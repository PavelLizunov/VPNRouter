# Arch Headless installation and access

Base 08a245657cd9c6564475451a48a88923cf51bf3c. Branch
`dsh/omarchy-routing-access-20261229`. Local maintenance requested by the
owner. No release, external upload, live package, VPN or account changes.

## Why

The existing desktop reports cover the package used by the privileged
transaction and the accounts allowed to run the network component. The
private controller socket alone does not decide who can run that file.

## What and how

1. Make the Arch package restrict execution to root and local administrators
   before assigning network capabilities. Apply the same policy on upgrade.
2. Put the offline transaction helper in the administrator-managed system
   package. Authenticate the private copy using an independent approval
   outside the desktop user's tree. Never run the user's installer as root.
3. Cover ordering, failure, cleanup, upgrade and offline checks. Document
   the initial trust step and the separate plugin update.

High risk area. An interrupted install must leave no newly granted broad
access and must not report success. Existing unprivileged accounts might
need an administrator to provide the service. Roll back only to a package
with the same access controls. Withhold approval if a build is withdrawn.

## Six gates

1. Package build and inspection — pending authorized build environment.
2. Tests — 31 targeted offline package and transaction tests passed. C# and full CI suites pending.
3. Documentation — updated Arch installation, approval, verification and recovery instructions.
4. Review — independent source review against the two reported requirements passed. Release review remains pending.
5. UI — N/A in this repository. Settings are handled in the plugin.
6. Characterization — N/A, this changes the package access policy.

## Outcome

The original main package and the Arch versions bundled by the latest and
prerelease desktop plugins grant network capabilities without a restricted
execution group. The desktop also needs an independent package trust decision.

The new hook grants capabilities only after setting root:wheel, removing ACLs
and setting mode 0750. Headless rejects the previous mode. The package now
installs an offline verifier, which accepts only a regular file on stdin,
stages a private copy, checks an independent administrator-owned SHA256,
confirms the package policy, rejects downgrades and checks installation results.
First use requires an independently distributed trusted system package.
The plugin cannot create the approval or bootstrap the verifier.

The targeted tests cover staging, interrupted or missing approvals, install and
upgrade order, incomplete hooks, package inventory and version checks. A local
namespace exercise ran both real scripts with a synthetic package, inert
system tools and no real elevation. Initial install and reinstall succeeded
and both temporary directories were removed. No .NET build or test, real Arch
package, network, live system, advisory or publication was involved. The
workstation build restriction and task boundary exclude hosted runs here.

Before distribution, verify the C# suite, build and reinstall the actual
package in Arch CI and confirm the coordinated desktop bundle. Keep both
ledger entries open through that check. Only an independently authenticated
restricted build is suitable for recovery.

## Coordinated delivery

The follow-up request covers publication of the Omarchy plugin and its Arch
dependency. Integrate with main at aab30142, keep the unrelated desktop
entries in the ledger, and use the official Arch workflow on the merged
revision. No multi-platform application tag or stable promotion is part of
this update. Delivery failures must leave the previous release available.

The private build of bda3129a passed archive inspection and a real upgrade
from r194 through the administrator-controlled installer. The installed
runtime was root:wheel 0750 with the two required capabilities. The service
resumed and the plugin reattached. The selected server, routing mode,
settings revision and Strict DNS selection matched before and after the
upgrade. This result applies to the private build only.

Require the pull request checks, including initial installation and
reinstallation in Arch, before merging. For distribution use the package
and build manifest from the successful main run. Check the imported package
against that run before tagging the plugin. Record exact CI and delivery
references in the pull request.
