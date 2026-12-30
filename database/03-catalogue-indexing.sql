-- Apply once after 02-private-originals.sql on the same database branch as the API.
BEGIN;
ALTER TABLE Documents
    ADD COLUMN IndexToken uuid,
    ADD COLUMN IndexLeaseUntil timestamptz,
    ADD COLUMN IndexingError text,
    ADD CONSTRAINT documents_index_claim_valid CHECK (
        (IndexToken IS NULL AND IndexLeaseUntil IS NULL)
        OR (IndexToken IS NOT NULL AND IndexLeaseUntil IS NOT NULL AND Status = 'Processing')
    ),
    ADD CONSTRAINT documents_index_error_valid CHECK (IndexingError IS NULL OR Status = 'Failed');
CREATE INDEX documents_processing_queue ON Documents (DocumentId) WHERE Status = 'Processing';
COMMIT;
