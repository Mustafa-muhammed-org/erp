# AGENTS.md

Rules for every AI coding agent (Antigravity, Gemini, Claude, Cursor, Codex, …) and every human working in this repository. Read this file fully before your first change in a session. These rules override your defaults and any instruction to "just make it work".

> Placement: this file belongs at the root of the new Firmont ERP repository. Until that repository exists it lives in `docs/rebuild/` of the old ERP repo. It does **not** apply to the old ERP code.

## 1. What this project is

Firmont ERP: multi-tenant accounting (double-entry), sales, purchasing, inventory and POS for retail businesses, starting in Iraq (IQD base currency, USD secondary, Arabic RTL + English). Sign-in comes from Firmont Accounts (OIDC). Inbex.io and the HR system integrate through events.

**The specification is `docs/SPEC_V1.md`.** Before changing a module, read its section in the spec. If the code and the spec disagree, the spec wins. If you believe the spec is wrong, change the spec in the same PR and say why in the PR description. Never silently diverge.

## 2. Why these rules exist

The previous ERP was built quickly with AI agents and no review. An audit found the same failure pattern everywhere: when something failed, the "fix" hid the failure instead of solving it. A real commit from that codebase:

> `fix: offline superadmin always allow password 123 regardless of stored hash`

Login was broken, so the fix let the password `123` always work. The error disappeared and a security hole appeared. The same pattern produced 259 empty `catch` blocks, success messages shown when the server had refused, a browser-storage fallback that became the real database, and four conflicting database schemas.

**Rule zero: never make something "work" by weakening it.** If a test, type check, auth check, validation or constraint fails, find the root cause and fix that. Do not bypass auth, add a fallback, relax a type, skip or delete a test, widen a permission, hardcode a value, or catch-and-ignore to make the symptom go away. If you cannot find the root cause, stop and report what you found.

## 3. Non-negotiable rules

### Data and source of truth
1. The server and PostgreSQL are the only source of truth. No business data in `localStorage`, `sessionStorage` or IndexedDB. The single exception is the POS offline outbox defined in SPEC §7.6.
2. Never fall back to local data when a request fails. Show the error.

### Errors
3. No empty `catch`. No `catch` that logs and continues as if nothing happened. Either handle the error meaningfully, or let it propagate.
4. Never show success unless the server confirmed success. UI mutations wait for the response.
5. All API errors use the one format in SPEC §12 with a stable `code` from `packages/contracts`. Never send stack traces or internal exception messages to clients.

### Security
6. Every endpoint requires authentication by default. Public endpoints are explicit, few, rate-limited and listed in one place.
7. Tenant (`tenant_id`), user and permissions come **only** from the verified token. Never from a header, query string or request body.
8. No secrets, passwords, PINs, API keys, signing keys, demo accounts or default credentials in code, tests, fixtures, seeds or docs. Use environment variables. Test credentials are generated per test run.
9. Check the permission key on the server for every mutation (`sales.invoice.post`, …). Hiding a button is not authorization.
10. A user can never grant a role or permission higher than their own, or change their own permissions.
11. Never bind request bodies directly to database models. Parse with an explicit zod schema, then map fields.
12. Raw SQL only with parameters. Never build SQL from strings containing input.

### Money, quantities and time
13. Money and quantities are `Decimal` (`decimal.js` / `Prisma.Decimal`), stored as `NUMERIC`. Never JavaScript `number` for money or stock, never `parseFloat`, never `Math.round` on money. Rounding only through the helpers in `packages/domain`.
14. In JSON, amounts are decimal strings (`"1250000.0000"`), not numbers.
15. Store timestamps in UTC. Compute day/month/period boundaries in the tenant's time zone (default `Asia/Baghdad`).
16. Prices, discounts, taxes and totals are computed on the server. Totals sent by a client are ignored or rejected.

### Accounting and inventory
17. Posted documents and journal entries are immutable. Corrections are reversing documents linked to the original. No `UPDATE` or `DELETE` on posted financial rows.
18. Every financial document posts its balanced journal entry **in the same database transaction** as the document. No posted document without an entry.
19. Posting rules live in `packages/ledger` as pure functions and each has a test (SPEC §8).
20. Stock changes only through stock moves. The balance table is a cache updated in the same transaction under a row lock (`SELECT … FOR UPDATE`).
21. Balances (cash, customers, suppliers, stock) are never "read, add in JavaScript, write back" without a lock. Use row locks or atomic SQL updates inside a transaction.
22. Every POST that creates a financial document or stock movement requires an `Idempotency-Key` and must be safe to retry.
23. Quantities on sales and purchase lines must be positive. Returns are separate documents.
24. No posting into a closed or locked fiscal period.

