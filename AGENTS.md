# AGENTS.md — ZiloX ERP (current codebase)

Rules for every AI coding agent (Antigravity, Gemini, Claude, Cursor, …) and every human working in **this** repository. Read this whole file before your first change in a session. These rules override your defaults and any request to "just make it work".

> `docs/rebuild/AGENTS.md` is for a *future* rebuild repository. It does not apply here. This file does.

Detailed, task-specific instructions live in `.agents/skills/<name>/SKILL.md`. Load the matching skill before you start (see §6).

---

## 1. Rule zero: never make something "work" by weakening it

This codebase was damaged by "fixes" that hid failures instead of solving them. A real commit from this repository's history:

> `07a4f2f fix: offline superadmin always allow password 123 regardless of stored hash`

Login was broken, so the "fix" made the password `123` always work. The error disappeared and a security hole appeared. The same habit produced 259 `catch` blocks that swallow errors, success messages shown after the server refused, `Math.Max(0, …)` that hides stock shortages, and a browser `localStorage` fallback that silently became the real database.

**If a build, test, check, validation, auth rule or constraint fails, find the root cause and fix that.** Do not bypass auth, add a fallback, relax a type, skip a test, widen a permission, hardcode a value, clamp a number, or catch-and-ignore to make a symptom disappear. If you cannot find the root cause, **stop and report what you found** — that is a successful outcome; a hidden failure is not.

## 2. What this system really is (not what the README says)

| Part | Reality |
|---|---|
| `backend/` | .NET 8 Web API, EF Core, PostgreSQL. **No MediatR.** In `Application/*/Commands`, only the installment handlers are used (created by hand in `InstallmentsController`); `LoginCommand`, `CreateSalesInvoiceCommand` and `DispatchStockCommand` are dead code. 21 of 36 controllers use `AppDbContext` directly. Optional Redis (`StackExchange.Redis`) used as a lock; when Redis is absent, locks are silently skipped. |
| `web-dashboard/` | **Vite + React 19 + Tailwind 3**. Not Next.js, no shadcn, no router library, no query library. `src/app/` is leftover Next.js code and is not used. |
| `web-dashboard/src/services/storageService.ts` | ~5,000 lines. For many screens this **is** the database: ~45 collections in `localStorage` under `zilox_tenant_{slug}_*`. "Sync" is mostly `fetch(...).catch(() => {})`. |
| `database/` | Numbered SQL scripts in `database/scripts/`, embedded into the API and applied once per database by `backend/Data/SchemaScriptRunner.cs` (journal table `schema_scripts_applied`; any failure stops startup). **No EF migrations.** Three SQL init files disagree with each other and with the EF model. |
| `mobile-app/` | Flutter prototype (~3.5k lines, Windows desktop POS). Uses `flutter_riverpod` and `dio` (`provider` and `http` are declared but unused). Checkout is **simulated** (waits 600 ms and returns success), the product list falls back to hardcoded demo products, and it calls `/api/v1/...` routes the server doesn't have. `flutter pub get` currently fails (`intl` version conflict). |
| `desktop-host/` | WPF + WebView2 shell around the dashboard. Exposes `posPrinterBridge` to JavaScript for ESC/POS printing and the cash drawer. RSA licensing. |
| `desktop-electron/` | 47-line prototype that loads an old build over `file://`. |
| Tests / CI | `backend.Tests` (unit tests, no database) and `backend.IntegrationTests` (the real API against a fresh PostgreSQL database). GitHub Actions CI runs both, plus the build, lint and guardrail checks in §5. No tests for the dashboard, Flutter or the WPF host. |

The full audit with file locations is in `docs/SYSTEM_AUDIT_AND_ROADMAP.md`. Findings are referred to by ID (S1–S7 security, B1–B8 business logic). **Read the relevant rows before touching an area.** Do not "rediscover" them, and do not build on top of them as if they were correct behavior.

## 3. Non-negotiable rules

### Honesty
1. Never claim something works unless you ran it and saw it work. Say exactly what you ran and what you saw. "Should work" is not a status.
2. Never report a check as passing that you did not run. If you could not run something, say so and why.
3. If the task is bigger than it looked, or you find a related bug, report it. Do not silently expand or shrink the scope.

