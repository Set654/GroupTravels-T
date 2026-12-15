"""Запуск ограниченного жизненным циклом процесса проверки изображения."""
import asyncio
import json
import os
import subprocess
import sys

from .errors import OcrError
from .settings import ROOT


async def kill_process(process):
    if process is not None and process.returncode is None:
        try:
            process.kill()
        except ProcessLookupError:
            pass
        await process.wait()


class ImageProcessor:
    async def prepare(self, data, media_type):
        environment = dict(os.environ)
        environment.pop('INTERNAL_API_KEY', None)
        environment.pop('PROXYAPI_API_KEY', None)
        process = await asyncio.create_subprocess_exec(
            sys.executable, '-m', 'ocr_app.image_worker', media_type,
            stdin=asyncio.subprocess.PIPE, stdout=asyncio.subprocess.PIPE,
            stderr=asyncio.subprocess.DEVNULL, cwd=ROOT, env=environment,
            creationflags=subprocess.CREATE_NO_WINDOW if os.name == 'nt' else 0,
        )
        try:
            stdout, _ = await process.communicate(data)
            if process.returncode != 0:
                raise OcrError('INVALID_RECEIPT_FILE')
            header, separator, body = stdout.partition(b'\n')
            if not separator or len(header) > 512:
                raise OcrError('INVALID_RECEIPT_FILE')
            result = json.loads(header)
            if 'error' in result:
                code = result['error']
                if code not in {'INVALID_RECEIPT_FILE', 'RECEIPT_TOO_LARGE', 'UNSUPPORTED_RECEIPT_TYPE'}:
                    code = 'INVALID_RECEIPT_FILE'
                raise OcrError(code)
            if result != {'ok': True} or not body or len(body) > 8 * 1024 * 1024:
                raise OcrError('INVALID_RECEIPT_FILE')
            return body
        finally:
            await kill_process(process)
