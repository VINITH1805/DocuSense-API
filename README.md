# DocuSense API

DocuSense answers questions about a signed-in user's PDFs with a page reference and a quote. The .NET 10 API stores private originals in Supabase. A separate Python worker reads the original, extracts page-aware text with pypdf, embeds each passage with Gemini, and publishes the passages and Ready status together in Neon PostgreSQL with pgvector.

## Run and deploy

Follow [START_HERE.md](START_HERE.md) for the migration order, Google authentication, host settings, demo policy, resource limits and acceptance checks.

| Endpoint | Purpose |
| --- | --- |
| GET /api/auth/session | Public signed-in state |
| GET /api/auth/login | Start Google sign-in |
| GET /api/auth/me | Current account |
| POST /api/auth/logout | End the session |
| POST /api/documents/upload | Accept one PDF and return its document ID |
| GET /api/documents | List owned documents including uploads with zero passages |
| GET /api/documents/{id}/reader | Read indexed passages |
| POST /api/search | Rank passages within one ready document |
| POST /api/ask | Answer with a verified source quote when available |
| DELETE /api/documents/{id} | Delete an eligible owned upload, original and passages |

The browser uses the same origin for the UI and API. Mutating API requests include the X-DocuSense-Request header with value 1. Ask and Search require documentId and question. The API gets ownership from the authenticated session.
