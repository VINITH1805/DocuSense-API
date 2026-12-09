"""Run against a new local pgvector database named docusense_patch_test only."""
import os
import hashlib
import sys
from contextlib import closing
from unittest.mock import MagicMock
from uuid import uuid4
import psycopg2
from test_worker import ROOT, CONFIG, SAMPLE, response
import index_worker as w

with closing(psycopg2.connect(os.environ["DOCUSENSE_TEST_DSN"])) as conn:
    with conn, conn.cursor() as cur:
        cur.execute("select current_database(), inet_server_addr()::text, to_regclass('documents'), to_regclass('documentchunks')")
        name, _, docs, chunks = cur.fetchone()
        if name != "docusense_patch_test" or docs or chunks:
            sys.exit("A fresh database named docusense_patch_test is required.")
        for script in sorted((ROOT/"database").glob("*.sql")):
            cur.execute(script.read_text())
    data = SAMPLE.read_bytes()
    doc_id = str(uuid4())
    key = f"{doc_id}/original.pdf"
    with conn, conn.cursor() as cur:
        cur.execute("""insert into documents(documentid,ownerid,originalname,storagekey,sizebytes,status,
                       uploadsha256,uploadcheckafter) values(%s,'test','guide.pdf',%s,%s,'Uploading',%s, now())""",
                    (doc_id,key,len(data),hashlib.sha256(data).hexdigest()))
    http = MagicMock()
    http.get.side_effect = [response(200,data),response(200,data)]
    http.post.return_value = response(200,body={"embedding":{"values":[0.1]*3072}})
    from recovery import reconcile
    reconcile(conn,http,CONFIG)
    job = w.claim(conn,doc_id)
    if job is None or not w.process_claim(conn,http,CONFIG,job):
        raise RuntimeError("Recovery or indexing failed.")
    with conn,conn.cursor() as cur:
        cur.execute("""select d.status, vector_dims(c.embedding), c.chunktext from documents d
                       join documentchunks c using(documentid) where d.documentid=%s""",(doc_id,))
        status, dims, text = cur.fetchone()
        assert status == "Ready" and dims == 3072 and "Friday" in text
        cur.execute("delete from documents where documentid=%s and ownerid='test'",(doc_id,))
        cur.execute("select count(*) from documentchunks where documentid=%s",(doc_id,))
        assert cur.fetchone()[0] == 0
print("Fresh migrations, upload recovery, indexing, vector storage and cascade passed.")
