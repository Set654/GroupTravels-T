import asyncio
from dataclasses import replace
import json
from pathlib import Path
import tempfile
import unittest

import httpx

from ocr_app.api import ROUTE, create_app
from ocr_app.proxyapi import ProxyApiRuntime
from ocr_app.settings import Settings
from tests.test_api import KEY, HEADERS, VALID, FastImageProcessor


def reply(text=VALID, finish='stop'):
    return {'choices': [{'finish_reason': finish, 'message': {'content': text}}],
            'usage': {'prompt_tokens': 100, 'completion_tokens': 200, 'cost_rub': 0.013}}


class MockRuntime(ProxyApiRuntime):
    def __init__(self, settings, handler):
        super().__init__(settings)
        self.handler = handler

    def _client(self):
        return httpx.AsyncClient(transport=httpx.MockTransport(self.handler),
                                 follow_redirects=False)


class ProxyRuntimeTests(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.settings = Settings(KEY, proxyapi_api_key='fake-provider-key',
                                 runtime_directory=Path(self.temp.name))
        self.requests = []
        self.mode = 'ok'
        self.started = asyncio.Event()
        self.release = asyncio.Event()

        async def handler(request):
            self.requests.append(request)
            if self.mode == 'wait':
                self.started.set()
                await self.release.wait()
            if isinstance(self.mode, int):
                return httpx.Response(self.mode, headers={'location': 'https://other.invalid'})
            if self.mode == 'length':
                return httpx.Response(200, json=reply('{"currency":', 'length'))
            if self.mode == 'malformed':
                return httpx.Response(200, content=b'not JSON')
            if self.mode == 'foreign':
                return httpx.Response(200, json=reply(VALID.replace('RUB', 'USD')))
            if self.mode == 'unknown':
                return httpx.Response(200, json=reply(VALID.replace('"RUB"', 'null')))
            if self.mode == 'disconnect':
                raise httpx.ReadError('private provider error', request=request)
            return httpx.Response(200, json=reply())

        self.runtime = MockRuntime(self.settings, handler)
        self.app = create_app(self.settings, self.runtime, FastImageProcessor())
        self.lifespan = self.app.router.lifespan_context(self.app)
        await self.lifespan.__aenter__()
        self.client = httpx.AsyncClient(transport=httpx.ASGITransport(app=self.app), base_url='http://test')

    async def asyncTearDown(self):
        await self.client.aclose()
        await self.lifespan.__aexit__(None, None, None)
        self.assertFalse(self.runtime.ready)
        self.temp.cleanup()

    async def search(self):
        return await self.client.post(ROUTE, headers=HEADERS,
                                      files={'file': ('receipt.png', b'image', 'image/png')})

    async def test_real_route_uses_provider_key_and_increased_budget(self):
        response = await self.search()
        self.assertEqual(response.status_code, 200)
        self.assertEqual(response.json()['suggestedAmount'], 3450)
        request = self.requests[0]
        self.assertEqual(request.headers['authorization'], 'Bearer fake-provider-key')
        self.assertNotIn(KEY, request.content.decode())
        self.assertNotIn('x-internal-api-key', request.headers)
        self.assertEqual(json.loads(request.content)['max_completion_tokens'], 8192)
        self.assertEqual(self.runtime.last_usage['costRub'], 0.013)

    async def test_provider_errors_keep_agreed_status_and_safe_format(self):
        for status in [302, 400, 401, 403, 402, 429, 500, 503, 504]:
            with self.subTest(status=status):
                self.mode = status
                before = len(self.requests)
                response = await self.search()
                self.assertEqual(response.status_code, 504 if status == 504 else 503)
                self.assertEqual(set(response.json()), {'code', 'message'})
                self.assertEqual(len(self.requests), before+1)

    async def test_invalid_and_truncated_provider_responses_are_rejected(self):
        for mode in ['length', 'malformed']:
            self.mode = mode
            response = await self.search()
            self.assertEqual(response.status_code, 422)
            self.assertEqual(response.json()['code'], 'RECEIPT_NOT_RECOGNIZED')

    async def test_amount_is_kept_for_foreign_or_unknown_currency(self):
        for mode, currency in [('foreign', 'USD'), ('unknown', None)]:
            with self.subTest(mode=mode):
                self.mode = mode
                response = await self.search()
                self.assertEqual(response.status_code, 200)
                self.assertEqual(response.json()['currency'], currency)
                self.assertEqual(response.json()['suggestedAmount'], 3450)

    async def test_one_request_without_queue(self):
        self.mode = 'wait'
        first = asyncio.create_task(self.search())
        try:
            await asyncio.wait_for(self.started.wait(), 2)
            second = await self.search()
            self.assertEqual(second.status_code, 503)
            self.assertEqual(len(self.requests), 1)
        finally:
            self.release.set()
            await first

    async def test_total_timeout_releases_slot_and_restores_client(self):
        self.mode = 'wait'
        previous = self.runtime.client
        # Leave room for Windows scheduling; the provider remains blocked indefinitely.
        app = create_app(replace(self.settings, timeout_seconds=0.2),
                         self.runtime, FastImageProcessor())
        async with httpx.AsyncClient(transport=httpx.ASGITransport(app=app), base_url='http://test') as client:
            response = await client.post(ROUTE, headers=HEADERS,
                                         files={'file': ('receipt.png', b'image', 'image/png')})
            self.assertEqual(response.status_code, 504)
            self.assertEqual(response.json()['code'], 'OCR_TIMEOUT')
            self.assertTrue(self.started.is_set())
            self.assertTrue(previous.is_closed)
            self.assertTrue(self.runtime.ready)
            self.mode = 'ok'
            self.assertEqual((await client.post(ROUTE, headers=HEADERS,
                files={'file': ('receipt.png', b'image', 'image/png')})).status_code, 200)

    async def test_total_timeout_includes_provider_response_body(self):
        class SlowBody(httpx.AsyncByteStream):
            closed = False
            async def __aiter__(self):
                yield b'{'
                await asyncio.sleep(10)
            async def aclose(self):
                self.closed = True
        stream = SlowBody()
        self.runtime.handler = lambda request: httpx.Response(200, stream=stream)
        await self.runtime.abort()
        app = create_app(replace(self.settings, timeout_seconds=0.2),
                         self.runtime, FastImageProcessor())
        async with httpx.AsyncClient(transport=httpx.ASGITransport(app=app), base_url='http://test') as client:
            response = await client.post(ROUTE, headers=HEADERS,
                                         files={'file': ('receipt.png', b'image', 'image/png')})
            self.assertEqual(response.status_code, 504)
        self.assertTrue(stream.closed)

    async def test_missing_provider_key_fails_before_network(self):
        runtime = ProxyApiRuntime(replace(self.settings, proxyapi_api_key=''))
        with self.assertRaises(ValueError):
            await runtime.start()
        self.assertFalse(runtime.ready)
        self.assertNotIn('fake-provider-key', repr(self.settings))

    async def test_default_factory_selects_proxyapi_without_model_files(self):
        app = create_app(self.settings)
        self.assertIsInstance(app.state.backend, ProxyApiRuntime)
        self.assertFalse(app.state.backend.ready)

    async def test_second_api_owner_is_rejected(self):
        second = ProxyApiRuntime(self.settings)
        with self.assertRaises(RuntimeError):
            await second.start()
        self.assertFalse(second.ready)

    async def test_connection_failure_is_503_and_next_request_works(self):
        self.mode = 'disconnect'
        response = await self.search()
        self.assertEqual(response.status_code, 503)
        self.assertNotIn('private provider error', response.text)
        self.mode = 'ok'
        self.assertEqual((await self.search()).status_code, 200)
