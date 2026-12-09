"""Index private PDF uploads in-place using their existing DocuSense document IDs."""
import argparse
import multiprocessing
from recovery import reconcile
from resilience import check_response, with_retry
from contextlib import closing
from dataclasses import dataclass
from io import BytesIO
import math
import os
import re
import sys
import time
from uuid import UUID, uuid4

import psycopg2
from psycopg2.extras import execute_values
import requests

from pdf_content import ContentError, extract_chunks

BUCKET = "docusense-originals"
MODEL = "gemini-embedding-001"
EMBED_URL = f"https://generativelanguage.googleapis.com/v1beta/models/{MODEL}:embedContent"
DIMENSIONS = 3072


class ClaimLost(Exception):
    pass


@dataclass(frozen=True)
class Job:
    document_id: str
    owner: str
    name: str
    key: str
    size: int
    token: str


def claim(conn, wanted):
    token = str(uuid4())
    with conn, conn.cursor() as cur:
        cur.execute("""
            WITH candidate AS (
                SELECT DocumentId FROM Documents
                WHERE Status = 'Processing' AND StorageKey IS NOT NULL
                  AND (IndexLeaseUntil IS NULL OR IndexLeaseUntil <= now())
                  AND (%s::uuid IS NULL OR DocumentId = %s::uuid)
                ORDER BY DocumentId LIMIT 1 FOR UPDATE SKIP LOCKED
            )
            UPDATE Documents d SET IndexToken = %s, IndexLeaseUntil = now() + interval '10 minutes'
            FROM candidate c WHERE d.DocumentId = c.DocumentId
            RETURNING d.DocumentId::text, d.OwnerId, d.OriginalName, d.StorageKey, d.SizeBytes
        """, (wanted, wanted, token))
        row = cur.fetchone()
        return Job(*row, token) if row else None


def job_params(job):
    return job.document_id, job.owner, job.token


def renew(conn, job):
    with conn, conn.cursor() as cur:
        cur.execute("""
            UPDATE Documents SET IndexLeaseUntil = now() + interval '10 minutes'
            WHERE DocumentId = %s AND OwnerId = %s AND IndexToken = %s AND Status = 'Processing'
        """, job_params(job))
        if cur.rowcount != 1:
            raise ClaimLost()


def store_chunks(conn, job, rows):
    if not rows:
        raise ContentError("No passages were produced.")
    with conn, conn.cursor() as cur:
        # Lock and fence before touching chunks. A superseded worker cannot publish.
        cur.execute("""
            SELECT 1 FROM Documents
            WHERE DocumentId = %s AND OwnerId = %s AND IndexToken = %s AND Status = 'Processing'
            FOR UPDATE
        """, job_params(job))
        if not cur.fetchone():
            raise ClaimLost()
        cur.execute("DELETE FROM DocumentChunks WHERE DocumentId = %s", (job.document_id,))
        execute_values(cur, """
            INSERT INTO DocumentChunks
            (DocumentId, DocumentName, PageNumber, EndPageNumber, ChunkIndex, ChunkText, Embedding)
            VALUES %s
        """, rows, template="(%s,%s,%s,%s,%s,%s,%s::vector)", page_size=25)
        cur.execute("""
            UPDATE Documents SET Status = 'Ready', IndexToken = NULL, IndexLeaseUntil = NULL, IndexingError = NULL
            WHERE DocumentId = %s AND OwnerId = %s AND IndexToken = %s
        """, job_params(job))


def fail(conn, job, reason):
    with conn, conn.cursor() as cur:
        cur.execute("""
            UPDATE Documents SET Status = 'Failed', IndexToken = NULL, IndexLeaseUntil = NULL, IndexingError = %s
            WHERE DocumentId = %s AND OwnerId = %s AND IndexToken = %s AND Status = 'Processing'
        """, (reason, *job_params(job)))
        return cur.rowcount == 1


def download(http, config, job):
    if job.key != f"{job.document_id}/original.pdf" or not 0 < job.size <= 5_000_000:
        raise ContentError("Stored original metadata is invalid.")
    url = f"{config['SUPABASE_PROJECT_URL']}/storage/v1/object/authenticated/{BUCKET}/{job.key}"
    data = BytesIO()
    with http.get(url, headers={"apikey": config["SUPABASE_SECRET_KEY"]},
                  stream=True, timeout=(10, 60), allow_redirects=False) as result:
        check_response(result, "Private storage")
        for block in result.iter_content(65536):
            if data.tell() + len(block) > job.size:
                raise ContentError("Stored PDF size differs from the upload record.")
            data.write(block)
    if data.tell() != job.size or data.getbuffer()[:5] != b"%PDF-":
        raise ContentError("Stored PDF does not match the upload record.")
    data.seek(0)
    return data


