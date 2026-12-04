"""Page-aware passage extraction adapted from the working DocuSense importer."""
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
    pages = []
    page_ends = []
    offset = 0

    for page_number, page in enumerate(reader.pages, start=1):
        text = (page.extract_text() or "").strip()
        if not text:
            continue

        pages.append(text)
        offset += len(text)
        page_ends.append((offset, page_number))
        offset += 1  # One newline between extracted pages.

    if not pages:
        raise ContentError("No extractable text. Use a text PDF or apply OCR first.")

    document = "\n".join(pages)
    units = []
    start = 0
    page_index = 0

    for boundary in BOUNDARY.finditer(document):
        end = boundary.start()
        if end > start:
            while start >= page_ends[page_index][0]:
                page_index += 1
            first_page = page_ends[page_index][1]

            while end > page_ends[page_index][0]:
                page_index += 1
            last_page = page_ends[page_index][1]

            # Preserve internal line breaks for commands and configuration examples.
            units.append((first_page, last_page, document[start:end]))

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

    return chunks
