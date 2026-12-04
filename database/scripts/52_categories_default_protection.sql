-- 52_categories_default_protection.sql
-- Adds is_default protection column to categories and guarantees every tenant owns
-- one protected default "عام" category without duplicating or erasing existing data.

ALTER TABLE IF EXISTS categories
    ADD COLUMN IF NOT EXISTS is_default BOOLEAN NOT NULL DEFAULT FALSE;

CREATE UNIQUE INDEX IF NOT EXISTS ux_categories_tenant_default
    ON categories (tenant_id)
    WHERE is_default = TRUE;

DO $$
DECLARE
    t_rec RECORD;
    existing_default_id UUID;
    candidate_id UUID;
    resolved_code VARCHAR(50);
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'categories')
       OR NOT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'tenants') THEN
        RETURN;
    END IF;

    FOR t_rec IN SELECT id FROM tenants LOOP
        SELECT id INTO existing_default_id
        FROM categories
        WHERE tenant_id = t_rec.id AND is_default = TRUE
        LIMIT 1;

        IF existing_default_id IS NOT NULL THEN
            CONTINUE;
        END IF;

        SELECT id INTO candidate_id
        FROM categories
        WHERE tenant_id = t_rec.id
          AND (
              TRIM(name) IN ('عام', 'General', 'general')
              OR UPPER(TRIM(code)) IN ('DEFAULT-GENERAL', 'GENERAL', 'CAT-DEFAULT')
          )
        ORDER BY CASE WHEN TRIM(name) = 'عام' THEN 0 WHEN TRIM(name) ILIKE 'general' THEN 1 ELSE 2 END, created_at ASC
        LIMIT 1;

        IF candidate_id IS NOT NULL THEN
            UPDATE categories
            SET is_default = TRUE,
                updated_at = NOW()
            WHERE id = candidate_id;
        ELSE
            resolved_code := 'DEFAULT-GENERAL';
            IF EXISTS (SELECT 1 FROM categories WHERE tenant_id = t_rec.id AND UPPER(code) = resolved_code) THEN
                resolved_code := 'DEF-' || UPPER(SUBSTRING(REPLACE(gen_random_uuid()::TEXT, '-', '') FROM 1 FOR 8));
            END IF;

            INSERT INTO categories (id, tenant_id, code, name, description, is_default, created_at, updated_at)
            VALUES (
                gen_random_uuid(),
                t_rec.id,
                resolved_code,
                'عام',
                'التصنيف الافتراضي للنظام (محمي من الحذف)',
                TRUE,
                NOW(),
                NOW()
            );
        END IF;
    END LOOP;
END $$;
