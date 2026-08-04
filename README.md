# solution-lint

**Static analysis for unpacked Microsoft Dataverse solutions. Catches the defects that pass code review, pass testing, and surface later as a deployment failure, a security finding, or a French-preference user reading an English column heading.**

```bash
solution-lint ./src/solutions/GrantFlow.Core --format sarif --output lint.sarif
```

---

## Why this exists

A Development Manager can write a standard down. Whether it is followed is a different question.

Dataverse solutions are the part of a Power Platform delivery where standards go to die, for a specific reason: the source of truth is a twelve-thousand-line XML file that nobody reads in a pull request. A column created under the wrong publisher, a security role granting organisation-scoped delete, a French label quietly missing — all three are one line in a diff that a reviewer skims, and all three are expensive later.

The costs arrive separately and long after the commit:

| Defect | What it costs, and when |
|---|---|
| Component under the wrong publisher | A deployment that succeeds in Test and fails in Production with a missing dependency |
| Choice value outside the publisher's range | A collision with another solution, in historical data that can no longer say which meaning was intended |
| Label missing a language | A complaint, and a translation backlog against records already in production |
| Organisation-scoped delete | A security assessment finding, weeks after the role passed every functional test |

Each is trivially detectable from the solution XML. None is detectable by reading a diff.

This is the tool that reads the diff.

## What it does

Six rules, run over an unpacked solution, each reporting a file, a line, what is wrong, and what to do about it.

| Rule | Title | Default | What it catches |
|---|---|---|---|
| `SL001` | Label missing a required language | error | A table, column or choice option with no French label. The failure mode that never happens deliberately and always happens eventually |
| `SL002` | Component does not use the publisher prefix | error | A component created in the default solution, which will not travel with this one |
| `SL003` | Organisation-scoped destructive privilege | warning | Delete, Write, Assign or Share granted across the whole organisation — usually one click too far on the privilege slider |
| `SL004` | Table has no description | warning | The table nobody will delete and nobody can explain, two years on |
| `SL005` | Choice value outside the publisher's range | error | A value allocated under another publisher, waiting to collide |
| `SL006` | Text column left at the maximum length | info | A column where nobody decided what it holds |

Every rule states its own rationale in code, and a test fails if a rule ships without one. A rule nobody can justify is a rule that gets suppressed the first time it is inconvenient — and it should be.

## What the output looks like

Run against this repository's own fixture solution:

```
SL001 — ERROR (2)
------------------------------------------------------------------------
  Other\Customizations.xml:36
    Column 'grf_application.grf_titleen' has no label for language 1036 (French).
  Other\Customizations.xml:95
    Choice option 'grf_applicationstatus = 100000001' has no label for language 1036 (French).

  Fix: Add a label for language 1036. In a model-driven app this is set through the maker
  portal's language switcher, then exported; do not hand-edit the solution XML.

SL005 — ERROR (1)
------------------------------------------------------------------------
  Other\Customizations.xml:102
    Choice 'grf_applicationstatus' has option value 200000000, outside this publisher's
    range 100000000–100009999.

  Fix: Recreate the option with the solution's publisher selected so a value is allocated
  from the correct block. If the choice already carries production data, this needs a
  migration rather than an edit.

========================================================================
SampleSolution: 4 error(s), 2 warning(s), 1 note(s) across 12 component(s).
```

Two things in that output are deliberate and load-bearing.

**Findings are grouped by rule, not by file.** A developer fixing missing French labels fixes all of them in one pass. Interleaving them with unrelated findings turns one pass into several.

**Every finding says how to fix it.** A linter that reports a problem without saying what to do about it generates work rather than removing it, and the predictable result is that the rule gets suppressed instead of the problem fixed.

## SARIF, which is the point

Text output goes in a build log. Nobody reads build logs.

```bash
solution-lint ./src/solutions/GrantFlow.Core --format sarif --output lint.sarif
```

```yaml
- uses: github/codeql-action/upload-sarif@v3
  with:
    sarif_file: lint.sarif
```

Now each finding is an annotation on the exact line of the pull request that introduced it. The reviewer sees *this column has no French label* against the column, in the diff, before merge — instead of finding out from a user.

That is the difference between a standard that is written down and a standard that holds.

## Using it

Install as a .NET tool and pin the version, so a pipeline gets the same rules every run:

```bash
dotnet tool install --global SolutionLint.Cli --version 1.0.0
```

Gate a pull request on errors only, while still reporting the rest:

```bash
solution-lint ./src/solutions/GrantFlow.Core --fail-on error
```

Tighten the gate once a team is clean:

```bash
solution-lint ./src/solutions/GrantFlow.Core --fail-on warning
```

Switch off a rule that does not apply to your programme, rather than ignoring its output:

```bash
solution-lint ./src/solutions/GrantFlow.Core --suppress SL006
```

Lint a single-language solution:

```bash
solution-lint ./src/solutions/GrantFlow.Core --languages 1033
```

### Exit codes

Distinct on purpose. A pipeline needs to tell *the solution has problems* from *the linter could not read the solution* — the first is a change to reject, the second is a broken build step. A tool that returns `1` for both makes a mistyped path look like a failing quality gate for as long as it takes someone to read the log.

| Code | Meaning |
|---|---|
| `0` | Nothing at or above the `--fail-on` severity |
| `1` | Findings at or above the `--fail-on` severity |
| `2` | The command line was wrong |
| `3` | The solution could not be read |

## How it is built

```
src/SolutionLint.Core/     Model, parser, rules, engine, output writers
src/SolutionLint.Cli/      Command-line front end, packaged as a dotnet tool
tests/fixtures/            A real unpacked solution carrying one of each defect
tests/SolutionLint.Core.Tests/   37 tests
```

**No package references in the core library.** A tool that runs in a build pipeline should not drag a dependency graph into it — every package is one the pipeline restores, one a licence review covers, and one somebody triages a CVE for at an inconvenient moment. `XDocument` and `System.Text.Json` are in the box and do everything this needs.

**The fixture is a real solution, not a string.** Parsing from a string in a test would skip the file discovery, the line-number wiring, and the relative-path handling — which is most of what the parser actually does.

**Counts are asserted exactly, not as "at least one."** A rule that starts reporting components it should not is a rule that gets suppressed, and the tool with it. A false positive has to fail the build as loudly as a miss.

## Verified state

| Check | Result |
|---|---|
| `dotnet build` | Succeeds, **0 warnings** with `TreatWarningsAsErrors` |
| `dotnet test` | **37 passed**, 0 failed, ~60 ms |
| CLI against the fixture | 4 errors, 2 warnings, 1 note; exit code `1` |
| SARIF output | Validates as SARIF 2.1.0; every result carries a file and a line |

## Limitations, stated plainly

- It reads the solution XML, so it sees what the solution declares. It does not connect to an environment and cannot see runtime configuration, data, or anything about the environment a solution is imported into.
- Six rules is a starting set chosen for cost of detection against cost of the defect, not a complete model of solution quality. It complements the Power Platform Solution Checker rather than replacing it — the Checker analyses code and app behaviour; this analyses the solution's declared structure and the conventions a team agreed to.
- Form and view XML are parsed for structure but not yet analysed. Column references inside forms are the obvious next rule.

## Licence

MIT — see [LICENSE](LICENSE).

Not affiliated with or endorsed by Microsoft. "Dataverse", "Power Platform" and "Dynamics 365" are Microsoft trademarks, used here descriptively.
