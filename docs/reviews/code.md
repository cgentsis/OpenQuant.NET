---
type: code
head: a2d61755f28de5de0771b303c1115927bd1ea327
scripted_verdict: pass
advisory_notes: "Reviewer: uncommitted IB correctness, execution-fill/commission correlation, account/option identity, open-order drain, cash-balance fallback, tests/docs, and workflow SDK-version fixes are covered by the passing scripted checks; earlier live TWS integration passed 7/7 after the cash fallback fix and local integration config is disabled. Devil's Advocate: open-order callbacks remain uncorrelated by request ID (drain mitigates but cannot eliminate late-callback risk), live TWS evidence is point-in-time, and GitHub Actions remote checks have not rerun after the workflow SDK edits. Advisory only."
approved: true
---
# Review gate report - code

Scripted verdict: **pass** (authoritative; advisory notes cannot change it).
Baseline runner: `verification-before-completion`.
Head: `a2d61755f28de5de0771b303c1115927bd1ea327`.

## Check results

| Check | Result | Output |
| --- | --- | --- |
| dotnet build -c Debug | PASS | Determining projects to restore...   All projects are up-to-date for restore.   OpenQuant.NET -> C:\Src\Personal\OpenQuant.NET\worktrees\interactive-brokers-client\bin\OpenQuant.NET\Debug\net11.0\OpenQuant.NET.dll   OpenQuant.NET.Tests -> C:\Src\Personal\OpenQuant.NET\worktrees\interactive-brokers-client\bin\OpenQuant.NET.Tests\Debug\net11.0\OpenQuant.NET.Tests.dll  Build succeeded.     0 Warning(s)     0 Error(s)  Time Elapsed 00:00:00.49 |
| dotnet test -c Debug --filter "Category!=Integration" | PASS | Determining projects to restore...   All projects are up-to-date for restore.   OpenQuant.NET -> C:\Src\Personal\OpenQuant.NET\worktrees\interactive-brokers-client\bin\OpenQuant.NET\Debug\net11.0\OpenQuant.NET.dll   OpenQuant.NET.Tests -> C:\Src\Personal\OpenQuant.NET\worktrees\interactive-brokers-client\bin\OpenQuant.NET.Tests\Debug\net11.0\OpenQuant.NET.Tests.dll Test run for C:\Src\Personal\OpenQuant.NET\worktrees\interactive-brokers-client\bin\OpenQuant.NET.Tests\Debug\net11.0\OpenQuant.NET.Tests.dll (.NETCoreApp,Version=v11.0) A total of 1 test files matched the specified pattern.  Passed!  - Failed:     0, Passed:   271, Skipped:     0, Total:   271, Duration: 2 s - OpenQuant.NET.Tests.dll (net11.0) |
| git diff --check | PASS | warning: in the working copy of '.github/workflows/ci.yml', LF will be replaced by CRLF the next time Git touches it warning: in the working copy of '.github/workflows/codeql.yml', LF will be replaced by CRLF the next time Git touches it warning: in the working copy of '.github/workflows/publish.yml', LF will be replaced by CRLF the next time Git touches it warning: in the working copy of 'src/OpenQuant.NET/IPortfolioProvider.cs', LF will be replaced by CRLF the next time Git touches it warning: in the working copy of 'src/OpenQuant.NET/Models/ExecutionFill.cs', LF will be replaced by CRLF the next time Git touches it warning: in the working copy of 'src/OpenQuant.NET/Models/Instrument.cs', LF will be replaced by CRLF the next time Git touches it warning: in the working copy of 'src/OpenQuant.NET/Models/OpenOrder.cs', LF will be replaced by CRLF the next time Git touches it warning: in the working copy of 'src/OpenQuant.NET/Models/Trade.cs', LF will be replaced by CRLF the next time Git touches it warning: in the working copy of 'src/OpenQuant.NET/Providers/InteractiveBrokers/AccountSummaryParser.cs', LF will be replaced by CRLF the next time Git touches it warning: in the working copy of 'src/OpenQuant.NET/Providers/InteractiveBrokers/IInteractiveBrokersClient.cs', LF will be replaced by CRLF the next time Git touches it warning: in the working copy of 'src/OpenQuant.NET/Providers/InteractiveBrokers/InteractiveBrokersProvider.cs', LF will be replaced by CRLF the next time Git touches it warning: in the working copy of 'tests/OpenQuant.NET.Tests/Providers/InteractiveBrokers/InteractiveBrokersProviderTests.cs', LF will be replaced by CRLF the next time Git touches it |

## Advisory council appendix

_Advisory only: these notes cannot change `scripted_verdict` or set `approved`._

### Reviewer (advisory)
- Scope: uncommitted IB client/state-machine fixes, execution-fill retrieval and commission correlation, account/option identity fields, nullable timestamps, open-order drain, cash-balance fallback, tests/docs, and workflow SDK-version alignment.
- Evidence: this gate's `dotnet build -c Debug` and `dotnet test -c Debug --filter "Category!=Integration"` passed (271/271). Earlier `dotnet build -c Release` and filtered Release tests passed (225/225). Live IB integration passed 7/7 against TWS after the `SettledCash`→`TotalCashValue` fallback; local config restored to `"enabled": false`.
- No source edits were made by the gate itself; it only regenerated this report.

### Devil's Advocate (advisory)
- Open-order requests still have no reqId/cancellation correlation; drain-before-reuse reduces contamination but cannot fully eliminate it.
- Live TWS evidence is point-in-time and account-specific; CI excludes integration tests.
- Workflow SDK-version changes were verified locally with `dotnet build -c Release`, but remote GitHub Actions reruns have not been observed.

### Concrete improvement
- After pushing, confirm PR #36 check runs are green and review any remaining GitHub Actions SDK/dependency warnings separately.