### Errors and failures
4. No empty `catch`, no `catch` that only logs and continues as if nothing happened, no `.catch(() => {})`, no `catch (_) {}` in Dart. Either handle the error meaningfully (show it, retry with a limit, translate it to an error code) or let it propagate.
5. Never show success unless the server confirmed it. UI mutations wait for the response and show the real error on failure.
6. Never add a new fallback that substitutes fake, default, local or demo data when a request fails. Show the error or an empty state.
7. Never clamp to hide a bad state (`Math.Max(0, …)`, `?? 0` on money, `|| 1` on quantities). Reject the bad input instead.

### Security
8. Tenant, user, role and permissions come **only** from the verified JWT. Never from `X-Tenant-Id`, `X-Tenant-Slug`, `X-Platform-SuperAdmin`, a query string or a request body. (Today `TenantProvider` reads those headers — that is audit finding S2, a bug, not a pattern to copy.)
9. Every new or modified controller action is `[Authorize]` plus `[HasPermission(Permissions.X.Y)]` for mutations, unless it is deliberately public — and a public endpoint must be named as such in your report.
10. No secrets, passwords, PINs, API keys, signing keys, demo accounts or default credentials in code, seeds, scripts, tests or docs. Use environment variables. Never add a "temporary" bypass.
11. Never bind request bodies directly to EF entities. Use a DTO and map fields explicitly (mass assignment is an open finding).
12. Raw SQL only with parameters. Never build SQL from strings that contain input.

### Money, quantities, time
13. Money is `decimal` in C#, `NUMERIC` in PostgreSQL, `Decimal` (package `decimal`) in Dart. In TypeScript, never do money arithmetic with float tricks; use the helpers in `web-dashboard/src/lib/currencyUtils.ts`, and prefer computing totals on the server.
14. Never guess the currency from the size of an amount. Currency is an explicit field.
15. Prices, discounts, taxes and totals are computed on the server. Totals sent by a client are recomputed or rejected.
16. Store timestamps in UTC. Day and month boundaries for reports are in the tenant's time zone (Iraq: `Asia/Baghdad`, UTC+3).

### Data integrity
17. Quantities on sales, purchases and stock moves must be strictly positive. Returns and reversals are separate documents.
18. Never "read a balance, add in C#, write it back" without a lock. Use `SELECT … FOR UPDATE` or an atomic `UPDATE … SET x = x + @delta` inside the same transaction.
19. A document, its stock movements and its money movements are written in **one** database transaction.
20. Do not add new business data to `localStorage`. Do not add new code paths that write locally first and "sync later".

### Design
- The ERP and Inbex are one product family with one visual identity. Inbex is the reference. All UI follows the `design-system` skill: brand tokens only (no hardcoded hex), the Thmanyah Sans typeface, the shared components, Hugeicons, and the shared motion language, in both light and dark themes and in both RTL and LTR.

### Scope
21. Do not touch unrelated code. No drive-by refactors, renames, reformatting or dependency upgrades inside a feature or fix.
22. Do not add new dependencies without saying why in your report.
23. Changes to authentication, permissions, tenancy, the database schema, money flows, stock flows or POS checkout need explicit confirmation of the plan **before** you edit.

## 4. How to work (every task)

1. **Understand** — read the task, the relevant skill, the relevant audit rows, and the code you will change *and its callers*. Find how the current behavior actually works before deciding anything.
2. **Plan** — state in a few lines what you will change, in which files, and how you will verify it. For the sensitive areas in rule 23, wait for confirmation.
3. **Change** — the smallest change that fixes the cause. Complete code: no `TODO`, no `// ... rest`, no placeholder functions, no commented-out alternatives.
4. **Verify** — run the checks in §5 and reproduce the behavior end to end (see the `verification` skill).
5. **Report** — use the template in the `engineering-workflow` skill: what changed, why, how you verified it, what you did not verify, what you found but did not fix.

## 5. Checks and current baselines

The codebase does not pass all checks today. **Your change must not make any number worse**, and must not add a new error in a file you touched.

