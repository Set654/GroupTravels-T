import asyncio
from dataclasses import replace
from io import BytesIO
import json
import unittest

import httpx
from PIL import Image

from ocr_app.api import ROUTE, create_app
from ocr_app.settings import MAX_BODY_BYTES, MAX_FILE_BYTES, Settings

KEY = 'local-test-key-' + 'a' * 40
HEADERS = {'X-Internal-Api-Key': KEY}
VALID = '{"suggestedAmount":3450.00,"suggestedTitle":"Cafe","suggestedCategory":"Food","currency":"RUB"}'


def image_bytes(format='PNG', size=(40, 60)):
    stream = BytesIO()
    Image.new('RGB', size, 'white').save(stream, format=format)
    return stream.getvalue()


class FakeBackend:
    def __init__(self):
        self.ready = True
        self.text = VALID
        self.started = asyncio.Event()
        self.release = None
        self.calls = 0
        self.aborts = 0
        self.closed = False

    async def start(self):
        pass

    async def close(self):
        self.closed = True

    async def abort(self):
        self.aborts += 1

    async def recognize(self, data):
        self.calls += 1
        self.started.set()
        if self.release is not None:
            await self.release.wait()
        return self.text


class FastImageProcessor:
    async def prepare(self, data, media):
        return b'test-image'


