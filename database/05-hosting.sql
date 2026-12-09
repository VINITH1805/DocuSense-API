BEGIN;
ALTER TABLE Documents
    ADD COLUMN UploadSha256 text,
    ADD COLUMN UploadCheckAfter timestamptz DEFAULT (now() + interval '10 minutes');
CREATE INDEX uploads_due ON Documents(UploadCheckAfter) WHERE Status = 'Uploading';
CREATE TABLE OwnerDailyUsage (
    OwnerId text NOT NULL,
    Operation text NOT NULL,
    UsageDay date NOT NULL,
    Used integer NOT NULL,
    PRIMARY KEY (OwnerId, Operation, UsageDay)
);
COMMIT;
