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
