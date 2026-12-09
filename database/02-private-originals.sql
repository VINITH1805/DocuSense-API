-- Run once on the same Neon development branch as the API.
BEGIN;
ALTER TABLE Documents
    ADD COLUMN StorageKey text,
    ADD COLUMN SizeBytes bigint,
    ADD COLUMN Status text NOT NULL DEFAULT 'Ready',
    ADD CONSTRAINT documents_status_valid CHECK (Status IN ('Uploading','Processing','Ready','Failed')),
    ADD CONSTRAINT documents_original_valid CHECK (
        (StorageKey IS NULL AND SizeBytes IS NULL AND Status = 'Ready')
        OR (StorageKey IS NOT NULL AND SizeBytes IS NOT NULL
            AND SizeBytes BETWEEN 1 AND 5000000 AND StorageKey = DocumentId::text || '/original.pdf')
    ),
    ADD CONSTRAINT documents_storagekey_unique UNIQUE (StorageKey);
COMMIT;
