import hashlib
from io import BytesIO
from pathlib import Path
import sys
import unittest
from unittest.mock import MagicMock, patch

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "worker"))
import index_worker as w
from recovery import inspect_original
from pypdf import PdfReader, PdfWriter

SAMPLE = ROOT / "demo/archive-guide.pdf"
JOB = w.Job("test-id", "owner", "guide.pdf", "test-id/original.pdf", SAMPLE.stat().st_size, "token")
CONFIG = {"SUPABASE_PROJECT_URL": "https://example.supabase.co", "SUPABASE_SECRET_KEY": "dummy",
          "GEMINI_API_KEY": "dummy"}


def response(status, data=b"", body=None):
    result = MagicMock()
    result.__enter__.return_value = result
    result.status_code = status
    result.headers = {}
    result.iter_content.return_value = [data]
    result.json.return_value = body
    return result


class WorkerTests(unittest.TestCase):
    def inspect(self, reply, digest):
        http = MagicMock()
        http.get.return_value = reply
        return inspect_original(http, CONFIG, JOB.document_id, JOB.key, JOB.size, digest)

    def test_lost_storage_response_with_confirmed_missing_key(self):
        self.assertEqual("Failed", self.inspect(response(404, body={"code": "NoSuchKey"}), "any")[0])

    def test_lost_final_update_with_complete_original(self):
        data = SAMPLE.read_bytes()
        self.assertEqual(("Processing", None), self.inspect(response(200, data), hashlib.sha256(data).hexdigest()))

    def test_ambiguous_and_mismatched_original(self):
        self.assertIsNone(self.inspect(response(503), "any"))
        self.assertIsNone(self.inspect(response(404, body={"code": "NoSuchBucket"}), "any"))
        self.assertEqual("Failed", self.inspect(response(200, SAMPLE.read_bytes()), "wrong")[0])

    def test_provider_recovers_and_publishes_once(self):
        http = MagicMock()
        http.get.return_value = response(200, SAMPLE.read_bytes())
        good = response(200, body={"embedding": {"values": [0.1] * 3072}})
        first = response(503)
        first.headers = {"Retry-After": "3"}
        http.post.side_effect = [first, good]
        with patch.object(w, "renew"), patch.object(w, "store_chunks") as publish, patch("resilience.time.sleep") as sleep:
            self.assertTrue(w.process_claim(None, http, CONFIG, JOB))
            sleep.assert_called_once_with(3)
            publish.assert_called_once()
            self.assertEqual(JOB.document_id, publish.call_args.args[2][0][0])

    def test_encrypted_is_terminal(self):
        writer = PdfWriter()
        writer.append_pages_from_reader(PdfReader(SAMPLE))
        writer.encrypt("example")
        pdf = BytesIO()
        writer.write(pdf)
        pdf.seek(0)
        with patch.object(w, "download", return_value=pdf), patch.object(w, "fail", return_value=True) as failed:
            self.assertFalse(w.process_claim(None, MagicMock(), CONFIG, JOB))
            self.assertIn("Password-protected", failed.call_args.args[-1])

    def test_long_text_keeps_page_locations(self):
        import pdf_content
        reader = MagicMock(is_encrypted=False)
        reader.pages = [MagicMock(), MagicMock()]
        reader.pages[0].extract_text.return_value = "a"*1800
        reader.pages[1].extract_text.return_value = "b"*1800
        with patch.object(pdf_content, "PdfReader", return_value=reader):
            chunks = pdf_content.extract_chunks(None)
        for start, end, text in chunks:
            self.assertLessEqual(len(text), 1200)
            self.assertEqual(start, 1 if "a" in text else 2)
            self.assertEqual(end, 2 if "b" in text else 1)
        self.assertEqual("".join(t.replace("\n", "") for _,_,t in chunks), "a"*1800+"b"*1800)
