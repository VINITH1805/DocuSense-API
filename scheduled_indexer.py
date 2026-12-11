from pathlib import Path
import subprocess
import sys
from uuid import UUID

import modal

app = modal.App("docusense-indexer")
local_worker = Path(__file__).resolve().parent / "worker"
remote_worker = "/app/worker"
worker_image = modal.Image.debian_slim(python_version="3.12")
if modal.is_local():
    worker_image = worker_image.pip_install_from_requirements(str(local_worker / "requirements.txt"))
    for source in sorted(local_worker.glob("*.py")):
        worker_image = worker_image.add_local_file(str(source), f"{remote_worker}/{source.name}")

worker_secrets = [modal.Secret.from_name("docusense-worker")]
web_image = modal.Image.debian_slim(python_version="3.12").pip_install("fastapi[standard]>=0.115,<1")


@app.function(image=worker_image, secrets=worker_secrets, max_containers=1, timeout=600, scaledown_window=5)
def index_document(document_id: str):
    subprocess.run(
        [sys.executable, "-u", f"{remote_worker}/modal_index_jobs.py", str(UUID(document_id))],
        check=True,
    )


@app.function(image=web_image, max_containers=1, scaledown_window=5)
@modal.fastapi_endpoint(method="POST", requires_proxy_auth=True)
def enqueue_document(document_id: UUID):
    call = index_document.spawn(str(document_id))
    return {"call_id": call.object_id}


@app.function(image=worker_image, secrets=worker_secrets, schedule=modal.Cron("7,22,37,52 * * * *"),
              max_containers=1, timeout=900, scaledown_window=5)
def index_pending_documents():
    if remote_worker not in sys.path:
        sys.path.insert(0, remote_worker)
    from modal_index_jobs import recovery_candidates

    ids = recovery_candidates()
    print(f"Scheduled recovery found {len(ids)} eligible document(s).", flush=True)
    for document_id in ids:
        index_document.spawn(document_id)
