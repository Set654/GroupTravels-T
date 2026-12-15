"""Один multipart-файл; временные файлы закрываются и при отмене парсинга."""
from starlette.datastructures import UploadFile
from starlette.formparsers import MultiPartException, MultiPartParser

from .errors import OcrError
from .settings import MAX_FILE_BYTES


class ReceiptParser(MultiPartParser):
    def __init__(self, headers, stream):
        super().__init__(headers, stream, max_files=1, max_fields=0, max_part_size=1024)
        self.received_file_bytes = 0

    def on_part_data(self, data, start, end):
        if self._current_part.file is not None:
            self.received_file_bytes += end - start
            if self.received_file_bytes > MAX_FILE_BYTES:
                raise OcrError('RECEIPT_TOO_LARGE')
        super().on_part_data(data, start, end)

    def close_files(self):
        # Starlette's pinned parser normally closes these only for MultiPartException.
        # Timeouts, disconnects and our byte limit must close them as well.
        for file in self._files_to_close_on_error:
            file.close()


async def read_receipt(request):
    parser = ReceiptParser(request.headers, request.stream())
    try:
        form = await parser.parse()
        parts = list(form.multi_items())
        if len(parts) != 1 or parts[0][0] != 'file' or not isinstance(parts[0][1], UploadFile):
            raise OcrError('INVALID_RECEIPT_FILE')
        upload = parts[0][1]
        data = await upload.read(MAX_FILE_BYTES + 1)
        if len(data) > MAX_FILE_BYTES:
            raise OcrError('RECEIPT_TOO_LARGE')
        if not data:
            raise OcrError('INVALID_RECEIPT_FILE')
        return data, upload.content_type or 'application/octet-stream'
    except (MultiPartException, ValueError, UnicodeError):
        raise OcrError('INVALID_RECEIPT_FILE') from None
    finally:
        parser.close_files()
