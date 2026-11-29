---
name: code-review
description: Use when reviewing any diff — your own before reporting done, or another agent's or human's change. Gives a severity-ranked checklist tuned to this codebase's real failure patterns (hidden failures, tenant leaks, header-trusted auth, unlocked balances, local-only data, float money) and the required review output format.
---

# Code review

Review the diff as if it will run in a shop tomorrow with real money. Your job is to find what will break or leak, not to restyle.

## How to review

1. Read the task and the plan the author wrote. Know what the change is *supposed* to do.
2. Read the full diff, then open the changed functions in full — bugs hide in the unchanged lines around a change.
3. For every changed function, find its callers (`grep` across `backend/`, `web-dashboard/`, `mobile-app/`, `desktop-host/`).
4. Run the checks in `AGENTS.md` §5 yourself. Do not trust the author's report.
5. Reproduce at least the main behavior and one failure path.

## Checklist (in priority order)

### Critical — block the change
- [ ] **Hidden failure:** empty `catch`, `.catch(() => {})`, `catch (_) {}`, success shown before/without server confirmation, fallback to local/demo/default data, `Math.Max(0, …)`, `?? 0` on money.
- [ ] **Auth weakened:** removed `[Authorize]`, added `[AllowAnonymous]`, new public endpoint, special-case user or password, permission check moved to the UI only.
- [ ] **Tenant leak:** tenant read from a header/body/query; `IgnoreQueryFilters()` without an explicit `TenantId ==` condition; raw SQL without `tenant_id`; Redis/cache key without tenant id; unique constraint without `tenant_id`.
- [ ] **Secret or credential** in code, seed, script, test, doc or config.
- [ ] **Money or stock** computed with `float`/`double`/JS `number` arithmetic, or totals trusted from the client.
- [ ] **Balance race:** read-modify-write of `current_balance` / stock quantity without `FOR UPDATE` or atomic SQL in the same transaction.
- [ ] **Partial write:** document, stock movement and money movement not in one transaction; a failure halfway leaves inconsistent data.
- [ ] **Destructive startup code:** SQL that deletes or rewrites data at every boot, or DDL added to `Program.cs`.
- [ ] **Mass assignment:** request body bound straight to an EF entity.

### Major — must be fixed or explicitly accepted by the owner
- [ ] Negative or zero quantities accepted; discounts without a cap or permission.
- [ ] New business data written to `localStorage`, or a new "write locally, sync later" path.
- [ ] Error returned as `ex.Message` or free text instead of `errorCode`.
- [ ] Hardcoded user-facing string, or `isAr ? '…' : '…'` in new code; translation missing in `ar` or `en`.
- [ ] Hook after a conditional `return` (rules-of-hooks).
- [ ] Unbounded `ToListAsync()` / `findAll` on a table that grows (invoices, movements, products).
- [ ] Document numbers from `Random` (collisions).
- [ ] Day/month computed in UTC instead of tenant time zone.
- [ ] Behavior changed without updating the callers in other apps (Flutter, WPF bridge).
- [ ] UI that breaks the shared Firmont/Inbex identity: hardcoded hex colors, Tailwind default `indigo` used as the brand color, a font other than Thmanyah Sans, raw controls where shared components exist, a non-Hugeicons icon, layout-property animation, or a screen broken in dark mode or RTL (see the `design-system` checklist).

### Minor
- [ ] Unrelated changes mixed in (formatting, renames, refactors).
- [ ] New dependency without justification.
- [ ] Dead code, commented-out code, debug logging left in.
- [ ] Names that lie (e.g. `syncToServer` that only writes locally).

## Output format

```
## Verdict: APPROVE | CHANGES REQUIRED | BLOCK

## Findings
1. [CRITICAL] backend/Controllers/X.cs:120 — <what is wrong>
   Scenario: <concrete input → wrong result>
   Fix: <specific>
2. [MAJOR] ...
3. [MINOR] ...

## Checks I ran
- <command> → <result vs baseline>
- <reproduction> → <result>

## Not checked
- <what and why>
```

Every finding needs a concrete scenario (input → wrong output). If you cannot describe one, it is a question, not a finding — label it `[QUESTION]`.

Do not approve a change you could not run or reason about end to end. Say so instead.
