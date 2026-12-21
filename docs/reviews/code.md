---
type: code
head: 2b6ccfd0affe31fb39bdc04e3e8aa0c8acc289ed
scripted_verdict: pass
advisory_notes: ""
approved: true
---
# Review gate report - code

Scripted verdict: **pass** (authoritative; advisory notes cannot change it).
Baseline runner: `verification-before-completion`.
Head: `2b6ccfd0affe31fb39bdc04e3e8aa0c8acc289ed`.

## Check results

| Check | Result | Output |
| --- | --- | --- |
| dotnet build -c Debug | PASS | Determining projects to restore...   All projects are up-to-date for restore.   OpenQuant.NET -> C:\Src\Personal\OpenQuant.NET\worktrees\tws-historical-data\bin\OpenQuant.NET\Debug\net11.0\OpenQuant.NET.dll   OpenQuant.NET.Tests -> C:\Src\Personal\OpenQuant.NET\worktrees\tws-historical-data\bin\OpenQuant.NET.Tests\Debug\net11.0\OpenQuant.NET.Tests.dll  Build succeeded.     0 Warning(s)     0 Error(s)  Time Elapsed 00:00:10.28 |
| dotnet test -c Debug --filter "Category!=Integration" | PASS | Determining projects to restore...   All projects are up-to-date for restore.   OpenQuant.NET -> C:\Src\Personal\OpenQuant.NET\worktrees\tws-historical-data\bin\OpenQuant.NET\Debug\net11.0\OpenQuant.NET.dll   OpenQuant.NET.Tests -> C:\Src\Personal\OpenQuant.NET\worktrees\tws-historical-data\bin\OpenQuant.NET.Tests\Debug\net11.0\OpenQuant.NET.Tests.dll Test run for C:\Src\Personal\OpenQuant.NET\worktrees\tws-historical-data\bin\OpenQuant.NET.Tests\Debug\net11.0\OpenQuant.NET.Tests.dll (.NETCoreApp,Version=v11.0) A total of 1 test files matched the specified pattern.  Passed!  - Failed:     0, Passed:   276, Skipped:     0, Total:   276, Duration: 2 s - OpenQuant.NET.Tests.dll (net11.0) |
| git diff --check | PASS | warning: in the working copy of 'docs/reviews/code.md', LF will be replaced by CRLF the next time Git touches it warning: in the working copy of 'src/OpenQuant.NET/Providers/InteractiveBrokers/EWrapperImpl.cs', LF will be replaced by CRLF the next time Git touches it warning: in the working copy of 'tests/OpenQuant.NET.Tests/Providers/InteractiveBrokers/Integration/InteractiveBrokersLiveIntegrationTests.cs', LF will be replaced by CRLF the next time Git touches it |

## Advisory council appendix

_Placeholder for the Reviewer and Devil's Advocate advisory council questions and findings. Advisory only: these notes cannot change `scripted_verdict` or set `approved`._
