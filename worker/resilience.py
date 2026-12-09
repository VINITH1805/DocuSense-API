"""Bounded retries for storage reads and embedding requests."""
import time
from datetime import datetime, timezone
from email.utils import parsedate_to_datetime
import requests
from pdf_content import ContentError


class TemporaryFailure(Exception):
    def __init__(self, delay=0):
        self.delay = delay


def check_response(response, service):
    status = response.status_code
    if status in (408, 429) or 500 <= status < 600:
        value = response.headers.get("Retry-After", "")
        try:
            delay = int(value)
        except ValueError:
            try:
                delay = (parsedate_to_datetime(value) - datetime.now(timezone.utc)).total_seconds()
            except (TypeError, ValueError, OverflowError):
                delay = 0
        raise TemporaryFailure(max(0, delay))
    if status != 200:
        raise ContentError(f"{service} returned HTTP {status}.")


def with_retry(operation, *args):
    for attempt in range(3):
        try:
            return operation(*args)
        except (TemporaryFailure, requests.Timeout, requests.ConnectionError,
                requests.exceptions.ChunkedEncodingError) as error:
            delay = max(2 ** attempt, getattr(error, "delay", 0))
            if attempt == 2 or delay > 60:
                raise ContentError("Provider temporarily unavailable. Try indexing again later.") from error
            time.sleep(delay)
