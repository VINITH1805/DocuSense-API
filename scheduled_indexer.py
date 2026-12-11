from pathlib import Path
import subprocess
import sys

import modal


worker_dir = Path(__file__).resolve().parent / "worker"

image = modal.Image.debian_slim(python_version="3.12").pip_install_from_requirements(
    str(worker_dir / "requirements.txt")
)

for source in sorted(worker_dir.glob("*.py")):
    image = image.add_local_file(str(source), f"/app/worker/{source.name}")

app = modal.App("docusense-indexer")


@app.function(
    image=image,
    secrets=[modal.Secret.from_name("docusense-worker")],
    schedule=modal.Cron("7,22,37,52 * * * *"),
    timeout=900,
    max_containers=1,
)
def index_pending_documents():
    subprocess.run(
        [sys.executable, "-u", "/app/worker/index_worker.py", "--drain"],
        check=True,
    )