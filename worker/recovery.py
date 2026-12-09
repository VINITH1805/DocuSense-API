"""Reconcile an old upload without relying on the browser that started it."""
import hashlib
import requests

BUCKET = "docusense-originals"


def inspect_original(http, config, doc_id, key, size, digest):
    if key != f"{doc_id}/original.pdf" or not size or not 0 < size <= 5_000_000:
        return "Failed", "Invalid original metadata."
    url = f"{config['SUPABASE_PROJECT_URL']}/storage/v1/object/authenticated/{BUCKET}/{key}"
    with http.get(url, headers={"apikey": config["SUPABASE_SECRET_KEY"]},
                  timeout=(5, 20), stream=True, allow_redirects=False) as response:
        if response.status_code in (400, 404):
            body = response.json()
            if isinstance(body, dict) and body.get("code") == "NoSuchKey":
                return "Failed", "Private original was not found."
        if response.status_code != 200:
            return None
        length = 0
        checksum = hashlib.sha256()
        prefix = bytearray()
        for block in response.iter_content(65536):
            length += len(block)
            if length > size:
                break
            prefix.extend(block[:5-len(prefix)])
            checksum.update(block)
        if length != size or prefix != b"%PDF-" or (digest and checksum.hexdigest() != digest.lower()):
            return "Failed", "Original differs from the upload record."
        if not digest:
            return None  # Historical attempts require manual verification.
        return "Processing", None


def reconcile(conn, http, config, wanted=None):
    with conn, conn.cursor() as cur:
        cur.execute("""
            WITH due AS (
                SELECT DocumentId FROM Documents WHERE Status='Uploading' AND UploadCheckAfter <= now()
                AND (%s::uuid IS NULL OR DocumentId=%s::uuid)
                ORDER BY UploadCheckAfter LIMIT 1 FOR UPDATE SKIP LOCKED
            )
            UPDATE Documents d SET UploadCheckAfter=now()+interval '10 minutes'
            FROM due WHERE d.DocumentId=due.DocumentId
            RETURNING d.DocumentId::text,d.StorageKey,d.SizeBytes,d.UploadSha256,d.UploadCheckAfter
        """, (wanted, wanted))
        row = cur.fetchone()
    if row is None:
        return
    try:
        result = inspect_original(http, config, *row[:4])
    except (requests.RequestException, ValueError):
        result = None
    if result is None:
        print(f"Upload {row[0]} remains uncertain; scheduled another check.", flush=True)
        return
    with conn, conn.cursor() as cur:
        cur.execute("""
            UPDATE Documents SET Status=%s, IndexingError=%s, UploadCheckAfter=NULL
            WHERE DocumentId=%s AND Status='Uploading' AND UploadCheckAfter=%s
        """, (*result, row[0], row[4]))
