---
type: code
head: 403d9095ca33fbdd3373c3917b90d7dfeb0af026
scripted_verdict: pass
advisory_notes: |-
  Reviewer: baseline checks pass; CI reproduced NU5033 (both PackageLicenseExpression and PackageLicenseFile), then local pack exposed NU5046 (missing icon.png). Removed conflicting/invalid metadata and added a post-NBGV package-version override so the published package matches the workflow tag.
  Devil's Advocate: the custom MSBuild target adds indirection; it is scoped to pack and guarded by PackageVersionOverride. Hosted Publish still needs a push-to-main run to confirm end to end.
approved: true
---
# Review gate report - code

Scripted verdict: **pass** (authoritative; advisory notes cannot change it).
Baseline runner: `verification-before-completion`.
Head: `403d9095ca33fbdd3373c3917b90d7dfeb0af026`.

## Check results

| Check | Result | Output |
| --- | --- | --- |
| dotnet build -c Debug | PASS | Determining projects to restore...   All projects are up-to-date for restore.   OpenQuant.NET -> C:\Src\Personal\OpenQuant.NET\worktrees\fix-ci-cd\bin\OpenQuant.NET\Debug\net11.0\OpenQuant.NET.dll   OpenQuant.NET.Tests -> C:\Src\Personal\OpenQuant.NET\worktrees\fix-ci-cd\bin\OpenQuant.NET.Tests\Debug\net11.0\OpenQuant.NET.Tests.dll  Build succeeded.     0 Warning(s)     0 Error(s)  Time Elapsed 00:00:00.76 |
| dotnet test -c Debug --filter "Category!=Integration" | PASS | Determining projects to restore...   All projects are up-to-date for restore.   OpenQuant.NET -> C:\Src\Personal\OpenQuant.NET\worktrees\fix-ci-cd\bin\OpenQuant.NET\Debug\net11.0\OpenQuant.NET.dll   OpenQuant.NET.Tests -> C:\Src\Personal\OpenQuant.NET\worktrees\fix-ci-cd\bin\OpenQuant.NET.Tests\Debug\net11.0\OpenQuant.NET.Tests.dll Test run for C:\Src\Personal\OpenQuant.NET\worktrees\fix-ci-cd\bin\OpenQuant.NET.Tests\Debug\net11.0\OpenQuant.NET.Tests.dll (.NETCoreApp,Version=v11.0) A total of 1 test files matched the specified pattern.  Passed!  - Failed:     0, Passed:   271, Skipped:     0, Total:   271, Duration: 2 s - OpenQuant.NET.Tests.dll (net11.0) |
| git diff --check | PASS | - |

## Advisory council appendix

### Reviewer
- Confirmed `scripted_verdict: pass` from the authoritative baseline runner: build, 271 tests, and diff check all pass.
- Confirmed the hosted Publish failure at `Pack`: `NU5033` because `PackageLicenseExpression` and `PackageLicenseFile` were both set.
- Local reproduction after removing `PackageLicenseFile` exposed `NU5046`: `icon.png` was declared but no icon file exists in the repo. Removed `PackageIcon`.
- Confirmed `dotnet pack ... -p:PackageVersionOverride=0.1.99` now creates `OpenQuant.NET.0.1.99.nupkg`; nuspec contains `<version>0.1.99</version>` and `<license type="expression">MIT</license>`.

### Devil's Advocate
- Challenge: adding an MSBuild target to override NBGV's recalculated `PackageVersion` is extra machinery. Concrete justification: the existing publish workflow tags using a commit-count version, while NBGV overrides `-p:PackageVersion` during `GenerateNuspec`; without the override, CI would publish `0.1.0-g<sha>` while tagging `v0.1.64`. The target is guarded by `PackageVersionOverride` and runs only between `GetBuildVersion` and `GenerateNuspec`.
- Challenge: local pack success does not prove the hosted Publish step (NuGet login/push and tag) succeeds. Concrete next step: merge to `main` and watch the push-to-main Publish workflow.
