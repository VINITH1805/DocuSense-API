# Set up DocuSense

This guide covers the ASP.NET Core API, the Python indexing worker and their connection to the [Angular UI](https://github.com/VINITH1805/DocuSense-UI). The API accepts uploads. The worker turns them into searchable passages. Run both to test the full workflow.

## 1. Prepare the services

Use an isolated development database and storage project for local testing. Install the .NET 10 SDK and Python 3.12. Run the commands below from the API repository root unless a step says otherwise.

- **PostgreSQL** — Choose a Neon branch with pgvector available. The setup role must be able to enable the `vector` extension and create schema objects. Point the API and worker at the same branch and database.
- **Supabase** — Create a private bucket named `docusense-originals`. Keep the project base URL and the server secret key available for the API and worker.
- **Gemini** — Obtain an API key and choose a generation model that supports structured JSON output. The API and worker use `gemini-embedding-001` with 3,072 dimensions for retrieval.
- **Google sign-in** — Create a web application OAuth client. For the local ports below, register `http://localhost:5260/signin-google` as the redirect URI. The API receives this callback and then redirects the browser to `http://localhost:4200/overview`.

## 2. Prepare the database

**Fresh database only.** Confirm the target branch and database before running SQL. In the Neon SQL editor, execute each complete file once in the order below. Stop at the first error. Each script contains its own transaction.

| Order | Script | Purpose |
| --- | --- | --- |
| 01 | [01-fresh-baseline.sql](database/01-fresh-baseline.sql) | Enable pgvector and create the documents and passage tables. |
| 02 | [02-private-originals.sql](database/02-private-originals.sql) | Add storage keys, file sizes and document status. |
| 03 | [03-catalogue-indexing.sql](database/03-catalogue-indexing.sql) | Add worker claims, leases, indexing errors and a queue index. |
| 04 | [04-document-delete.sql](database/04-document-delete.sql) | Check cascading passage deletion and add the deletion marker. |
| 05 | [05-hosting.sql](database/05-hosting.sql) | Add upload checksums, recovery timing and daily usage counters. |
| 06 | [06-immediate-indexing.sql](database/06-immediate-indexing.sql) | Add the processing timestamp and the trigger that records entry into Processing. |

**Existing database.** Check deployment records and the schema before applying any missing scripts. Never run 01 on an existing schema or repeat scripts already applied. If you have confirmed that 01–05 are complete and 06 is missing, review and apply only 06 on that branch. Updating this documentation does not require a migration.

The [scheduled recovery query](worker/modal_index_jobs.py) reads `ProcessingStartedAt`. It needs script 06 even if you have disabled immediate notifications. Existing processing rows with no timestamp can be picked up on the next recovery scan if they have no active lease.

Use this read-only check on the target database to confirm the column and trigger from 06. Both results should be true. This check does not validate the entire migration history.

```sql
SELECT
    EXISTS (
        SELECT 1 FROM pg_attribute
        WHERE attrelid = to_regclass('documents')
          AND attname = 'processingstartedat'
          AND NOT attisdropped
    ) AS has_processing_timestamp,
    EXISTS (
        SELECT 1 FROM pg_trigger
        WHERE tgrelid = to_regclass('documents')
          AND tgname = 'documents_processing_started'
          AND NOT tgisinternal
          AND tgenabled IN ('O', 'A')
    ) AS has_enabled_processing_trigger;
```

## 3. Configure the API and worker

Set these environment variables in the process that uses them. For local API development, you can also use .NET user secrets with the [API project](DocuSense.Api/DocuSense.Api.csproj). Replace double underscores with colons in .NET configuration keys. The Python worker reads its own environment variables.

| API variable | Worker variable | Value |
| --- | --- | --- |
| `ConnectionStrings__Neon` | `NEON_CONNECTION_STRING` | Use an Npgsql connection string for .NET and a psycopg2-compatible PostgreSQL URI or DSN for Python. Both must select the same database. |
| `PrivateStorage__ProjectUrl` | `SUPABASE_PROJECT_URL` | Base URL such as `https://<project-ref>.supabase.co`, without a storage path. |
| `PrivateStorage__SecretKey` | `SUPABASE_SECRET_KEY` | Supabase server key beginning with `sb_secret_`. |
| `Gemini__ApiKey` | `GEMINI_API_KEY` | Gemini API key for the respective process. |
| `Gemini__GenerationModel` | — | Generation model ID without the `models/` prefix. |
| `Authentication__Google__ClientId` | — | OAuth client ID. |
| `Authentication__Google__ClientSecret` | — | OAuth client secret. |
| `Workspace__UiHome` | — | Use `http://localhost:4200/overview` locally. Outside Development, use the public HTTPS overview URL. |

Keep secrets out of Git, the Angular bundle and example requests. For a local worker, leave `Indexer__Url` unset.

## 4. Start the application locally

**Terminal 1 · API.** In PowerShell, start the API with explicit local settings. This command bypasses the IDE launch profiles.

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project DocuSense.Api/DocuSense.Api.csproj --no-launch-profile -- --urls http://localhost:5260
```

For Bash, use the equivalent command.

```bash
ASPNETCORE_ENVIRONMENT=Development dotnet run --project DocuSense.Api/DocuSense.Api.csproj --no-launch-profile -- --urls http://localhost:5260
```

**Terminal 2 · Worker.** Set the four worker variables from step 3 in this terminal. On Windows with Python 3.12, run the following commands.

```powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r worker/requirements.txt
.\.venv\Scripts\python.exe worker/index_worker.py --watch
```

On macOS or Linux, use these commands.

```bash
python3.12 -m venv .venv
.venv/bin/python -m pip install -r worker/requirements.txt
.venv/bin/python worker/index_worker.py --watch
```

Leave the worker running. On subsequent starts, reuse the virtual environment. Use `--drain` instead of `--watch` for a one-time pass through eligible jobs.

**Terminal 3 · UI.** In the [UI repository](https://github.com/VINITH1805/DocuSense-UI), run `npm ci` and then `npm start`. Open [http://localhost:4200](http://localhost:4200). The Angular development proxy forwards API calls to port 5260.

## 5. Check the setup

1. Before signing in, open [the session endpoint](http://localhost:4200/api/auth/session) in a fresh browser session. Expect HTTP 200 with `authenticated` set to `false`.
2. Return to the UI, sign in with Google and open **Documents**. Upload a small, public text PDF such as the [sample archive guide](demo/archive-guide.pdf).
3. Expect HTTP 202 with a document ID and `Processing`. Watch for **Ready** in the catalogue. If it stays pending, check the worker logs and confirm both processes use the same database and bucket.
4. For the sample, select **Ask document** and ask “When is the practice archive checked?” Check that the quote supports Friday at 09:00 UTC on page 1. Select **Read cited passage** to inspect it.
5. Sign out and confirm the session endpoint reports `authenticated` as `false`.

The worker unit tests run with `python -m unittest discover -s tests -v` in an activated worker environment. The separate [database test](tests/disposable_db.py) creates schema objects. Use it only with a fresh, disposable local pgvector database named `docusense_patch_test` selected by `DOCUSENSE_TEST_DSN`.

## 6. Hosting and demo settings

- **Routing.** The [API Dockerfile](DocuSense.Api/Dockerfile) uses the `DocuSense.Api` build context and exposes port 8080. In Production, set `Workspace__UiHome` to the public HTTPS overview URL. Forward both `/api/*` and `/signin-google` from that UI origin to the API. Register the public UI origin plus `/signin-google` with Google. Check the UI's `public/_redirects` targets before deployment.
- **Hosted indexing.** The [Modal app](scheduled_indexer.py) reads the four worker variables from the `docusense-worker` secret. The [deployment workflow](.github/workflows/deploy-indexer.yml) uses `MODAL_TOKEN_ID` and `MODAL_TOKEN_SECRET`. For immediate indexing, set `Indexer__Url` to the HTTPS enqueue endpoint on `*.modal.run` and supply `Indexer__ProxyKey` and `Indexer__ProxySecret` to the API. The deployed recovery task scans every 15 minutes for eligible jobs.
- **Approved samples.** Outside Development, the API defaults to requiring an approved PDF unless `Demo__RequireApprovedPdf` overrides it. If a demo upload returns HTTP 400, compare the SHA-256 of the actual downloaded file with the effective `Demo:ApprovedPdfSha256` list in [configuration](DocuSense.Api/appsettings.json) and host overrides. On Windows, use `Get-FileHash -Algorithm SHA256 .\archive-guide.pdf` in the download folder. Changes to PDF bytes, including line endings, change the digest.
- **Processing limits.** Upload one PDF of up to 5,000,000 bytes. The worker accepts up to 100 pages, 60,000 extracted characters and 64 passages. Encrypted files and files without extractable text fail indexing. Use public or synthetic samples because Gemini receives extracted text.
- **Query limits.** Ask and Search share 30 requests per owner per UTC day. The API also limits Upload, Ask and Search to four concurrent requests per process with no queue. Both limits can return HTTP 429.
