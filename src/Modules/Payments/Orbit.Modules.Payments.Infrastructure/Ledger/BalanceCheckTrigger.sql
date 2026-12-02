-- Double-entry ledger integrity & append-only immutability triggers for schema: payments.
-- Enforces at transaction COMMIT (DEFERRABLE INITIALLY DEFERRED):
--   1. Every journal entry has at least 2 lines.
--   2. All lines share the journal entry's currency_code.
--   3. Total debits > 0 and total debits == total credits.
-- Enforces immediately on row mutation (BEFORE UPDATE OR DELETE):
--   4. journal_entries and journal_lines are strictly append-only; corrections must post a reversal entry.

CREATE OR REPLACE FUNCTION payments.fn_check_journal_entry_balanced()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    v_entry_id uuid;
    v_entry_currency character varying(3);
    v_line_count bigint;
    v_total_debits numeric;
    v_total_credits numeric;
    v_distinct_currencies bigint;
    v_line_currency character varying(3);
BEGIN
    IF TG_TABLE_NAME = 'journal_entries' THEN
        v_entry_id := NEW.id;
        v_entry_currency := NEW.currency_code;
    ELSE
        v_entry_id := NEW.journal_entry_id;
        SELECT currency_code
        INTO v_entry_currency
        FROM payments.journal_entries
        WHERE id = v_entry_id;

        IF v_entry_currency IS NULL THEN
            RAISE EXCEPTION 'Journal entry % does not exist.', v_entry_id
                USING ERRCODE = 'foreign_key_violation';
        END IF;
    END IF;

    SELECT
        COUNT(*),
        COALESCE(SUM(debit_minor_units), 0),
        COALESCE(SUM(credit_minor_units), 0),
        COUNT(DISTINCT currency_code),
        MIN(currency_code)
    INTO
        v_line_count,
        v_total_debits,
        v_total_credits,
        v_distinct_currencies,
        v_line_currency
    FROM payments.journal_lines
    WHERE journal_entry_id = v_entry_id;

    IF v_line_count < 2 THEN
        RAISE EXCEPTION 'Journal entry % must contain at least 2 lines (found %).', v_entry_id, v_line_count
            USING ERRCODE = 'check_violation';
    END IF;

    IF v_distinct_currencies <> 1 OR v_line_currency <> v_entry_currency THEN
        RAISE EXCEPTION 'Journal entry % has lines whose currency does not match entry currency %.', v_entry_id, v_entry_currency
            USING ERRCODE = 'check_violation';
    END IF;

    IF v_total_debits <= 0 OR v_total_debits <> v_total_credits THEN
        RAISE EXCEPTION 'Journal entry % is unbalanced: debits (%) <> credits (%).', v_entry_id, v_total_debits, v_total_credits
            USING ERRCODE = 'check_violation';
    END IF;

    RETURN NULL;
END;
$$;

DROP TRIGGER IF EXISTS trg_journal_entries_balance_check ON payments.journal_entries;
CREATE CONSTRAINT TRIGGER trg_journal_entries_balance_check
    AFTER INSERT ON payments.journal_entries
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW
    EXECUTE FUNCTION payments.fn_check_journal_entry_balanced();

DROP TRIGGER IF EXISTS trg_journal_lines_balance_check ON payments.journal_lines;
CREATE CONSTRAINT TRIGGER trg_journal_lines_balance_check
    AFTER INSERT ON payments.journal_lines
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW
    EXECUTE FUNCTION payments.fn_check_journal_entry_balanced();

CREATE OR REPLACE FUNCTION payments.fn_reject_ledger_mutation()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    RAISE EXCEPTION 'Ledger table %.% is append-only; % is forbidden. Post a reversal journal entry instead.',
        TG_TABLE_SCHEMA, TG_TABLE_NAME, TG_OP
        USING ERRCODE = 'check_violation';
END;
$$;

DROP TRIGGER IF EXISTS trg_journal_entries_immutable ON payments.journal_entries;
CREATE TRIGGER trg_journal_entries_immutable
    BEFORE UPDATE OR DELETE ON payments.journal_entries
    FOR EACH ROW
    EXECUTE FUNCTION payments.fn_reject_ledger_mutation();

DROP TRIGGER IF EXISTS trg_journal_lines_immutable ON payments.journal_lines;
CREATE TRIGGER trg_journal_lines_immutable
    BEFORE UPDATE OR DELETE ON payments.journal_lines
    FOR EACH ROW
    EXECUTE FUNCTION payments.fn_reject_ledger_mutation();
