---
name: backend-dotnet
description: Use for any change in backend/ (ASP.NET Core 8 + EF Core + PostgreSQL). Describes how the API is really structured (no MediatR, controllers often use AppDbContext directly, global tenant query filter, digit-normalizing filter, optional Redis), the conventions new code must follow (thin controller → service, ApiResponse + ERR_ codes, [Authorize] + [HasPermission], DTOs, single transaction, row locks), and the traps to avoid.
---

# Backend (.NET 8 / EF Core / PostgreSQL)

## Ground truth — how it works today

- Single project: `backend/ERP.Warehouse.Api.csproj`, namespace `ERP.Warehouse.Api`.
- `Program.cs` (~760 lines) wires DI, JWT, CORS, Swagger, static files **and** runs SQL scripts plus inline DDL against the database at every startup (see `database-schema`).
- `Controllers/` — 36 controllers. Routes are mixed: `api/[controller]`, `api/v1/...`. 21 controllers inject `AppDbContext` directly and contain business logic.
- `Services/` — service classes with interfaces (`IInventoryService`, `IDiscountEngineService`, …) registered as scoped in `Program.cs`. `DiscountEngineService` holds the POS/sales flow.
- `Models/` — EF entities (`Entities.cs`) and DTOs. MediatR is **not installed**. `Application/Sales/Commands/CreateInstallmentContractCommand.cs` and `PayInstallmentCommand.cs` are used: `InstallmentsController` instantiates their handlers by hand. `LoginCommand`, `CreateSalesInvoiceCommand`, `DispatchStockCommand` and `Domain/Entities/*` are dead code. Do not add new "command handlers", and do not introduce MediatR.
- Tenancy: entities implement `ITenantEntity`. `AppDbContext` applies a global query filter (`DbContextExtensions.ApplyTenantFilter`) and stamps `TenantId` on insert in `SaveChangesAsync`. The tenant comes from `ITenantProvider` (see `tenancy-auth-security` — it currently also trusts headers, finding S2).
- `NormalizeDigitsActionFilter` + `DigitNormalizer` convert Arabic-Indic digits to Latin in incoming DTOs and on save (passwords excluded).
- Authorization: `[Authorize]`, `[HasPermission(Permissions.Area.Action)]` (`Authorization/PermissionFilter.cs`), `[RequiresPlanFeature]` for plan gating. Permission keys live in `Domain/Constants/Permissions.cs` (`"pos.terminal.access"`, `"sales.invoices.create"`, …). `SuperAdmin` and `PlatformSuperAdmin` bypass permission checks.
- Errors: two shapes coexist. `Models/ApiResponse.cs` (`success, data, errorCode, domain, metadata, timestamp`) and ad-hoc `new { success = false, errorCode = "ERR_…", message = "…" }`. 39 places still return `ex.Message`. There is no global exception handler.
- Audit: `IAuditLogService.QueueLog(...)` (saved with the next `SaveChangesAsync`, so inside your transaction) and `LogAndSaveAsync(...)`.
- Redis: optional `IConnectionMultiplexer`. `DiscountEngineService` takes a Redis lock if Redis exists and **silently skips it** if not. Do not rely on Redis for correctness.

**Model to copy:** `Controllers/ExpensesController.cs` + `Services/ExpenseService.cs` (class-level `[Authorize]`, per-action `[HasPermission]`, logic in the service, `ApiResponse<T>` results).

## Rules for new and changed code

### Controllers
1. Class-level `[Authorize]` and `[ApiController]`. Every mutating action has `[HasPermission(...)]` with the most specific key. Read actions on sensitive data (cost, profit, treasury, audit) also need a permission.
2. Controllers are thin: validate the request shape, call one service method, map the result to an HTTP status. No EF queries, no business rules, no transactions in new controller code.
3. Accept a request DTO (`record CreateXRequest(...)`), never an EF entity. Map fields explicitly in the service. Never accept `TenantId`, `CreatedBy`, totals, costs or status from the client.
4. Route new endpoints under the existing prefix of that controller. Do not create a second endpoint that does the same thing under another route.

### Results and errors
5. Return `ApiResponse<T>.Ok(data)` or `ApiResponse<T>.Fail("ERR_SPECIFIC_CODE", "DOMAIN")` with the right status: 400 validation, 401 unauthenticated, 403 forbidden, 404 not found **or other tenant**, 409 conflict/concurrency/duplicate, 422 business rule violated.
6. Error codes are `ERR_` + `UPPER_SNAKE_CASE`, specific (`ERR_INSUFFICIENT_STOCK`, not `ERR_FAILED`). Add every new code to the dashboard translations (see `i18n-errors`).
7. Never return `ex.Message`, stack traces or SQL errors to the client. Log the exception with `_logger.LogError(ex, "...context...")` and return a code.
8. Do not catch exceptions you cannot handle. A `catch` must either translate a known exception (e.g. `DbUpdateConcurrencyException` → 409, unique violation `23505` → 409 with a specific code) or rethrow.

