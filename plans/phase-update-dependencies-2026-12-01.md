# Update dependencies

## Why

Bring direct NuGet references and the Windows launcher toolchain to current
stable releases. GitHub CI on Dependabot #754 failed with CS0507 after
Spectre.Console.Cli made its command execution overrides public. #717 proposes
the same package set with older Avalonia pins. #719 has already updated Service
hosting to 11.0.0, and #718 updates the companion Serilog hosting integration.

## Scope and implementation

- Keep the Spectre override signatures, bodies and command registration intact
  while widening access to match the upstream base classes.
- Align Avalonia across desktop, headless tooling, tests and Android. Keep
  SkiaSharp 3.119.4 paired with the native assets used by Avalonia.Skia 12.2.1.
- Resolve stable direct package pins from NuGet and keep Windows hosting
  references aligned between Service and its source-linking tests. Preserve
  VSTest execution when updating xUnit.
- Refresh the Windows launcher CI/build toolchain from the stable Go channel.
  The launcher has no external Go modules. Keep the .NET 10 LTS target and
  preserve the native VPN runtime pins and their release-specific gates.
- Roll back by reverting the relevant dependency commit or merged PR as a unit.

## Verification gates

1. Hosted Release solution build and Android Release compile on the PR head.
2. Hosted full desktop suite and Windows characterization, with Android tests
   included through the existing workflows.
3. XML parsing, scoped diff and updated outcome in this brief.
4. Check the upstream metadata and inspect every affected CLI override and pin.
5. Existing headless and visual regression coverage for Avalonia. This change
   does not publish an APK or a desktop release.
6. Confirm setup-go uses an exact stable release, and validate the launcher
   through the existing Windows Go test.

## Outcome

#719 merged. #718 is running CI on a refreshed head. The older Avalonia group
in #717 is superseded by the package set in #754 and the remaining update.

#754 has the Spectre fix and desktop Avalonia 12.2.1. The follow-up updates
Android Avalonia and AndroidX Core, Serilog and its File sink, TraceEvent,
System.Management, SystemEvents, MaxMind.GeoIP2, the xUnit framework with its
VSTest-compatible package, and the launcher toolchain. The Go, NuGet and
GitHub release metadata identify these as stable. The existing GitHub
Actions pins are current.

The latest native VPNRouter core release is already pinned for desktop and
Android. Upstream sing-box 1.14.7 is newer than the desktop fallback and
Flowseal tg-ws-proxy 1.12.0 and PyPI pycparser 3.12 are newer than their
Windows runtime pins. Those pins require the packaging and live Windows
gates documented in tools/native-deps.md. The SDK pins match the current
.NET 10 LTS SDK (10.0.404). SkiaSharp 4.158.0 ships different native assets
from the Avalonia.Skia 12.2.1 graph, which uses 3.119.4. The follow-up keeps
3.119.4 for the desktop managed/native pair.

Source and XML checks are complete. Hosted checks on the follow-up head and
combined compatibility with #718 and #754 are pending.

Hosted Android CI at e80b1629 failed at D8 because the newer Core AAR
overlapped the transitive Core.Ktx AAR. NuGet's Core.Ktx 1.19.1 manifest
requires Core 1.19.1 for net10.0-android36.0. Comparing the published AARs
found 127 duplicate classes with Core.Ktx 1.17.0.2 and zero with Core.Ktx
1.19.1. Pin both AndroidX Core packages to 1.19.1 and rerun hosted checks.

Merge reconciliation against main 11e6e99 keeps Serilog.Extensions.Hosting
11.0.0 from #718 and Serilog 4.4.1 plus its File sink 7.0.0 from #766.
The AndroidX pair stays at 1.19.1. Verify the merged index against both inputs
before committing and rerun hosted checks on the resulting head.

The Linux test job on f6b6423 reported 218 failures out of 4,992. Of these,
164 were discovery failures in AvaloniaFactDiscoverer. xUnit 4 removed the
GetTestCaseDetails overload that the Avalonia adapter calls. Restore xunit.v3
3.2.2, the last stable 3.x release and the version that Avalonia.Headless.XUnit
12.2.1 in #754 was built against. Keep the existing test selection and VSTest
adapter. Recheck the 51 headless resource, platform and initialization
failures after restoring discovery. Two download timeouts and one consent
assertion in UpdateNotificationViewModelRollbackAssistanceTests also need
a rerun before attribution.

Integrated main 031ef0d, including #754 and #744. The test project uses
Avalonia.Headless.XUnit 12.2.1, xunit.v3 3.2.2, and VSTest adapter 4.0.1.
AndroidX Core and Core.Ktx stay paired at 1.19.1. The owner authorized
skipping the local build hook for these commits and running checks in
GitHub Actions before merge.
