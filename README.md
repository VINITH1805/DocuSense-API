# DocuSense API

DocuSense lets users ask questions about their technical PDFs and see the passage behind an answer. The ASP.NET Core API retrieves relevant text from a selected document in Neon PostgreSQL and uses Google Gemini to generate an answer with a page reference and supporting quote.

## Current features

- Sign in with Google and access documents associated with the signed-in account.
- Upload a PDF to private Supabase Storage. The API validates the file and returns `202 Accepted` with a new `documentId`.
- Search an indexed document for passages relevant to a question.
- Ask a question and receive an answer with a citation to the source document, page, and passage.

## How it works

1. **Upload.** The client sends one PDF as `multipart/form-data`. The API gets the owner from the authenticated session, generates a document ID, saves the original PDF in a private Supabase bucket, and records its storage key and `Processing` status in Neon.
2. **Indexing.** The current Python importer extracts text from a PDF, groups it into passages while preserving page ranges, and generates 3,072-dimensional embeddings with `gemini-embedding-001`. It stores the passages and vectors in PostgreSQL.
3. **Retrieval.** The API checks that the selected document belongs to the signed-in user and is ready to query. It embeds the question and uses a parameterized SQL query with `pgvector` cosine distance to find the closest passages within that document.
4. **Answer generation.** The API sends the retrieved passages to Gemini and returns the answer with its supporting source when available.

**Indexing status:** The current importer creates its own document record. Connecting a web upload to indexing under the same `documentId` is the next milestone. Until then, a newly uploaded PDF stays `Processing`; previously indexed documents can already be searched and queried.

## Tech stack

| Component | Technology |
| --- | --- |
| Backend API | ASP.NET Core Web API, C# |
| Authentication | Google sign-in with an ASP.NET Core authentication cookie |
| Database and retrieval | Neon PostgreSQL, `pgvector`, Npgsql, parameterized SQL |
| Private PDF storage | Supabase Storage |
| Embeddings and answers | Google Gemini API |
| PDF ingestion | Python, `PyPDF2`, `requests`, `psycopg2` |

## Main endpoints

| Method | Endpoint | Purpose |
| --- | --- | --- |
| `POST` | `/api/documents/upload` | Upload one PDF using the multipart field `file` |
| `GET` | `/api/documents` | List the signed-in user's indexed documents |
| `POST` | `/api/search` | Retrieve matching passages from a selected document |
| `POST` | `/api/ask` | Ask a question about a selected document and receive a cited answer |

These endpoints require a signed-in session. POST requests also require the `X-DocuSense-Request: 1` header. Search and Ask take a `documentId`; the API derives the owner from the session.

## Data model

- **`Documents`** — Stores the document ID, owner, original filename, and status. Web uploads also record the private storage key and file size.
- **`DocumentChunks`** — Stores each passage's document ID, chunk index, starting and ending page, text, and embedding.

Documents are identified by `documentId`, so two users can upload PDFs with the same filename and keep separate records.