class ApiTests(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self):
        self.backend = FakeBackend()
        self.app = create_app(Settings(KEY), self.backend, FastImageProcessor())
        self.lifespan = self.app.router.lifespan_context(self.app)
        await self.lifespan.__aenter__()
        self.client = httpx.AsyncClient(transport=httpx.ASGITransport(app=self.app), base_url='http://test')

    async def asyncTearDown(self):
        await self.client.aclose()
        await self.lifespan.__aexit__(None, None, None)

    async def post(self, **kwargs):
        headers = kwargs.pop('headers', HEADERS)
        files = kwargs.pop('files', {'file': ('receipt.png', image_bytes(), 'image/png')})
        return await self.client.post(ROUTE, headers=headers, files=files, **kwargs)

    def assert_error(self, response, status, code):
        self.assertEqual(response.status_code, status, response.text)
        self.assertEqual(set(response.json()), {'code', 'message'})
        self.assertEqual(response.json()['code'], code)
        self.assertEqual(response.headers['cache-control'], 'no-store')

    async def test_success_and_required_fields(self):
        response = await self.post()
        self.assertEqual(response.status_code, 200, response.text)
        self.assertEqual(response.json(), json.loads(VALID))
        self.assertIn('"suggestedAmount":3450.00', response.text)
        self.assertEqual(response.headers['cache-control'], 'no-store')

    async def test_authentication(self):
        for headers in [{}, {'X-Internal-Api-Key': 'wrong'}, [('X-Internal-Api-Key', KEY), ('X-Internal-Api-Key', KEY)]]:
            with self.subTest(headers_type=type(headers).__name__):
                self.assert_error(await self.post(headers=headers), 401, 'UNAUTHORIZED')
        self.assertEqual(self.backend.calls, 0)

    async def test_unknown_currency_preserves_amount(self):
        self.backend.text = VALID.replace('"RUB"', 'null')
        response = await self.post()
        self.assertEqual(response.status_code, 200)
        self.assertIsNone(response.json()['currency'])
        self.assertEqual(response.json()['suggestedAmount'], 3450)

    async def test_foreign_currency(self):
        self.backend.text = VALID.replace('RUB', 'USD')
        response = await self.post()
        self.assertEqual(response.status_code, 200)
        self.assertEqual(response.json()['currency'], 'USD')
        self.assertEqual(response.json()['suggestedAmount'], 3450)

    async def test_amount_without_title_or_currency_is_useful(self):
        self.backend.text = VALID.replace('"RUB"', 'null').replace('"Cafe"', 'null')
        response = await self.post()
        self.assertEqual(response.status_code, 200)
        self.assertEqual(response.json(), {'suggestedAmount': 3450,
                         'suggestedTitle': None, 'suggestedCategory': 'Food', 'currency': None})

    async def test_unrecognized_and_malformed_model_output(self):
        for text in ['{}', '{', VALID[:-1], VALID.replace('3450.00', '-1'), VALID.replace('3450.00', 'true'), VALID.replace('3450.00', 'NaN')]:
            with self.subTest(model_shape=text[:5]):
                self.backend.text = text
                self.assert_error(await self.post(), 422, 'RECEIPT_NOT_RECOGNIZED')
        self.backend.text = '{"suggestedAmount":null,"suggestedTitle":null,"suggestedCategory":"Other","currency":null}'
        self.assert_error(await self.post(), 422, 'RECEIPT_NOT_RECOGNIZED')

    async def test_unknown_category_becomes_other(self):
        self.backend.text = VALID.replace('Food', 'UnknownCategory')
        self.assertEqual((await self.post()).json()['suggestedCategory'], 'Other')

    async def test_missing_empty_wrong_or_multiple_files(self):
        for files in [
            {'file': ('receipt.png', b'', 'image/png')},
            {'other': ('receipt.png', image_bytes(), 'image/png')},
            [('file', ('a.png', b'a', 'image/png')), ('file', ('b.png', b'b', 'image/png'))],
            {'file': (None, 'not a file')},
        ]:
            with self.subTest(parts_type=type(files).__name__):
                self.assert_error(await self.post(files=files), 400, 'INVALID_RECEIPT_FILE')

    async def test_wrong_envelope_and_missing_boundary(self):
        response = await self.client.post(ROUTE, headers=HEADERS, json={})
        self.assert_error(response, 400, 'INVALID_RECEIPT_FILE')
        response = await self.client.post(ROUTE, headers={**HEADERS, 'Content-Type': 'multipart/form-data'}, content=b'abc')
        self.assert_error(response, 400, 'INVALID_RECEIPT_FILE')

    async def test_file_size_boundary(self):
        self.assertEqual((await self.post(files={'file': ('a.png', b'x' * MAX_FILE_BYTES, 'image/png')})).status_code, 200)
        self.assert_error(await self.post(files={'file': ('a.png', b'x' * (MAX_FILE_BYTES + 1), 'image/png')}), 413, 'RECEIPT_TOO_LARGE')

    async def test_body_limit_without_content_length(self):
        async def chunks():
            yield b'x' * (MAX_BODY_BYTES + 1)
        response = await self.client.post(ROUTE, headers={**HEADERS, 'Content-Type':'multipart/form-data; boundary=example'}, content=chunks())
        self.assert_error(response, 413, 'RECEIPT_TOO_LARGE')

    async def test_busy_without_queue_and_release_after_success(self):
        self.backend.release = asyncio.Event()
        first = asyncio.create_task(self.post())
        await asyncio.wait_for(self.backend.started.wait(), 2)
        self.assert_error(await self.post(), 503, 'OCR_SERVICE_UNAVAILABLE')
        self.backend.release.set()
        self.assertEqual((await first).status_code, 200)
        self.assertEqual((await self.post()).status_code, 200)

    async def test_unavailable_model(self):
        self.backend.ready = False
        self.assert_error(await self.post(), 503, 'OCR_SERVICE_UNAVAILABLE')

    async def test_timeout_aborts_backend_and_releases_gate(self):
        app = create_app(replace(Settings(KEY), timeout_seconds=0.05), self.backend, FastImageProcessor())
        self.backend.release = asyncio.Event()
        async with httpx.AsyncClient(transport=httpx.ASGITransport(app=app), base_url='http://test') as client:
            response = await client.post(ROUTE, headers=HEADERS, files={'file': ('x.png', b'x', 'image/png')})
            self.assert_error(response, 504, 'OCR_TIMEOUT')
            self.assertEqual(self.backend.aborts, 1)
            self.backend.release.set()
            self.assertEqual((await client.post(ROUTE, headers=HEADERS, files={'file': ('x.png', b'x', 'image/png')})).status_code, 200)

    async def test_actual_image_decoder_rejects_spoofed_file(self):
        app = create_app(Settings(KEY), self.backend)
        async with httpx.AsyncClient(transport=httpx.ASGITransport(app=app), base_url='http://test') as client:
            for content, mime, status, code in [(b'not an image', 'image/jpeg', 400, 'INVALID_RECEIPT_FILE'), (image_bytes('GIF'), 'image/gif', 415, 'UNSUPPORTED_RECEIPT_TYPE')]:
                response = await client.post(ROUTE, headers=HEADERS, files={'file': ('receipt.jpg', content, mime)})
                self.assert_error(response, status, code)
            for format, mime in [('PNG','image/png'), ('JPEG','image/jpeg')]:
                response = await client.post(ROUTE, headers=HEADERS, files={'file': ('untrusted-name.bin', image_bytes(format), mime)})
                self.assertEqual(response.status_code, 200, response.text)

    async def test_health_is_liveness_and_openapi_has_agreed_operation(self):
        self.assertEqual((await self.client.get('/health')).json(), {'status': 'ok'})
        spec = (await self.client.get('/openapi.json')).json()
        self.assertEqual(spec['paths'][ROUTE]['post']['security'], [{'InternalApiKey': []}])
