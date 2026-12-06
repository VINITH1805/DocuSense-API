-- Apply after 03-catalogue-indexing.sql on the API's Neon branch.
BEGIN;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT FROM pg_constraint
        WHERE conrelid = 'documentchunks'::regclass
          AND confrelid = 'documents'::regclass
          AND contype = 'f' AND confdeltype = 'c' AND convalidated
          AND conkey = ARRAY[(SELECT attnum FROM pg_attribute
                              WHERE attrelid = 'documentchunks'::regclass AND attname = 'documentid')]
          AND confkey = ARRAY[(SELECT attnum FROM pg_attribute
                               WHERE attrelid = 'documents'::regclass AND attname = 'documentid')]
    ) THEN
        RAISE EXCEPTION 'Expected DocumentChunks.DocumentId -> Documents.DocumentId ON DELETE CASCADE. Review the earlier ownership migration.';
    END IF;
END $$;

ALTER TABLE Documents
    ADD COLUMN DeleteRequestedAt timestamptz,
    ADD CONSTRAINT documents_deletable_upload CHECK (
        DeleteRequestedAt IS NULL OR (StorageKey IS NOT NULL AND Status IN ('Ready', 'Failed'))
    );

COMMIT;
