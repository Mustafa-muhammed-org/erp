---
name: database-schema
description: Use for any change to tables, columns, constraints, indexes, SQL scripts in database/, EF entity mappings in backend/Models or AppDbContext, or the schema runner in backend/Data/SchemaScriptRunner.cs. Explains how the schema is really applied today (no EF migrations; numbered scripts plus startup DDL), the only accepted way to make a schema change until migrations are adopted, and the column/constraint standards.
---

# Database schema (PostgreSQL)

## Ground truth — how the schema is applied today

There are **no EF Core migrations**. The schema comes from these sources, which still disagree in places:

1. `database/scripts/NN_…sql` — numbered scripts, plus `database/render_full_init.sql` (`database/init_schema.sql` is not used at startup).
2. The EF model: `[Table]`/`[Column]` attributes in `backend/Models/*.cs` and fluent config in `backend/Data/AppDbContext.cs`.

At startup `backend/Data/SchemaScriptRunner.cs` applies them. `Program.cs` contains no DDL.
- The SQL files are **embedded into the API assembly at build time** (`backend/ERP.Warehouse.Api.csproj`). The build fails if `database/` is not next to `backend/`.
- **Empty database** (no `warehouses` table): `BaselineScripts` (scripts 01–12, then `render_full_init.sql`) run in **one** transaction.
- Then every script in `SchemaScriptRunner.OrderedScripts` that is not yet in the `schema_scripts_applied` journal runs **once**, in its own transaction together with its journal row (name, SHA-256 checksum, time, duration).
- **Any failure stops the API from starting**: a script error, a script that is not embedded, a database that cannot be reached, or an applied script whose checksum changed.
- Concurrent instances are serialized with `pg_advisory_xact_lock`.
- Not applied on purpose: `17` (deletes expense categories; schema part in `67`), `23` (covered by `62`), `51` (moved stock without movements; schema part in `58`).

Consequences you must keep in mind:
- A new numbered script runs on a database only if it is appended to `OrderedScripts`.
- An applied script must never be edited: the checksum check refuses to start. Fix forward with a new script.
- A script runs once per database, so a data backfill in a script does not repair rows created later. Code that creates rows must create them complete.
- EF quantities are `int` (`warehouse_stock.quantity`) while SQL uses `NUMERIC(18,4)` in places. Changing that is a cross-cutting decision, not a drive-by.

## The accepted way to change the schema (until migrations are adopted)

Adopting EF Core migrations (audit roadmap, Phase 1) is an **owner decision**. Do not introduce migrations on your own. Until then, every schema change follows this procedure and needs the plan confirmed first:

1. **Plan** the change: table, columns, types, nullability, defaults, constraints, indexes, and how existing rows get a valid value.
2. **Create one new numbered script**: `database/scripts/NN_short_description.sql` where `NN` is the next number. Never edit an old numbered script: it may already be applied, and the API will refuse to start.
3. **Make it idempotent and additive** (a database may already have the object from before the journal existed):
   ```sql
   ALTER TABLE IF EXISTS sales_invoices ADD COLUMN IF NOT EXISTS currency_code varchar(3);
   CREATE INDEX IF NOT EXISTS ix_sales_invoices_tenant_date ON sales_invoices (tenant_id, created_at);
   DO $$ BEGIN
     IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'uq_warehouses_tenant_code') THEN
       ALTER TABLE warehouses ADD CONSTRAINT uq_warehouses_tenant_code UNIQUE (tenant_id, code);
     END IF;
   END $$;
   ```
   No `DROP TABLE`, `DROP COLUMN`, `DELETE`, `TRUNCATE`, or data-rewriting `UPDATE`. If data must be transformed or removed, stop and ask: that is a one-off, reviewed operation. The script must also run inside a transaction (no `CREATE INDEX CONCURRENTLY`, no `VACUUM`).
4. **Register it**: append its file name at the **end** of `SchemaScriptRunner.OrderedScripts`. Do not add SQL to `Program.cs`.
5. **Update the EF model** in the same change: entity property with `[Column("snake_case")]`, `decimal` for money/quantity, fluent config in `AppDbContext` if needed.
6. **Verify on both paths**:
   - Existing database: restart the API. The log must say `Applied schema script NN_… in … ms`, and the next restart must apply 0 scripts. Check with `\d table_name` in `psql`.
   - Fresh database: create an empty database, point `DATABASE_URL` at it, start the API, and confirm it starts and the app works.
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

- Any SQL inside `Program.cs`, or schema code outside `SchemaScriptRunner`.
- Editing a numbered script that is listed in `OrderedScripts`.
- "Fixing" a missing column by catching the exception, or making a failing startup script non-fatal.
- Scripts that delete or reset data at startup.
- Editing an old numbered script to change its behavior.
- Introducing EF migrations, another ORM, or a new database without an approved decision.
