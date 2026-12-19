---
type: code
head: dac9e3a2b5c2d84a2e2e9fad3a8069f290bf57a8
scripted_verdict: pass
advisory_notes: |-
  Reviewer: baseline checks pass; version.json is the correct base-version source for a repo using Nerdbank.GitVersioning; full-history DocFX verified with 0 errors.
  Devil's Advocate: pushing this branch alone will not trigger Docs or Publish (both are push-to-main); a PR runs CI but not those two workflows. Also, sed parsing assumes the current simple top-level version.json shape.
approved: true
---
# Review gate report - code

Scripted verdict: **pass** (authoritative; advisory notes cannot change it).
Baseline runner: `verification-before-completion`.
Head: `dac9e3a2b5c2d84a2e2e9fad3a8069f290bf57a8`.

## Check results

| Check | Result | Output |
| --- | --- | --- |
| dotnet build -c Debug | PASS | Determining projects to restore...   All projects are up-to-date for restore.   OpenQuant.NET -> C:\Src\Personal\OpenQuant.NET\worktrees\fix-ci-cd\bin\OpenQuant.NET\Debug\net11.0\OpenQuant.NET.dll   OpenQuant.NET.Tests -> C:\Src\Personal\OpenQuant.NET\worktrees\fix-ci-cd\bin\OpenQuant.NET.Tests\Debug\net11.0\OpenQuant.NET.Tests.dll  Build succeeded.     0 Warning(s)     0 Error(s)  Time Elapsed 00:00:00.47 |
| dotnet test -c Debug --filter "Category!=Integration" | PASS | Determining projects to restore...   All projects are up-to-date for restore.   OpenQuant.NET -> C:\Src\Personal\OpenQuant.NET\worktrees\fix-ci-cd\bin\OpenQuant.NET\Debug\net11.0\OpenQuant.NET.dll   OpenQuant.NET.Tests -> C:\Src\Personal\OpenQuant.NET\worktrees\fix-ci-cd\bin\OpenQuant.NET.Tests\Debug\net11.0\OpenQuant.NET.Tests.dll Test run for C:\Src\Personal\OpenQuant.NET\worktrees\fix-ci-cd\bin\OpenQuant.NET.Tests\Debug\net11.0\OpenQuant.NET.Tests.dll (.NETCoreApp,Version=v11.0) A total of 1 test files matched the specified pattern.  Passed!  - Failed:     0, Passed:   271, Skipped:     0, Total:   271, Duration: 2 s - OpenQuant.NET.Tests.dll (net11.0) |
| git diff --check | PASS | - |

## Advisory council appendix

### Reviewer
- Confirmed `scripted_verdict: pass` from the authoritative baseline runner: build, 271 tests, and diff check all pass.
- Confirmed `.github/workflows/publish.yml` previously grepped a `<Version>` property that does not exist; `version.json` is the actual base-version source alongside Nerdbank.GitVersioning.
- Confirmed `.github/workflows/docs.yml` needed a full checkout. Local reproduction: depth-1 clone produced NBGV shallow-clone failure plus `CS8632` errors and DocFX failure; full clone produced `Build succeeded with warning` and `0 error(s)`.

### Devil's Advocate
- Challenge: pushing the branch alone will not exercise the two workflows that failed. Docs and Publish trigger on `push` to `main`; a PR triggers `CI` but not Docs/Publish. Concrete improvement: open the PR to get PR CI, then either merge to `main` to trigger the failing workflows or manually dispatch Docs and wait for the publish run on `main` to validate Pack/Publish end to end.
- Challenge: `sed` parsing assumes the current simple top-level `"version"` line in `version.json`. Concrete improvement if the file grows nested version fields: use NBGV's exported `GitBuildVersionSimple` or pin `jq` on the runner. Accepted for the current file.
