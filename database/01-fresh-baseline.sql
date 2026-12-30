-- Empty database only. Apply 02, 03, 04, 05 and 06 in order afterwards. See START_HERE.md.
BEGIN;
CREATE EXTENSION IF NOT EXISTS vector;
CREATE TABLE Documents (
    DocumentId uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    OwnerId text NOT NULL CHECK (btrim(OwnerId) <> ''),
    OriginalName text NOT NULL CHECK (btrim(OriginalName) <> '')
);
CREATE INDEX documents_owner ON Documents(OwnerId, OriginalName);
CREATE TABLE DocumentChunks (
    Id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    DocumentId uuid NOT NULL REFERENCES Documents ON DELETE CASCADE,
    DocumentName text NOT NULL,
    PageNumber integer NOT NULL,
    EndPageNumber integer,
    ChunkIndex integer NOT NULL,
    ChunkText text NOT NULL,
    Embedding vector(3072) NOT NULL,
    UNIQUE(DocumentId, ChunkIndex)
);
COMMIT;
