-- 60_rma_invoice_item_link.sql
-- A sales return now names the invoice line it returns, so the same product sold on two
-- lines at two prices is tracked per line (audit R7). Rows written before this script keep
-- invoice_item_id NULL and are matched to lines by product, in line order.
-- Additive and idempotent: adds a nullable column, a foreign key and an index. Changes no rows.

ALTER TABLE IF EXISTS rma_return_requests ADD COLUMN IF NOT EXISTS invoice_item_id UUID NULL;

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_rma_return_requests_invoice_item') THEN
        ALTER TABLE rma_return_requests ADD CONSTRAINT fk_rma_return_requests_invoice_item
            FOREIGN KEY (invoice_item_id) REFERENCES sales_invoice_items(id) ON DELETE RESTRICT;
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS ix_rma_return_requests_invoice_item ON rma_return_requests (invoice_item_id);