def embed(http, key, text):
    with http.post(EMBED_URL, headers={"x-goog-api-key": key}, json={
        "model": f"models/{MODEL}", "content": {"parts": [{"text": text}]},
        "taskType": "RETRIEVAL_DOCUMENT", "outputDimensionality": DIMENSIONS
    }, timeout=(10, 60), allow_redirects=False) as response:
        check_response(response, "Embedding service")
        values = response.json()["embedding"]["values"]
    if (not isinstance(values, list) or len(values) != DIMENSIONS or
            not all(type(x) in (int, float) and math.isfinite(x) for x in values)):
        raise ContentError("Embedding service returned an invalid vector.")
    return "[" + ",".join(map(str, values)) + "]"


def process_claim(conn, http, config, job):
    print(f"Indexing {job.document_id}", flush=True)
    stage = "storage download"
    try:
        with with_retry(download, http, config, job) as pdf:
            stage = "PDF text extraction"
            chunks = extract_chunks(pdf)
        rows = []
        stage = "passage embedding"
        for index, (first, last, text) in enumerate(chunks, start=1):
            renew(conn, job)
            vector = with_retry(embed, http, config["GEMINI_API_KEY"], text)
            rows.append((job.document_id, job.name, first, last, index, text, vector))
            print(f"  Embedded {index}/{len(chunks)} (pages {first}-{last})", flush=True)
        stage = "database commit"
        store_chunks(conn, job, rows)
    except ClaimLost:
        print("Claim changed; this worker stopped.")
        return False
    except psycopg2.Error:
        raise
    except Exception as error:
        # Do not store raw provider, PDF or database exceptions in user-visible metadata.
        reason = str(error) if isinstance(error, ContentError) else f"Indexing failed during {stage}."
        changed = fail(conn, job, reason)
        state = "Failed" if changed else "Claim changed or write already completed"
        print(f"{state}: {job.document_id}. {reason} ({type(error).__name__})", file=sys.stderr)
        return False
    print(f"Ready: {job.document_id} ({len(rows)} passages)", flush=True)
    return True


def child_job(config, job):
    try:
        with closing(psycopg2.connect(config["NEON_CONNECTION_STRING"], connect_timeout=10)) as conn:
            with requests.Session() as http:
                success = process_claim(conn, http, config, job)
    except psycopg2.Error as error:
        print(f"Database unavailable during job {job.document_id}: {type(error).__name__}", flush=True)
        sys.exit(2)  # Retain the claim for lease recovery.
    sys.exit(0 if success else 1)


def index_one(conn, http, config, wanted=None):
    reconcile(conn, http, config, wanted)
    job = claim(conn, wanted)
    if job is None:
        return None
    process = multiprocessing.get_context("spawn").Process(target=child_job, args=(config, job))
    process.start()
    try:
        process.join(300)
        if process.is_alive():
            process.kill()
            process.join()
            fail(conn, job, "Indexing exceeded the five-minute job limit.")
            return False
        if process.exitcode not in (0, 1, 2):
            fail(conn, job, "Indexing process ended unexpectedly.")
        return process.exitcode == 0
    finally:
        if process.is_alive():
            process.kill()
            process.join()
        process.close()


def settings():
    names = ("NEON_CONNECTION_STRING", "GEMINI_API_KEY", "SUPABASE_PROJECT_URL", "SUPABASE_SECRET_KEY")
    config = {name: os.getenv(name, "").strip() for name in names}
    missing = [name for name in names if not config[name]]
    if missing:
        raise ValueError("Set " + ", ".join(missing))
    url = config["SUPABASE_PROJECT_URL"].rstrip("/")
    if not re.fullmatch(r"https://[a-z0-9-]+\.supabase\.co", url):
        raise ValueError("Use the hosted Supabase project base URL from Step 1.")
    if not config["SUPABASE_SECRET_KEY"].startswith("sb_secret_"):
        raise ValueError("Use the backend secret key from Step 1.")
    config["SUPABASE_PROJECT_URL"] = url
    return config


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--document-id", type=UUID, help="try one specified Processing upload, then exit")
    mode.add_argument("--watch", action="store_true", help="process pending uploads until Ctrl+C")
    mode.add_argument("--drain", action="store_true", help="process eligible jobs and exit when idle")
    args = parser.parse_args()
    try:
        config = settings()
    except ValueError as error:
        print(error, file=sys.stderr)
        return 2
    wanted = str(args.document_id) if args.document_id else None
    with requests.Session() as http:
        while True:
            try:
                with closing(psycopg2.connect(config["NEON_CONNECTION_STRING"], connect_timeout=10)) as conn:
                    done = index_one(conn, http, config, wanted)
            except psycopg2.Error as error:
                print(f"Database error ({type(error).__name__}, SQLSTATE {error.pgcode or 'unavailable'}). "
                      "Check connection, migration and current row state.", file=sys.stderr)
                if not args.watch:
                    return 1
                time.sleep(15)
                continue
            if args.drain:
                if done is None:
                    return 0
                continue
            if not args.watch:
                if done is None:
                    print("No eligible upload. Check the ID, branch, status and claim expiry.")
                    return 2
                return 0 if done else 1
            if done is None:
                time.sleep(15)


if __name__ == "__main__":
    try:
        sys.exit(main())
    except KeyboardInterrupt:
        print("Worker stopped.")
