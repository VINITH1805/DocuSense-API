"""Page-aware passage extraction adapted from the working DocuSense importer."""
from bisect import bisect_right
import re
from pypdf import PdfReader


class ContentError(Exception):
    """A short error suitable for the document owner."""


TARGET_CHARS = 1200

# Treat sentence endings and blank lines as possible passage boundaries.
# A single newline, including a page break, can occur mid-sentence.
BOUNDARY = re.compile(r'(?<=[.!?])\s+|\n[ \t]*\n+|\Z')


def extract_chunks(pdf_path):
    reader = PdfReader(pdf_path)
    if reader.is_encrypted:
        raise ContentError("Password-protected PDFs cannot be indexed.")
    if len(reader.pages) > 100:
        raise ContentError("The page limit is 100 pages.")
    pages = []
    page_ends = []
    offset = 0

    for page_number, page in enumerate(reader.pages, start=1):
        text = (page.extract_text() or "").strip()
        if not text:
            continue

        if offset + len(text) > 60000:
            raise ContentError("Extracted text exceeds 60,000 characters.")
        pages.append(text)
        offset += len(text)
        page_ends.append((offset, page_number))
        offset += 1  # One newline between extracted pages.

    if not pages:
        raise ContentError("No extractable text. Use a text PDF or apply OCR first.")

    document = "\n".join(pages)
    units = []
    start = 0
    ends = [limit for limit, _ in page_ends]

    for boundary in BOUNDARY.finditer(document):
        end = boundary.start()
        if end > start:
            while start < end:
                stop = min(start + TARGET_CHARS, end)
                if stop < end:
                    space = document.rfind(" ", start + TARGET_CHARS // 2, stop)
                    if space > start:
                        stop = space
                raw = document[start:stop]
                span = raw.strip()
                if span:
                    first = start + len(raw) - len(raw.lstrip())
                    last = start + len(raw.rstrip()) - 1
                    first_page = page_ends[bisect_right(ends, first)][1]
                    last_page = page_ends[bisect_right(ends, last)][1]
                    units.append((first_page, last_page, span))
                start = stop
                while start < end and document[start].isspace():
                    start += 1

        start = boundary.end()

    chunks = []
    parts = []
    size = 0
    first_page = last_page = None

    for unit_start, unit_end, text in units:
        if parts and size + 2 + len(text) > TARGET_CHARS:
            chunks.append((first_page, last_page, "\n\n".join(parts)))
            parts = []
            size = 0

        if not parts:
            first_page = unit_start

        size += len(text) + (2 if parts else 0)
        parts.append(text)
        last_page = unit_end

    if parts:
        chunks.append((first_page, last_page, "\n\n".join(parts)))

    if len(chunks) > 64:
        raise ContentError("The passage limit is 64 passages.")
    return chunks
