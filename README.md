# DocuSense API

DocuSense answers questions about a signed-in user's PDFs with a page reference and a quote. The .NET 10 API stores private originals in Supabase. A separate Python worker reads the original, extracts page-aware text with pypdf, embeds each passage with Gemini, and publishes the passages and Ready status together in Neon PostgreSQL with pgvector.

## Run and deploy

Follow the [setup guide](START_HERE.md) to configure Google sign-in, storage, Gemini and the database, then start the API and indexing worker.

For an **empty database**, apply all six [database scripts](START_HERE.md#2-prepare-the-database) in order, ending with [06-immediate-indexing.sql](database/06-immediate-indexing.sql). For an existing database, check which migrations have already run before applying anything. Never rerun the fresh baseline on an existing schema.

## API endpoints

| Endpoint | Purpose |
| --- | --- |
| GET /api/auth/session | Public signed-in state |
| GET /api/auth/login | Start Google sign-in |
| GET /api/auth/me | Current account |
| POST /api/auth/logout | End the session |
| POST /api/documents/upload | Accept one PDF and return HTTP 202 with its ID and Processing status |
| GET /api/documents | List owned documents including uploads with zero passages |
| GET /api/documents/{id}/reader | Read indexed passages |
| POST /api/search | Rank passages within one ready document |
| POST /api/ask | Answer with a verified source quote when available |
| DELETE /api/documents/{id} | Delete an eligible owned upload, original and passages |

The browser uses the same origin for the UI and API. Mutating API requests include the `X-DocuSense-Request: 1` header. Ask and Search require `documentId` and `question`. The API gets ownership from the authenticated session.
