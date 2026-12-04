-- Expand allowed payment methods on sales_invoices to include POS Card, Credit, Installment, and Iraqi Wallets
ALTER TABLE sales_invoices DROP CONSTRAINT IF EXISTS sales_invoices_payment_method_check;
ALTER TABLE sales_invoices ADD CONSTRAINT sales_invoices_payment_method_check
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
        'DIGITAL_WALLET'
    ));
