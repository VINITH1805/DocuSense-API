"""Entry points for the Modal deployment. The existing worker owns every index claim."""
import argparse
from contextlib import closing
from uuid import UUID

import psycopg2
import requests

from index_worker import index_one, settings
from recovery import reconcile


def recovery_candidates():
    config = settings()
    with closing(psycopg2.connect(config["NEON_CONNECTION_STRING"], connect_timeout=10)) as conn:
        with requests.Session() as http:
            reconcile(conn, http, config)
        with conn, conn.cursor() as cur:
            cur.execute("""
                SELECT DocumentId::text FROM Documents
                WHERE Status = 'Processing' AND StorageKey IS NOT NULL
                  AND DeleteRequestedAt IS NULL
                  AND (ProcessingStartedAt IS NULL OR ProcessingStartedAt <= now() - interval '90 seconds')
                  AND (IndexLeaseUntil IS NULL OR IndexLeaseUntil <= now())
                ORDER BY ProcessingStartedAt NULLS FIRST, DocumentId
                LIMIT 100
            """)
            return [row[0] for row in cur.fetchall()]


def run_document(document_id):
    config = settings()
    with closing(psycopg2.connect(config["NEON_CONNECTION_STRING"], connect_timeout=10)) as conn:
        with requests.Session() as http:
            result = index_one(conn, http, config, document_id)
    if result is False:
        raise SystemExit(1)
    if result is None:
        print(f"Skipped {document_id}: no eligible claim.", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("document_id", type=UUID)
    run_document(str(parser.parse_args().document_id))