### Data access
9. Anything that changes stock or money runs in **one** transaction: `await using var tx = await _context.Database.BeginTransactionAsync(ct);` … `await _context.SaveChangesAsync(ct); await tx.CommitAsync(ct);`. No partial commits, no `SaveChanges` per line with separate commits.
10. Lock what you will update, inside the transaction, before you read the value you decide on:
    ```csharp
    var stock = await _context.WarehouseStocks
        .FromSqlInterpolated($@"SELECT * FROM warehouse_stock
            WHERE tenant_id = {tenantId} AND warehouse_id = {warehouseId} AND product_id = {productId}
            FOR UPDATE")
        .SingleOrDefaultAsync(ct);
    ```
    Lock multiple rows in a stable order (sort ids) to avoid deadlocks. Or use an atomic update: `UPDATE cash_boxes SET current_balance = current_balance + {delta} WHERE id = {id} AND tenant_id = {tenantId}`. Check table and column names against `AppDbContext` / the SQL scripts before writing raw SQL.
11. `FromSqlInterpolated` / `ExecuteSqlInterpolated` only. Never `FromSqlRaw` with concatenated input.
12. `IgnoreQueryFilters()` only when unavoidable (login, platform admin) and always with an explicit `TenantId ==` condition in the same query.
13. Lists that grow (invoices, movements, products, audit logs, customers) are paginated on the server with a maximum page size. No new unbounded `ToListAsync()`.
14. Use `AsNoTracking()` for read-only queries. Pass `CancellationToken` through.
15. Document numbers must not use `Random`. Use a per-tenant sequence or a counter row updated under lock (existing `Random.Shared.Next(1000, 9999)` numbering is a known bug).

### Types
16. Money and quantities are `decimal`. Never `double`/`float`. Round only at the boundary with `Math.Round(x, 2, MidpointRounding.AwayFromZero)` (or the scale the column uses), never in the middle of a calculation.
17. Timestamps are `DateTime.UtcNow` / `DateTimeOffset.UtcNow`. Date-range reports convert the tenant's local day (`Asia/Baghdad`) to UTC bounds; `DateTo` is inclusive of the whole local day.
18. `Nullable` is enabled. Do not silence it with `!` — handle the null.

### Configuration
19. Secrets come from environment variables / configuration only (`DATABASE_URL`, `REDIS_URL`, `GEMINI_API_KEY`, JWT key). Never add a literal secret, connection string with a password, or default credential.
20. Do not add DDL, seeding, or data-fixing SQL to `Program.cs` startup. See `database-schema`.

## Procedure for a new endpoint

1. Find the existing controller/service for the area. Reuse it.
2. Add request/response DTOs in `Models/` (records). Validate: required fields, positive quantities, ranges, enum values.
3. Add the service method: load with tenant filter → lock → validate business rules → mutate → audit `QueueLog` → `SaveChangesAsync` → commit. Return `ApiResponse<T>`.
4. Add the controller action with `[HasPermission]`, map result → status.
5. If a new permission is needed, add it to `Permissions.cs` and say in the report which roles should get it (do not grant it yourself to roles without confirmation).
6. Add error codes to `web-dashboard/src/locales/{ar,en}/errors.json`.
7. Verify with curl: success, validation error, 401, 403, other tenant → 404, and the database effect (see `verification`).

## Known traps in this backend (read before touching the area)

| Area | Trap | Audit |
|---|---|---|
| Auth | `impersonate` endpoint anonymous; JWT key literal in `Program.cs`; seeded `superadmin`/`123`; in-memory demo accounts in `AuthController` | S1, S3, S5 |
| Tenancy | `TenantProvider` trusts `X-Tenant-Id`, `X-Tenant-Slug`, `X-Platform-SuperAdmin` | S2 |
| Controllers without `[Authorize]` | Treasury, Finance, Invoices, PosTerminal, PurchaseBills, Suppliers, Warehouses, WarehouseShelves, Installments, Employees, CompanySettings, SuperAdminTenants, … (some, like Inventory and Products, have no class-level `[Authorize]` but protect each action with `[HasPermission]`, which also rejects anonymous calls) | S4 |
| Users | create user without permission check, unrestricted role | S6 |
| Passwords | `PasswordHasher.Hash` is unsalted SHA-256 and `Verify` accepts plain text | 2.2 |
| Sales | discount without cap, negative qty, stock check without lock, random invoice numbers | B1–B3 |
| Returns / installments / shifts | no financial effect; balance never reduced; shift close adds cash twice | B4–B6 |
| Purchases | cost = last purchase price, FIFO layers written never consumed; cancel ignores payments | 2.5 |
| Startup | `17_remove_seeded_expense_categories.sql` deletes data at every boot | 2.5 |

Do not fix these as drive-bys. If your task touches one, follow the matching domain skill and report it.
