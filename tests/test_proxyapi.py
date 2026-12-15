import json
import unittest

import httpx

from scripts.test_proxyapi import MODEL, build_payload, send_request


class ProxyApiTests(unittest.IsolatedAsyncioTestCase):
    def test_payload_contains_image_contract_and_output_limit(self):
        payload = build_payload(b'image')
        self.assertEqual(payload['model'], MODEL)
        self.assertEqual(payload['max_completion_tokens'], 8192)
        self.assertFalse(payload['stream'])
        parts = payload['messages'][1]['content']
        self.assertTrue(parts[1]['image_url']['url'].startswith('data:image/jpeg;base64,'))
        schema = payload['response_format']['json_schema']
        self.assertTrue(schema['strict'])
        self.assertEqual(len(schema['schema']['required']), 4)

    async def request(self, status=200, *, text=None, finish='stop', raw=None, headers=None):
        calls = []
        text = text or '{"suggestedAmount":100.25,"suggestedTitle":"Shop","suggestedCategory":"Food","currency":"RUB"}'
        def handler(request):
            calls.append(request)
            if raw is not None:
                return httpx.Response(status, content=raw, headers=headers)
            return httpx.Response(status, headers=headers, json={
                'choices': [{'finish_reason': finish, 'message': {'content': text}}],
                'usage': {'prompt_tokens': 2000, 'completion_tokens': 300, 'cost_rub': 0.038},
            })
        async with httpx.AsyncClient(transport=httpx.MockTransport(handler), follow_redirects=False) as client:
            report = await send_request(client, build_payload(b'image'), 'fake-provider-key')
        self.assertEqual(len(calls), 1)
        return report

    async def test_success_reports_usage_and_billed_cost(self):
        report = await self.request()
        self.assertTrue(report['contractAccepted'])
        self.assertEqual(report['costRub'], 0.038)
        self.assertEqual(report['usage']['prompt_tokens'], 2000)
        self.assertEqual(report['suggestion']['suggestedAmount'], 100.25)

    async def test_paid_errors_and_redirects_are_not_retried_or_logged(self):
        for status in [302, 400, 401, 402, 429, 503]:
            with self.subTest(status=status):
                report = await self.request(status, raw=b'private provider error',
                                            headers={'location': 'https://other.invalid'})
                self.assertEqual(report['error'], 'PROVIDER_HTTP_ERROR')
                self.assertNotIn('private provider error', json.dumps(report))

    async def test_truncated_output_is_not_accepted(self):
        report = await self.request(finish='length')
        self.assertEqual(report['error'], 'INCOMPLETE_MODEL_RESPONSE')
        self.assertNotIn('suggestion', report)

    async def test_readable_amount_is_kept_for_foreign_or_unknown_currency(self):
        for currency in ['"USD"', 'null']:
            with self.subTest(currency=currency):
                text = '{"suggestedAmount":100,"suggestedTitle":"Shop","suggestedCategory":"Food","currency":'+currency+'}'
                report = await self.request(text=text)
                self.assertTrue(report['contractAccepted'])
                self.assertEqual(report['suggestion']['suggestedAmount'], 100)
                self.assertEqual(report['suggestion']['currency'], json.loads(currency))

    async def test_malformed_provider_json_is_rejected(self):
        report = await self.request(raw=b'not JSON')
        self.assertEqual(report['error'], 'INVALID_PROVIDER_RESPONSE')
