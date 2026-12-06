-- 73_installment_contracts_tenant_contract_number.sql
-- Installment contract numbers now come from the per-tenant sequence (tenant_sequences,
-- entity 'InstallmentContract'), e.g. INS-1001. Until now they were built as
-- INS-<yyyyMMdd>-<random 4 digits>, with no uniqueness rule at all.
--
-- The new numbers are unique per tenant. Older contracts keep their numbers unchanged:
-- random numbers may in theory repeat, so the legacy INS-<8 digits>-<4 digits> shape is
-- left out of the index instead of being rewritten. No data is updated or deleted.

DO $$
BEGIN
    IF to_regclass('installment_contracts') IS NULL THEN
        RETURN;
    END IF;

    IF to_regclass('uq_installment_contracts_tenant_contract_number') IS NULL THEN
        CREATE UNIQUE INDEX uq_installment_contracts_tenant_contract_number
            ON installment_contracts (tenant_id, contract_number)
            WHERE contract_number !~ '^INS-[0-9]{8}-[0-9]{4}$';
    END IF;
END $$;
