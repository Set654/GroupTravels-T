import asyncio
import unittest
from unittest.mock import patch

import httpx
from starlette.requests import Request

from ocr_app.api import ROUTE,create_app
from ocr_app.settings import Settings
from ocr_app.uploads import ReceiptParser,read_receipt
from tests.test_api import KEY,HEADERS,FakeBackend,FastImageProcessor


def scope_for(request):
    return {'type':'http','asgi':{'version':'3.0'},'http_version':'1.1','method':'POST',
            'scheme':'http','path':ROUTE,'raw_path':ROUTE.encode(),'root_path':'',
            'query_string':b'','headers':[(name.lower(),value) for name,value in request.headers.raw],
            'client':('127.0.0.1',1),'server':('test',80)}


class BoundaryTests(unittest.IsolatedAsyncioTestCase):
    async def test_invalid_key_does_not_read_body(self):
        backend=FakeBackend()
        app=create_app(Settings(KEY),backend,FastImageProcessor())
        request=httpx.Request('POST','http://test'+ROUTE,headers={'X-Internal-Api-Key':'wrong'})
        messages=[]
        async def receive():
            raise AssertionError('Unauthorized request body was read')
        async def send(message):
            messages.append(message)
        await app(scope_for(request),receive,send)
        self.assertEqual(messages[0]['status'],401)
        self.assertEqual(backend.calls,0)

    async def test_disconnect_cancels_recognition_and_releases_gate(self):
        backend=FakeBackend();backend.release=asyncio.Event()
        app=create_app(Settings(KEY),backend,FastImageProcessor())
        request=httpx.Request('POST','http://test'+ROUTE,headers=HEADERS,files={'file':('x.png',b'test','image/png')})
        body=request.read();sent=False;messages=[]
        async def receive():
            nonlocal sent
            if not sent:
                sent=True
                return {'type':'http.request','body':body,'more_body':False}
            await backend.started.wait()
            return {'type':'http.disconnect'}
        async def send(message):
            messages.append(message)
        await asyncio.wait_for(app(scope_for(request),receive,send),2)
        self.assertEqual(backend.aborts,1)
        self.assertEqual(messages,[])
        backend.release.set()
        async with httpx.AsyncClient(transport=httpx.ASGITransport(app=app),base_url='http://test') as client:
            self.assertEqual((await client.post(ROUTE,headers=HEADERS,files={'file':('x.png',b'test','image/png')})).status_code,200)

    async def test_cancelled_multipart_closes_spooled_file(self):
        created=[]
        class TrackedParser(ReceiptParser):
            def __init__(self,*args):
                super().__init__(*args);created.append(self)
        request=httpx.Request('POST','http://test'+ROUTE,headers=HEADERS,files={'file':('x.png',b'x'*(2*1024*1024),'image/png')})
        body=request.read();sent=False
        async def receive():
            nonlocal sent
            if not sent:
                sent=True
                return {'type':'http.request','body':body[:1500000],'more_body':True}
            raise asyncio.CancelledError()
        with patch('ocr_app.uploads.ReceiptParser',TrackedParser):
            with self.assertRaises(asyncio.CancelledError):
                await read_receipt(Request(scope_for(request),receive))
        self.assertTrue(created[0]._files_to_close_on_error)
        self.assertTrue(all(file.closed for file in created[0]._files_to_close_on_error))


class ConfigurationTests(unittest.TestCase):
    def test_invalid_key_and_timeout_fail_early(self):
        for key in ['', 'short', 'x '*40, '\u043a'*40]:
            with self.subTest(case='invalid-key'):
                with self.assertRaises(ValueError):
                    Settings(key)
        for seconds in [0,-1,50.1,float('nan'),float('inf')]:
            with self.subTest(case='invalid-timeout'):
                with self.assertRaises(ValueError):
                    Settings(KEY,timeout_seconds=seconds)

    def test_openapi_describes_independent_amount_and_currency(self):
        import json
        from ocr_app.settings import ROOT
        current=json.loads((ROOT/'docs/openapi.json').read_text(encoding='utf-8'))
        self.assertEqual(set(current['paths'][ROUTE]['post']['responses']),{'200','400','401','413','415','422','503','504'})
        schema=current['components']['schemas']['ReceiptSuggestion']
        self.assertNotIn('allOf',schema)
        self.assertNotIn('enum',schema['properties']['currency']['anyOf'][0])
        self.assertNotIn('OCR_UNSUPPORTED_CURRENCY',current['components']['schemas']['OcrError']['properties']['code']['enum'])
        from ocr_app.normalization import normalize
        examples=current['paths'][ROUTE]['post']['responses']['200']['content']['application/json']['examples']
        for example in examples.values():
            with self.subTest(example=example['summary']):
                value=example['value']
                normalized=json.loads(normalize(json.dumps(value)).json_bytes())
                self.assertEqual(normalized,value)
        self.assertIsNone(examples['unknownCurrency']['value']['currency'])
        self.assertGreater(examples['unknownCurrency']['value']['suggestedAmount'],0)