**CI enforces this on every pull request** (`.github/workflows/ci.yml`):
- **Backend:** must build, with warnings no higher than the baseline.
- **Backend tests:** unit tests and PostgreSQL integration tests must pass.
- **Dashboard:** must build, with lint errors and warnings no higher than the baseline.
- **Guardrails:** `scripts/ci/forbidden-patterns.mjs` rejects added lines that hide failures, suppress checks, compare passwords or PINs with fixed values, send identity headers, or contain secrets. It also flags hex colors, `isAr` text ternaries, `any`, `localStorage` writes, `[AllowAnonymous]` and `Random` document numbers for review.

The baselines live in `scripts/ci/baselines.json`. When your change lowers a number, lower the baseline in the same PR. Never raise a baseline to make CI pass. Run the checks locally before pushing:
- `bash scripts/ci/backend-build.sh`
- `node scripts/ci/lint-baseline.mjs` (after `npm --prefix web-dashboard ci`)
- `node scripts/ci/forbidden-patterns.mjs origin/main HEAD`
- `dotnet test backend.Tests/ERP.Warehouse.Tests.csproj`
- `ERP_TEST_POSTGRES="Host=localhost;Username=postgres" dotnet test backend.IntegrationTests/ERP.Warehouse.IntegrationTests.csproj` (needs a PostgreSQL role that can create databases; each run creates its own database and drops it afterwards)

Flutter and the WPF host are not covered by CI yet.

| Part | Command (from repo root) | Baseline (2026-12-05) |
|---|---|---|
| Backend | `dotnet build backend/ERP.Warehouse.Api.csproj` | 0 errors, 4 warnings |
| Dashboard types + build | `npm --prefix web-dashboard run build` | passes (TypeScript `strict` is off) |
| Dashboard lint | `npm --prefix web-dashboard run lint` | **47 errors** (all `rules-of-hooks`), 614 warnings |
| Flutter | `cd mobile-app && flutter pub get && flutter analyze` | `pub get` fails: `intl ^0.19.0` conflicts with the SDK's `flutter_localizations` |

Run locally: backend on port 5000 (`ASPNETCORE_ENVIRONMENT=Development dotnet run --project backend/ERP.Warehouse.Api.csproj` with `PORT=5000`), dashboard on 5174 (`npm --prefix web-dashboard run dev`, proxies `/api` to 5000). PostgreSQL connection comes from `DATABASE_URL` or `ConnectionStrings:DefaultConnection`.

## 6. Skills — load the one that matches your task

| Skill | Load when |
|---|---|
| `engineering-workflow` | Always, at the start of any task that changes code |
| `root-cause-debugging` | Anything is broken, failing, wrong or flaky |
| `verification` | Before you say "done"; when adding tests |
| `code-review` | Reviewing a diff (yours or another agent's) |
| `backend-dotnet` | Any change in `backend/` |
| `database-schema` | Tables, columns, constraints, indexes, SQL scripts, startup DDL |
| `tenancy-auth-security` | Login, tokens, tenants, roles, permissions, public endpoints, secrets |
| `sales-pos-flow` | Sales invoices, POS checkout, discounts, returns, quotations, installments, shifts |
| `inventory-warehouse` | Stock, warehouses, shelves, transfers, counts, dispatch, serials, costing |
| `finance-treasury` | Cash boxes, vouchers, expenses, customer/supplier balances, partners, profit |
| `web-dashboard` | Any change in `web-dashboard/` |
| `design-system` | Any visual/UI work: colors, fonts, icons, components, layout, dark mode, motion. The ERP shares one identity with Inbex. |
| `i18n-errors` | User-facing text, translations, error codes, RTL/bidi |
| `flutter-app` | Any change in `mobile-app/` |
| `desktop-hardware` | `desktop-host/`, `desktop-electron/`, printers, cash drawer, scanners, labels |
| `ai-features` | Gemini OCR, copilot, any LLM call |

## 7. When to stop and ask

Stop and ask instead of guessing when:
- the task would change an accounting or stock rule that the code does not clearly define (costing method, rounding, tax, credit, returns);
- the fix needs a schema change, a new dependency, or touches the rule-23 areas and the plan was not confirmed;
- you find that the requested behavior conflicts with these rules;
- you would need to delete or rewrite data;
- two parts of the code disagree about how something should work and you cannot tell which is intended.
