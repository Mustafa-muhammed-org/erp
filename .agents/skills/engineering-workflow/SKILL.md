---
name: engineering-workflow
description: Use at the start of every task that changes code in this repository (feature, fix, refactor, config). Defines the mandatory sequence understand → plan → change → verify → report, the definition of done, the report template, and when to stop and ask. Replaces "anti-laziness" rules with a process that can be checked.
---

# Engineering workflow

"Don't be lazy" is not enforceable. A process with evidence is. Follow these steps in order for every task. Do not skip a step because the task "looks small" — the worst bugs in this codebase came from small "quick fixes".

## Step 1 — Understand before touching anything

1. Restate the task in one or two sentences. If you cannot, ask.
2. Load the domain skill(s) for the area (see the table in `AGENTS.md` §6).
3. Open `docs/SYSTEM_AUDIT_AND_ROADMAP.md` and read every finding that mentions the files or feature you will touch. Note the IDs (e.g. B3, S2).
4. Read the code you will change **and** trace it end to end:
   - UI: which view → which service function → which `fetch` URL (or which `localStorage` collection).
   - API: which controller action → which service → which tables → what else writes those tables.
   - Find every caller of a function before you change its signature or behavior (search the whole repo, including `mobile-app/` and `desktop-host/`).
5. Find out where the data for this feature actually lives today: server, `localStorage`, or both. Many screens look server-backed but are local-only (audit §1.3 table).
6. Write down what you learned in 3–8 bullets. If the current behavior surprises you, that is a finding — report it.

## Step 2 — Plan

Write a short plan before editing:

```
Goal: <one line>
Root cause / reason: <one line, with file:line evidence>
Changes:
  - <file>: <what and why>
Verification:
  - <exact commands>
  - <exact manual reproduction steps>
Out of scope (noticed, not fixing): <list or "none">
```

**Wait for confirmation** before editing when the change touches: authentication, permissions, tenancy, database schema, money movement, stock movement, POS checkout, data deletion, or a new dependency. For everything else, proceed after writing the plan.

## Step 3 — Change

- Fix the cause, not the symptom (see `root-cause-debugging`).
- Smallest complete change. Complete means: compiles, all imports, all branches handled, errors surfaced, translations added in both `ar` and `en`.
- Never leave: `TODO`, `FIXME`, `// ... rest of code`, stub functions that return fake data, commented-out old code, `console.log` debugging, unused variables you introduced.
- Match the conventions of the surrounding code unless they violate `AGENTS.md`. When the surrounding code violates the rules (e.g. a swallowed error right next to your change), do **not** copy the pattern. Fix it only if it is part of your task; otherwise list it under "found, not fixed".
- One concern per change. If you discover a second problem, finish the first, then report the second.

## Step 4 — Verify

Follow the `verification` skill. Minimum:
- The checks in `AGENTS.md` §5 for every part you touched, compared with the baseline.
- An end-to-end reproduction of the behavior you changed, in the running app or with `curl`, including at least one failure path (invalid input, missing permission, server down).

If you cannot run something (no database, no Windows for WPF, etc.), say so explicitly. Do not substitute "the code looks right".

## Step 5 — Report

Use exactly this structure:

```
## What changed
- <file>: <change> (why)

## Root cause
<one paragraph; for features, "n/a">

## Verification
- Ran: <command> → <result, with numbers vs baseline>
- Reproduced: <steps> → <observed result>
- Failure path: <steps> → <observed result>

## Not verified
- <what and why> (or "nothing")

## Found but not fixed
- <issue, file:line, audit ID if any> (or "nothing")

## Risks / follow-ups
- <or "none">
```

## Definition of done

All of these are true:
- [ ] The behavior works end to end, and you saw it work.
- [ ] Failure paths show a real error to the user; nothing fails silently.
- [ ] No check got worse than the baseline; no new lint error or warning in touched files.
- [ ] No new `localStorage` business data, no new fallback, no new swallowed error.
- [ ] Every new user-facing string exists in both `ar` and `en`.
- [ ] New/changed endpoints are `[Authorize]` with the right `[HasPermission]`, and tenant comes from the token.
- [ ] The report is complete and honest, including what was not verified.

## Stop and ask when

- The task needs a business rule the code does not define (costing, rounding, tax, credit, returns, approvals).
- The "fix" you are about to make would weaken a check, permission or validation.
- You have tried two different fixes and neither worked — stop, summarize the evidence, and ask. Do not try a third guess.
- The change is much larger than the request implied.

## Anti-patterns that count as failing the task

| Doing this | Instead |
|---|---|
| Making an error message disappear | Make the cause disappear |
| Adding `try/catch` around a crash | Find why it throws |
| Returning demo/default data when the API fails | Show the error |
| `if (password === '123') return true` style bypass | Fix the real auth path |
| Copying a whole file back with "improvements" everywhere | Edit only the lines the task needs |
| "Done ✅" without a run | Report what you ran and saw |
| Deleting or skipping a failing check | Fix the code or report why you can't |