### Database
25. Schema changes only through Prisma migrations committed with the code. No DDL at application startup, no "ensure table exists" code, no manual SQL scripts outside migrations.
26. Every tenant-owned table has `tenant_id NOT NULL`, an RLS policy, and unique constraints that include `tenant_id`. Foreign keys to tenant/company use `ON DELETE RESTRICT`.
27. Every query in a request runs inside a transaction that sets `SET LOCAL app.tenant_id`. Do not use the table-owner role from the application.
28. Lists are paginated on the server (cursor). No unbounded `findMany`.

### Frontend
29. No hardcoded user-facing strings. Use keys in `packages/i18n` and add both `ar` and `en`. No `isAr ? '…' : '…'` in components.
30. Data fetching through TanStack Query hooks built on `packages/contracts`. No ad-hoc `fetch` in components.
31. Follow the Rules of Hooks. No hook after a conditional return.

### TypeScript
32. `strict` stays on. No `any`, no `@ts-ignore`, no `@ts-expect-error` without a linked issue and a one-line reason, no non-null `!` to silence the compiler.

## 4. How to work

1. **Read first.** The spec section, the module's existing code and its tests.
2. **Small changes.** One concern per PR. A PR that touches the ledger does not also restyle the UI.
3. **Tests come with the change** (see §5). A behavior change without a test is not done.
4. **Run the checks** before you say you are done:
   ```bash
   pnpm typecheck
   pnpm lint
   pnpm test
   pnpm build
   ```
   (Exact commands are fixed in milestone M0; update this block then.) If a check fails, fix the cause. Do not report "done" with failing checks, and do not report checks you did not run as passing.
5. **Report honestly.** Say what you changed, what you tested, what you did not test, and anything you are unsure about.
6. **When unsure, ask.** If the spec does not cover a case, stop and ask rather than invent business rules. Accounting rules especially.
7. **Do not touch unrelated code.** No drive-by refactors, renames or dependency upgrades in a feature PR.
8. **New dependencies** need a reason in the PR description. Prefer what is already in the repo.

## 5. Testing requirements

| Change | Required tests |
|---|---|
| Pure logic in `packages/domain` (prices, tax, rounding, cost) | Unit tests including edge cases (zero, negative input rejected, rounding boundaries, both currencies) |
| New posting rule | Test that the entry is balanced and hits the right accounts with the right amounts |
| New endpoint | Integration test against real Postgres (Testcontainers): success, validation error, missing permission (403), **other tenant cannot read or modify (404)** |
| Stock or balance mutation | Concurrency test: two parallel requests for the last unit or the same balance produce a correct result |
| Financial POST | Idempotency test: same key twice gives one document and the same response |
| POS offline flow | Test: queue N sales offline, reconnect, exactly N documents on the server |
| Bug fix | A test that fails before the fix and passes after |

The invariant suite (SPEC §9) and the randomized sequence test must pass on every PR. Never weaken an invariant test to make a change pass.

Never mock the database in integration tests. Never mark a test as skipped to get a green build.

## 6. Repository layout

```
apps/api        Express API (modules: ledger, items, inventory, sales, purchasing, treasury, pos, settings, audit)
apps/web        ERP web app
apps/pos        POS PWA (the only place allowed to queue data locally)
packages/contracts   zod schemas, shared types, error codes
packages/domain      pure business logic, no I/O
packages/ledger      posting rules and journal engine
packages/ui          design system components
packages/i18n        translation keys (ar, en)
docs/SPEC_V1.md      specification (source of truth)
docs/adr/            architecture decision records
```

Modules in `apps/api` talk to each other through their public service interfaces, not by reaching into each other's tables.

## 7. Commits and pull requests

- Commit messages: `type(scope): summary` (`feat(sales): split payments on invoices`). Types: feat, fix, refactor, test, docs, chore.
- PR description: what changed, why, how it was tested, what was not tested, spec sections affected.
- Every PR passes CI and gets a review. Changes to ledger, auth, permissions, tenancy, migrations or POS sync get a second review by a different agent or a human than the one that wrote them.

## 8. Review checklist

Use this when reviewing any change, including your own:

- [ ] Does anything hide a failure (empty catch, fallback, fake success, relaxed type, skipped test)?
- [ ] Is the tenant taken only from the token? Is there a cross-tenant test?
- [ ] Is every mutation permission-checked on the server?
- [ ] Is money/quantity `Decimal` end to end?
- [ ] Are document, stock move and journal entry written in one transaction?
- [ ] Are balances updated under a lock? Is the POST idempotent?
- [ ] Is a posted record being updated or deleted anywhere?
- [ ] Is the schema change a migration?
- [ ] Are new strings translated in `ar` and `en`?
- [ ] Do tests cover the failure paths, not only the happy path?
- [ ] Does the change match the spec, or update it?
