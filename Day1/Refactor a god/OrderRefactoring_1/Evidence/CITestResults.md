# CI Test Results

## Current version: PENDING

The changes of 2026-12-17 (101 tests) have not run on GitHub Actions yet. Local results do not count as CI evidence.

To complete this section after the push:

1. Open PR #28 and wait for the `.NET Tests` workflow.
2. Check the commit SHA and the step "Run Day 1 tests". Expected: 101 passed, 0 failed, 0 skipped.
3. Record the run link, commit SHA and test line here.

## Previous version: passed

| | |
|---|---|
| Run | [49810044135](https://github.com/thinkbridge-rnd/ThinkSchool--Dhananjay-Kale/actions/runs/49810044135) |
| Commit | `cec1d382b48e48e4a970978db4e25ce4dd534bcc` |
| Date | 2026-12-16 |
| Result | Success |

```text
Passed!  - Failed:     0, Passed:    25, Skipped:     0, Total:    25, Duration: 2 s - OrderRefactoring_1.Tests.dll (net10.0)
```

This run does not cover the concurrency, rollback, cancellation or regression tests, which were added later.

## Workflow

`.github/workflows/dotnet.yml` runs for pull requests to `practice`, the base of PR #28. It did not need changes:

- It installs .NET SDK `10.0.x`.
- `dotnet test` restores, builds and tests the API and test projects in Release.
- The tests create their own SQLite databases. They need no server, local database or secret.

The `Day 4 CI` workflow also runs on this branch, but it does not build Day 1.
