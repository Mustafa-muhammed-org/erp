---
name: root-cause-debugging
description: Use whenever something is broken, failing, throwing, returning wrong numbers, flaky, or "not saving" — before proposing any fix. Enforces reproduce → trace → prove the cause → fix the cause, and lists the forbidden symptom-patches that broke this codebase (auth bypasses, swallowed errors, local fallbacks, clamping).
---

# Root-cause debugging

**Iron rule: no fix without a proven root cause.** A fix you cannot explain with evidence is a guess, and guesses are how this codebase ended up with `password 123` and 259 swallowed errors.

## Phase 1 — Reproduce

1. Get the exact symptom: error code, HTTP status, message, screen, input, user role, tenant.
2. Reproduce it yourself, in the running app or with `curl`. Write the exact steps.
3. If you cannot reproduce it, gather more data (backend log, browser Network tab, `localStorage` contents). Do not fix what you cannot see.

Useful tools in this repo:
- Backend log: run the API in a terminal and read its output; EF logs SQL in Development.
- Browser: Network tab for the real request/response; Application tab for `localStorage` keys `zilox_tenant_{slug}_*`.
- Database: `psql "$DATABASE_URL"` and query the table directly. Remember the EF global tenant filter — raw SQL sees every tenant.

## Phase 2 — Trace to the source

Follow the data from where the symptom appears back to where the wrong value was created:

```
Screen shows wrong value
  → which component renders it, from which state?
  → which service filled that state: fetch (which URL?) or localStorage (which key?)
  → which controller action / service method produced the response?
  → which query / which write produced the stored value?
  → which earlier step wrote it wrong?
```

Questions that usually find the cause here:
- Is this screen actually server-backed, or does it read `localStorage`? (audit §1.3)
- Does the request even reach the server? Many calls are `fetch(...).catch(() => {})` and fail silently.
- Does the client send local ids like `PRD-1234` / `WH-01` where the server expects a `Guid`?
- Is the tenant resolved from the token, or from a header that may be stale?
- Does the table exist with the columns EF expects on this database? (schema drift: three SQL init files disagree with the EF model)
- Is the value written by two different code paths (e.g. `stock_movements` and `inventory_transactions`)?
- Is a startup script changing data at every boot? (`Program.cs` runs SQL scripts on startup, including `17_remove_seeded_expense_categories.sql`)

## Phase 3 — Prove the cause

State one hypothesis: "X happens because Y, at file:line." Then prove it with the smallest possible experiment (a log line, a query, a single-variable change). If the experiment disproves it, form a new hypothesis. Do not stack fixes.

**After two disproved hypotheses, stop.** Summarize what you tested and what you saw, and ask. Repeated failed fixes usually mean the design is wrong (e.g. the feature is local-only and the server never had the data), and that is a decision for the owner.

## Phase 4 — Fix the cause

- Fix where the wrong value is created, not where it is displayed.
- Keep the fix as small as the cause. Do not refactor around it.
- Re-run the reproduction: the symptom is gone. Run the failure path: errors still surface. Run the checks in `AGENTS.md` §5.
- If the same cause exists in other places, list them in your report; fix them only if the task covers them.

## Forbidden "fixes" (each one has happened in this repo)

| Symptom | Forbidden patch | What to do instead |
|---|---|---|
| Login fails | Accept a fixed password / skip hash check / log in locally when the server says no | Find why the hash or user lookup fails |
| API returns 401/403 | Remove `[Authorize]`, add `[AllowAnonymous]`, send `X-Platform-SuperAdmin` | Find why the token or permission is missing |
| Request throws | Wrap in `try { } catch { }` and return success | Find why it throws; return a proper error code |
| Request fails offline | Write to `localStorage` and pretend it saved | Show the error; offline is a designed feature, not a fallback |
| Stock goes negative | `Math.Max(0, qty)` | Reject the operation that oversells; lock the row |
| Missing value | `?? 0`, `?? 'الكرخ'`, `|| 1`, default ids | Find why the value is missing; validate and reject |
| Number wrong by a factor | Multiply/divide by a constant (e.g. `1520`) | Find where currency or unit is lost |
| Table/column missing | `CREATE TABLE IF NOT EXISTS` added to `Program.cs` | Schema change through the process in `database-schema` |
| Type error | `any`, `as unknown as`, `!`, `dynamic` | Fix the type |
| Lint error | `// eslint-disable`, `// oxlint-ignore` | Fix the code |
| Build warning in your change | Suppress it | Fix it |
| Failing check | Delete or skip it | Fix the code, or report why you can't |

## Report

Include in your report: the reproduction steps, the proven cause with file:line, the fix, the re-run result, and other places with the same cause.
