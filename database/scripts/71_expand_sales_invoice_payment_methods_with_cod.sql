-- 71_expand_sales_invoice_payment_methods_with_cod.sql
-- Replaces 39_expand_sales_invoice_payment_methods.sql in SchemaScriptRunner.OrderedScripts.
-- Script 39 recreated sales_invoices_payment_method_check without 'COD', which fails with
-- SqlState 23514 when running against an existing database that already contains 'COD' invoices
-- allowed by 57_unified_delivery_system.sql.
--
-- Idempotent and safe to run before script 57: preserves all expanded payment methods plus 'COD'.

ALTER TABLE IF EXISTS sales_invoices DROP CONSTRAINT IF EXISTS sales_invoices_payment_method_check;
ALTER TABLE IF EXISTS sales_invoices ADD CONSTRAINT sales_invoices_payment_method_check
    CHECK (payment_method IN (
        'CASH',
        'CARD',
        'CREDIT_CARD',
        'BANK_TRANSFER',
        'CREDIT',
        'INSTALLMENT',
        'CUSTOMER_ACCOUNT_DEBIT',
        'ZAIN_CASH',
        'QI_CARD',
        'ZAINCASH',
        'QICARD',
        'WALLET',
        'DIGITAL_WALLET',
        'COD'
    ));
