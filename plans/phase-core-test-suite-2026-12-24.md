# Core test suite

## Why

The owner asked to keep only the most important tests, about 10 percent.

## What

- Reduce `VPNRouter.Tests` from 3,748 test methods to 408.
- Keep checks for traffic and DNS leaks, kill switch, connection and rollback,
  updates, secrets, settings and user data, subscriptions and privileged helpers.
- Keep every test that a CI workflow selects by name.
- Remove unused fixtures and references to deleted tests.
- Add the rule for new tests to `VPNRouter.Tests/AGENTS.md`.

Production code and the Go, Python, Java, shell and headless suites do not change.

## Risk

Deleted tests no longer catch regressions in secondary parsing, formatting, layout
and rare edge cases. Rollback: revert this change; Git keeps every deleted test.

## Gates

1. Release build succeeds in PR CI.
2. The remaining Linux and Windows suites pass in PR CI.
3. Workflow filters that select tests by name still match tests.
4. Deliberate breakages of protected behavior fail the remaining suite.
5. Documentation has no commands for deleted test classes.
6. WINBRAT UI gate: not applicable, production code does not change.

## Outcome

- Linux and Windows PR CI passed with the reduced suite at `303acf5c`.
- Eleven protections were broken on purpose in #842. The suite caught ten.
  Private file permissions were missed, so the existing Unix permission test now
  checks files and literal modes.
