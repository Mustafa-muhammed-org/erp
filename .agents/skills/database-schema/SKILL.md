---
name: database-schema
description: Use for any change to tables, columns, constraints, indexes, SQL scripts in database/, EF entity mappings in backend/Models or AppDbContext, or the schema code that runs at startup in backend/Program.cs. Explains how the schema is really applied today (no EF migrations; numbered scripts plus startup DDL), the only accepted way to make a schema change until migrations are adopted, and the column/constraint standards.
---

# Database schema (PostgreSQL)

## Ground truth — how the schema is applied today

There are **no EF Core migrations**. The schema comes from four sources that disagree with each other:

1. `database/scripts/01_…sql` → `24_entity_model_alignment.sql` — numbered scripts.
2. `database/render_full_init.sql` and `database/init_schema.sql` — consolidated init files.
3. Inline `CREATE TABLE IF NOT EXISTS` / `ALTER TABLE` blocks inside `backend/Program.cs`.
4. The EF model: `[Table]`/`[Column]` attributes in `backend/Models/*.cs` and fluent config in `backend/Data/AppDbContext.cs`.

What `Program.cs` does at **every** startup:
- **Fresh database** (no `warehouses` table): runs every `database/scripts/*.sql` in name order, then `render_full_init.sql`, retries failures once, logs a warning on final failure, then runs `24_entity_model_alignment.sql`.
- **Existing database**: runs `24_entity_model_alignment.sql`, a list of scripts through `RunScriptSafe(...)` (13–22, including `17_remove_seeded_expense_categories.sql`, which **deletes rows**), and several inline DDL blocks. Failures are logged as warnings and startup continues.

Consequences you must keep in mind:
- A script that fails only logs a warning. The API then starts on an incomplete schema and fails later with confusing errors. Always read the startup log after a schema change.
- A new numbered script is **not** run on existing databases unless it is registered in the existing-database path.
- Scripts run at every boot, so every script must be idempotent and must never delete or rewrite business data.
- EF quantities are `int` (`warehouse_stock.quantity`) while SQL uses `NUMERIC(18,4)` in places. Changing that is a cross-cutting decision, not a drive-by.

## The accepted way to change the schema (until migrations are adopted)

Adopting EF Core migrations (audit roadmap, Phase 1) is an **owner decision**. Do not introduce migrations on your own. Until then, every schema change follows this procedure and needs the plan confirmed first:

1. **Plan** the change: table, columns, types, nullability, defaults, constraints, indexes, and how existing rows get a valid value.
2. **Create one new numbered script**: `database/scripts/NN_short_description.sql` where `NN` is the next number. Never edit an old numbered script that may already have run in production.
3. **Make it idempotent and additive**:
   ```sql
   ALTER TABLE IF EXISTS sales_invoices ADD COLUMN IF NOT EXISTS currency_code varchar(3);
   CREATE INDEX IF NOT EXISTS ix_sales_invoices_tenant_date ON sales_invoices (tenant_id, created_at);
   DO $$ BEGIN
     IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'uq_warehouses_tenant_code') THEN
       ALTER TABLE warehouses ADD CONSTRAINT uq_warehouses_tenant_code UNIQUE (tenant_id, code);
     END IF;
   END $$;
   ```
   No `DROP TABLE`, `DROP COLUMN`, `DELETE`, `TRUNCATE`, or data-rewriting `UPDATE`. If data must be transformed or removed, stop and ask — that is a one-off, reviewed operation, not a boot script.
4. **Register it for existing databases**: add one `RunScriptSafe("NN_short_description.sql");` line in the existing-database block of `Program.cs`, after the scripts it depends on. Do not add inline SQL to `Program.cs`.
5. **Update the EF model** in the same change: entity property with `[Column("snake_case")]`, `decimal` for money/quantity, fluent config in `AppDbContext` if needed.
6. **Verify on both paths**:
   - Existing database: restart the API, read the log (no warning for your script), check with `\d table_name` in `psql`.
   - Fresh database: create an empty database, point `DATABASE_URL` at it, start the API, confirm your script ran and the app works.
7. Report the script name, what it does on existing data, and both verification results.

## Standards for every table and column

| Topic | Rule |
|---|---|
| Names | Plural `snake_case` tables (`stock_movements`), `snake_case` columns. Match the existing name if the table exists. |
| Primary key | `id uuid PRIMARY KEY` (application-generated `Guid`). |
| Tenant | Every tenant-owned table has `tenant_id uuid NOT NULL` and an index starting with `tenant_id`. The EF entity implements `ITenantEntity`. |
| Uniqueness | Unique constraints include `tenant_id` (`UNIQUE (tenant_id, code)`). Platform-wide uniques on business codes break the second tenant (known bug: `warehouses.code`, `sales_invoices.invoice_number`). |
| Money | `numeric(18,4)` for amounts and prices; never `real`/`double precision`/`money`. |
| Quantities | `numeric(18,4)` in new tables. Existing `int` quantity columns stay until an approved change converts them end to end. |
| Exchange rates | `numeric(20,8)`. |
| Time | `timestamptz`, stored in UTC. `created_at timestamptz NOT NULL DEFAULT now()`. |
| Foreign keys | Always declare them. `ON DELETE RESTRICT` for anything financial or stock-related. **Never add `ON DELETE CASCADE`** from tenants, companies, customers, suppliers, products or documents (deleting a tenant currently cascades through 38 keys and erases its financial history). |
| Checks | `CHECK (quantity > 0)` on document lines and movements; `CHECK (amount >= 0)` where negative makes no sense. |
| Enums | `varchar` + `CHECK (status IN (...))`, matching the C# enum/strings exactly. |
| Posted data | Posted financial and stock rows are never updated or deleted by application code; corrections are new reversing rows. |
| Soft delete | Only for master data (products, customers, suppliers). Never for documents or movements. |
| Indexes | Index every foreign key used in joins and every `(tenant_id, <filter column>)` used by list screens. |

## Row-level security

RLS policies exist in `08_strict_multi_tenant_isolation_rls.sql` but are **not effective**: the API connects as the table owner and never sets the tenant setting. Isolation today depends only on the EF global query filter. Turning RLS on properly (non-owner role, `SET LOCAL app.current_tenant_id` per transaction, `FORCE ROW LEVEL SECURITY`) is a planned security task; do not half-enable it, and do not write new code that assumes RLS protects you.

## Raw SQL

- Parameterized only (`FromSqlInterpolated`, `ExecuteSqlInterpolated`, `NpgsqlParameter`). Never concatenate input.
- Every raw query on a tenant table includes `tenant_id = @tenantId`, because raw SQL bypasses the EF filter.
- Check real column names in the entity's `[Column]` attributes before writing SQL.

## Forbidden

- New `CREATE TABLE IF NOT EXISTS` / `ALTER TABLE` inside `Program.cs`.
- "Fixing" a missing column by catching the exception.
- Scripts that delete or reset data at startup.
- Editing an old numbered script to change its behavior.
- Introducing EF migrations, another ORM, or a new database without an approved decision.
