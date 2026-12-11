BEGIN;

-- Existing pending rows have no recorded start time and are immediately eligible for recovery.
ALTER TABLE Documents ADD COLUMN IF NOT EXISTS ProcessingStartedAt timestamptz;

CREATE OR REPLACE FUNCTION stamp_document_processing_start() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    NEW.ProcessingStartedAt := clock_timestamp();
    RETURN NEW;
END;
$$;

CREATE OR REPLACE TRIGGER documents_processing_started
BEFORE UPDATE OF Status ON Documents
FOR EACH ROW
WHEN (NEW.Status = 'Processing' AND OLD.Status IS DISTINCT FROM NEW.Status)
EXECUTE FUNCTION stamp_document_processing_start();

COMMIT;
