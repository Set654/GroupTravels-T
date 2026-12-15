"""FastAPI-граница: ключ → лимиты → изображение → модель → черновик расхода."""
import asyncio
from contextlib import asynccontextmanager
import hmac
import json
import logging

from fastapi import FastAPI, Request
from fastapi.responses import JSONResponse, Response
from starlette.requests import ClientDisconnect

from .errors import OcrError
from .images import ImageProcessor
from .normalization import normalize
from .proxyapi import ProxyApiRuntime
from .settings import MAX_BODY_BYTES, ROOT, Settings
from .uploads import read_receipt

logger = logging.getLogger(__name__)
ROUTE = '/internal/ocr/recognize'


def error_response(code):
    error = OcrError(code)
    return JSONResponse({'code': error.code, 'message': error.message}, status_code=error.status,
                        headers={'Cache-Control': 'no-store'})


class InternalBoundary:
    def __init__(self, app, settings, backend):
        self.app, self.settings, self.backend = app, settings, backend
        self.busy = False

    async def __call__(self, scope, receive, send):
        if scope['type'] != 'http':
            return await self.app(scope, receive, send)
        headers = scope.get('headers', [])
        if scope['path'].startswith('/internal/'):
            keys = [value for name, value in headers if name.lower() == b'x-internal-api-key']
            if len(keys) != 1 or not hmac.compare_digest(keys[0], self.settings.internal_api_key.encode('ascii')):
                return await error_response('UNAUTHORIZED')(scope, receive, send)
        if scope['path'] != ROUTE or scope['method'] != 'POST':
            return await self.app(scope, receive, send)
        if self.busy or not self.backend.ready:
            return await error_response('OCR_SERVICE_UNAVAILABLE')(scope, receive, send)

        # No await between checking and acquiring: one event loop, one API worker.
        self.busy = True
        response_started = False
        size = 0

        async def bounded_receive():
            nonlocal size
            message = await receive()
            if message['type'] == 'http.request':
                size += len(message.get('body', b''))
                if size > MAX_BODY_BYTES:
                    raise OcrError('RECEIPT_TOO_LARGE')
            return message

        async def private_send(message):
            nonlocal response_started
            if message['type'] == 'http.response.start':
                response_started = True
                message['headers'] = [(k, v) for k, v in message.get('headers', []) if k.lower() != b'cache-control']
                message['headers'].append((b'cache-control', b'no-store'))
            await send(message)

        try:
            lengths = [value for name, value in headers if name.lower() == b'content-length']
            if lengths and (len(lengths) != 1 or len(lengths[0]) > 12 or not lengths[0].isdigit()):
                raise OcrError('INVALID_RECEIPT_FILE')
            if lengths and int(lengths[0]) > MAX_BODY_BYTES:
                raise OcrError('RECEIPT_TOO_LARGE')
            types = [value for name, value in headers if name.lower() == b'content-type']
            if len(types) != 1 or types[0].split(b';', 1)[0].strip().lower() != b'multipart/form-data':
                raise OcrError('INVALID_RECEIPT_FILE')
            if scope.get('query_string'):
                raise OcrError('INVALID_RECEIPT_FILE')
            async with asyncio.timeout(self.settings.timeout_seconds):
                await self.app(scope, bounded_receive, private_send)
        except TimeoutError:
            await self.backend.abort()
            if not response_started:
                await error_response('OCR_TIMEOUT')(scope, receive, send)
        except ClientDisconnect:
            await self.backend.abort()
        except asyncio.CancelledError:
            await self.backend.abort()
            raise
        except OcrError as exc:
            if not response_started:
                await error_response(exc.code)(scope, receive, send)
        except Exception as exc:
            logger.error('OCR request failed: %s', type(exc).__name__)
            await self.backend.abort()
            if not response_started:
                await error_response('OCR_SERVICE_UNAVAILABLE')(scope, receive, send)
        finally:
            self.busy = False


async def until_disconnect(operation, receive):
    async def watch():
        while True:
            if (await receive())['type'] == 'http.disconnect':
                return
    task = asyncio.create_task(operation)
    disconnected = asyncio.create_task(watch())
    try:
        done, _ = await asyncio.wait({task, disconnected}, return_when=asyncio.FIRST_COMPLETED)
        if disconnected in done:
            raise ClientDisconnect()
        return await task
    finally:
        for pending in [task, disconnected]:
            if not pending.done():
                pending.cancel()
        await asyncio.gather(task, disconnected, return_exceptions=True)


def create_app(settings=None, backend=None, image_processor=None):
    settings = settings if settings is not None else Settings.from_env()
    if backend is None:
        backend = ProxyApiRuntime(settings)
    image_processor = image_processor if image_processor is not None else ImageProcessor()

    @asynccontextmanager
    async def lifespan(app):
        await backend.start()
        try:
            yield
        finally:
            await backend.close()

    app = FastAPI(title='T-Travel OCR Internal API', version='1.0.0', lifespan=lifespan,
                  redirect_slashes=False)
    app.state.settings, app.state.backend = settings, backend
    app.add_middleware(InternalBoundary, settings=settings, backend=backend)

    @app.get('/health', include_in_schema=False)
    async def health():
        return {'status': 'ok'}  # Liveness only, not an end-to-end OCR check.

    @app.post(ROUTE, response_class=Response)
    async def recognize(request: Request):
        data, media = await read_receipt(request)

        async def process():
            image = await image_processor.prepare(data, media)
            text = await backend.recognize(image)
            return normalize(text)

        result = await until_disconnect(process(), request.receive)
        return Response(result.json_bytes(), media_type='application/json', headers={'Cache-Control': 'no-store'})

    def openapi():
        # Keep the agreed request/response contract, not FastAPI's automatic 422 detail.
        return json.loads((ROOT/'docs/openapi.json').read_text(encoding='utf-8'))

    app.openapi = openapi
    return app
