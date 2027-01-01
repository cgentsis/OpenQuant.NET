# 05 — Full verification and review gate

## Goal

Confirm the complete canonical symbol layer builds cleanly, passes all unit tests and offline checks, and produces an approved review report before handoff.

## Acceptance criteria

- `dotnet build -c Debug`: 0 warnings, 0 errors.
- `dotnet test -c Debug --filter "Category!=Integration"`: all non-integration tests pass with 0 failures (888 prior baseline; net new model and equality/extraction tests added by the symbol/instrument split).
- `git diff --check`: clean.
- `node C:\Src\Personal\OpenCodeToolKit\skills\review-gate\run.js --type code`: `scripted_verdict: pass`; review report `docs/reviews/code.md` (git-ignored) present and consistent.
- No stubs, placeholders, `TODO`, or empty method bodies in new code.
- README snippets match actual API; `ARCHITECTURE.md` accurate.
- Working tree changes limited to the planned files.
- Grep gates:
  - No `new CanonicalSymbol(` containing `AssetClass`, `strike`, or `expiration` in README, ARCHITECTURE.md, or docs/plans.
  - No `former CanonicalSymbol`, `port mechanically`, or `CS0122` in any `src/` file.

## Files/areas to change

- `docs/reviews/code.md` (git-ignored output of review gate; do not commit)
- Fix any defects discovered during verification in the owning T01–T04 files.

## Architecture impact

None; verification only.

## Dependencies and order

- Depends on: T01, T02, T03, T04.
- Blocks: none (final gate).
- Sequence: 5.

## Verification/tests

Commands to run from the worktree root:

```bash
dotnet build -c Debug
dotnet test -c Debug --filter "Category!=Integration"
git diff --check
node C:\Src\Personal\OpenCodeToolKit\skills\review-gate\run.js --type code
```

## Risks and rollback

- Risk: lingering SonarAnalyzer/StyleCop warnings with `TreatWarningsAsErrors`. Mitigation: fix at source; do not suppress rules without justification.
- Risk: live Yahoo/IB integration tests remain network/TWS dependent; excluded from the required gate (`Category!=Integration`), report any optional integration results separately.
- Rollback: individual defective commits/files can be reverted without affecting the rest of the layer.

## Estimate/size

S

## Milestone mapping

M3 — Verification
