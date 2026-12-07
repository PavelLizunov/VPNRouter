# Align logging and test dependencies

PR #775 combines the logging and VSTest pins from #772, #773 and #775.
The base is `cae52e3086e623e41564b00e42631ac2bd5992c9`.
The update changes NuGet versions without changing code, workflows or the Android dependency graph.

Keep Serilog at 4.4.2 wherever these PRs update it. That version meets the
minimum declared by Serilog.Sinks.File 8.0.0. Keep Avalonia, AndroidX, ETW,
GeoIP and Go changes in the wider #766 review.

Risk is limited to package resolution, file logging and the test runner.
Rollback is a revert of the consolidated package changes.

Verification covers the exact project/package changes and NuGet metadata,
followed by the full PR checks and the Windows updater workflow on this head.
