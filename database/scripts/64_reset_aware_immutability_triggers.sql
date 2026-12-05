-- 64_reset_aware_immutability_triggers.sql
-- Immutability trigger functions that allow the SuperAdmin transactional reset.
--
-- Moved verbatim from the inline startup DDL in backend/Program.cs (always-run block).
-- Applied once per database by SchemaScriptRunner and recorded in schema_scripts_applied.

CREATE OR REPLACE FUNCTION prevent_audit_tampering()
RETURNS TRIGGER AS $$
BEGIN
    IF TG_OP = 'DELETE' AND current_setting('erp.internal_system_reset', true) = 'active' THEN
        RETURN OLD;
    END IF;
    RAISE EXCEPTION 'ERR.DATABASE.SECURITY.IMMUTABLE_AUDIT_LOG_MODIFICATION_PROHIBITED';
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION fn_prevent_ledger_modification()
RETURNS TRIGGER AS $$
BEGIN
    IF TG_OP = 'DELETE' AND current_setting('erp.internal_system_reset', true) = 'active' THEN
        RETURN OLD;
    END IF;
    RAISE EXCEPTION 'ERR_LEDGER_IMMUTABLE'
        USING ERRCODE = 'P0001',
              DETAIL = 'ERR_LEDGER_IMMUTABLE';
END;
$$ LANGUAGE plpgsql;
