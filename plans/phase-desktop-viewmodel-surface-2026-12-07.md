# Restore Desktop ViewModel contract checks

- Issue: #666
- Branch: dsh/restore-mvm-surface-666-20261207
- Base: c4a5bf6ac67221a26604058a42cdb7f7f4a26392
- Risk: low. Test and owning instructions only.
- Rollback: revert the test and guidance commit.

## Why

The former MainWindowViewModel characterization tests were removed in
`5dd51681`. The remaining hash constants and private helper run no assertions.
The old test included non-public members and let Linux drift pass.

## What

Verify a reviewed set of public ViewModel members used by the desktop shell,
Simple Home, and subscription picker. Check actual compiled property types,
accessors, and generated command types. Review each expectation against current
source and its consumer before pinning it. Remove the unused hash helper and
align App and ViewModels instructions with the executable scope.

## Verification

1. Build the Release solution in hosted Linux CI.
2. Verify xUnit discovers and passes the contract in Linux and Windows CI.
3. Check links and descriptions in the two owning instructions.
4. Independently review the assertions against existing consumers and source.
5. No UI exercise is required for the test-only change.
6. Compare production source before and after to establish no API delta.

## Outcome

The executable theory verifies 15 public binding descriptors, including the
generated command properties. The published r5 Windows and Linux assemblies
agree on the expected types and public accessors. Both archive checksums were
verified. Main at the task base has the same ViewModel and view sources as r5.
The inactive hash helpers were removed and the App guidance describes the
specific checked surface. Exact-revision hosted CI is pending.
