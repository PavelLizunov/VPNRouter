# Keep Android and Core YAML packages aligned in PR #807

Integrate the patch updates with audited main. Android compiles the same
Core parser, so its YAML library and generator must match Core. Preserve
the remaining dependency updates. Compare both XML projects and rely
on hosted CI for compilation, tests and packaging.

## Outcome

Both project files declare 18.1.1 for both packages. XML assertions passed.
Hosted verification is pending on the combined revision.
