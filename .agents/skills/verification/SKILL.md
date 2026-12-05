---
name: verification
description: Use before claiming any task is done, and when adding or running tests. Gives the exact build/lint/analyze commands per app with today's baselines, how to run the stack locally, how to reproduce behavior end to end with curl and the browser, which failure paths must be checked, and how to introduce automated tests in a codebase that has none.
---

# Verification

**No completion claim without fresh evidence.** "Done" means you ran it and saw it. If you did not run it, write "not verified" and why.

## 1. Static checks — run for every part you touched

Run from the repository root. Compare with the baseline. Your change must not raise any number, and must not add any error or warning in a file you touched.

| Part | Command | Baseline (2026-12-05) |
|---|---|---|
| Backend | `dotnet build backend/ERP.Warehouse.Api.csproj` | 0 errors, 4 warnings |
| Dashboard build (tsc + vite) | `npm --prefix web-dashboard run build` | passes |
| Dashboard lint | `npm --prefix web-dashboard run lint` | 47 errors (`rules-of-hooks`), 614 warnings |
| Flutter | `cd mobile-app && flutter pub get && flutter analyze` | `pub get` fails (intl conflict) — fix that first if your task is in `mobile-app/` |
| WPF host | `dotnet build desktop-host/DesktopHost.csproj` (Windows only) | not measured on macOS |

To check lint only for files you touched: `cd web-dashboard && npx oxlint src/path/File1.tsx src/path/File2.ts`.

Report the numbers, e.g. "lint: 47 errors / 614 warnings before, 47 / 611 after".

These are the checks CI runs on every pull request (`.github/workflows/ci.yml`). Run the same scripts locally before pushing:

```bash
bash scripts/ci/backend-build.sh                          # build + warnings vs baseline
node scripts/ci/lint-baseline.mjs                         # dashboard lint vs baseline
node scripts/ci/forbidden-patterns.mjs origin/main HEAD   # forbidden patterns in your added lines
```

Baselines are in `scripts/ci/baselines.json`. If a check fails, fix the code. Never raise a baseline, weaken a rule in `forbidden-patterns.mjs`, or add a suppression to get green. If your change lowers a number, lower the baseline in the same PR.

## 2. Run the stack locally

```bash
# PostgreSQL must be running; connection from DATABASE_URL or appsettings ConnectionStrings:DefaultConnection
cd backend && PORT=5000 ASPNETCORE_ENVIRONMENT=Development dotnet run --project ERP.Warehouse.Api.csproj
```
```bash
npm --prefix web-dashboard run dev   # http://localhost:5174, proxies /api → :5000
```

Startup applies the schema scripts through `Data/SchemaScriptRunner.cs`. The log lists each script applied and ends with `Schema scripts: N applied now`. A script failure stops the API with a `crit` log naming the script.

## 3. End-to-end reproduction

Static checks prove it compiles, not that it works. For every behavior you changed:

### API changes — use curl with a real token
```bash
TOKEN=$(curl -s localhost:5000/api/v1/auth/login -H 'Content-Type: application/json' \
  -d '{"identifier":"<user>@<slug>","password":"<password>"}' | jq -r .token)

curl -s -X POST localhost:5000/api/<route> -H "Authorization: Bearer $TOKEN" \
  -H 'Content-Type: application/json' -d '{...}' | jq
```
Use a test tenant you created for this purpose; never use real customer data, and never put credentials in a committed file.

Then verify the **effect in the database**, not just the response:
```bash
psql "$DATABASE_URL" -c "select ... where tenant_id = '<id>' ..."
```
For money and stock changes, check every table that should change (document, lines, stock, movement, cash box, customer/supplier balance) and that nothing else changed.

### UI changes — use the browser
1. Do the action as the user would.
2. Network tab: the request is sent, the status is 2xx, the body is what you expect.
3. Reload the page: the change is still there (proves it was saved on the server, not only in state or `localStorage`).
4. Log in as a second tenant: the data is **not** visible.

## 4. Failure paths you must check

Pick every one that applies to your change:

| Change | Check |
|---|---|
| Any endpoint | No token → 401. Wrong role → 403 with `errorCode`. |
| Tenant data | Token of tenant B cannot read or change tenant A's record (expect 404). |
| Validation | Zero, negative, missing and oversized values are rejected with a specific `errorCode`. |
| Stock / balance | Two concurrent requests for the last unit / same balance produce a correct result (run two `curl` in parallel with `&`). |
| Create document | Sending the same request twice does not create two documents when an idempotency key is used. |
| UI mutation | Stop the backend, retry the action: the UI shows an error and does **not** show success or write locally. |
| Translations | Switch language: no raw keys, no mixed languages. |

## 5. Automated tests

The repository has **no test projects**. Do not pretend otherwise and do not add a token "test" to tick a box.

When a task asks for tests, or the owner approves adding them, use:
- **Backend:** a new `backend.Tests/` xUnit project referencing the API project. Use **Testcontainers for PostgreSQL** for anything touching EF or SQL — never the EF in-memory provider (it ignores transactions, constraints and the real SQL). Name tests `Method_Scenario_Expected`.
- **Dashboard:** Vitest for pure functions in `src/lib` and `src/services` (pricing, currency, formatting).
- **Flutter:** `flutter test` for models and pricing logic once `pub get` works.

Rules for tests:
- A bug fix gets a test that fails before the fix and passes after, when a test project exists.
- Test failure paths, not only the happy path.
- Never weaken, skip or delete a test to get green. Never mock the database in an integration test.
- Generate test credentials inside the test; never commit real or reusable ones.

## 6. What a verification section looks like

```
## Verification
- dotnet build: 0 errors, 4 warnings (baseline 0/4)
- lint: 47 errors / 609 warnings (baseline 47/614); touched files clean
- POST /api/warehouses/{id}/shelves as admin@acme → 201; row in warehouse_shelves with tenant_id = acme
- Same call with token of tenant beta → 404
- quantity = -1 → 400 ERR_INVALID_QUANTITY
- Backend stopped → UI shows "تعذّر الاتصال بالخادم", no success toast, nothing written to localStorage
## Not verified
- WPF printing (requires Windows)
```
