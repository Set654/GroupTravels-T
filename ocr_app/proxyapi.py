"""ProxyAPI client. HTTP contract and currency rules remain in the application."""
import base64
import json

import httpx

from .errors import OcrError
from .normalization import normalize
from .process_lock import RuntimeLock
from .settings import MAX_MODEL_RESPONSE_BYTES, ROOT

ENDPOINT = 'https://api.proxyapi.ru/v1/chat/completions'
MODEL = 'qwen/qwen4-35b-a3b'
RECEIPT_PROMPT = '''Read this printed receipt and return only the four JSON fields requested by the schema.
Extract the payable total independently of currency. Always return a readable total, including when currency is unknown or is not RUB. A missing currency must never cause a readable amount to be null. English text does not imply USD and Russian text does not imply RUB. Do not invent a currency.
suggestedAmount: the final payable total after discounts and rounding, not subtotal, tax, cash received, change, an item price, or a card balance. Use a positive JSON number with at most two decimal places, or null if unreadable.
suggestedTitle: the printed shop or seller name in its original language, at most 500 characters. Do not use the cashier, city, bank or payment terminal brand as the seller. Return null if unreadable.
suggestedCategory: Food for groceries/restaurants, Transport for travel/transport, House for accommodation/household, Leisure for entertainment, otherwise Other. Use a specific category only if supported by what was purchased; otherwise Other. Never null.
currency: identify the ISO currency code from printed currency names, symbols or codes, otherwise null. Preserve a recognized non-RUB code. Never convert the amount or assume RUB when currency is unknown.
Do not extract dates or list purchased items. Do not explain your answer, copy these instructions, invent missing values, or repeat text. Unknown values must be JSON null, not the string "null".
'''


def build_payload(image, *, model=MODEL, max_completion_tokens=8192):
    return {
        'model': model,
        'messages': [
            {'role': 'system', 'content': 'Read the printed receipt. Return only the requested JSON.'},
            {'role': 'user', 'content': [
                {'type': 'text', 'text': RECEIPT_PROMPT},
                {'type': 'image_url', 'image_url': {
                    'url': 'data:image/jpeg;base64,'+base64.b64encode(image).decode('ascii'),
                }},
            ]},
        ],
        'response_format': {'type': 'json_schema', 'json_schema': {
            'name': 'receipt', 'strict': True,
            'schema': json.loads((ROOT/'assets/receipt.schema.json').read_text(encoding='utf-8')),
        }},
        'max_completion_tokens': max_completion_tokens,
        'stream': False,
    }


async def send_request(client, payload, key):
    """One request, bounded body, no provider error text in reports/logs."""
    async with client.stream('POST', ENDPOINT, json=payload,
                             headers={'Authorization': 'Bearer '+key}) as response:
        report = {'httpStatus': response.status_code}
        if response.status_code != 200:
            report['error'] = 'PROVIDER_HTTP_ERROR'
            return report
        body = bytearray()
        async for chunk in response.aiter_bytes():
            if len(body)+len(chunk) > MAX_MODEL_RESPONSE_BYTES:
                report['error'] = 'PROVIDER_RESPONSE_TOO_LARGE'
                return report
            body.extend(chunk)
        try:
            reply = json.loads(body)
            usage = reply.get('usage')
            if not isinstance(usage, dict):
                usage = {}
            report['usage'] = {name: usage[name] for name in (
                'prompt_tokens', 'completion_tokens', 'total_tokens',
                'prompt_tokens_details', 'completion_tokens_details', 'cost_rub',
            ) if name in usage}
            report['costRub'] = usage.get('cost_rub', response.headers.get('x-cost-rub'))
            choice = reply['choices'][0]
            report['finishReason'] = choice.get('finish_reason')
            text = choice['message']['content']
            if not isinstance(text, str):
                raise ValueError('Missing text')
            report['modelText'] = text
            if choice.get('finish_reason') != 'stop':
                report['error'] = 'INCOMPLETE_MODEL_RESPONSE'
                return report
            try:
                report['suggestion'] = json.loads(normalize(text).json_bytes())
                report['contractAccepted'] = True
            except OcrError as exc:
                report['contractAccepted'] = False
                report['contractError'] = exc.code
            return report
        except (ValueError, KeyError, TypeError, IndexError, AttributeError, RecursionError):
            report['error'] = 'INVALID_PROVIDER_RESPONSE'
            return report


class ProxyApiRuntime:
    def __init__(self, settings):
        self.settings = settings
        self.client = None
        self.last_usage = {}
        self._lock = RuntimeLock(settings.runtime_directory/'proxyapi.lock')

    @property
    def ready(self):
        # Local client readiness; does not claim that a provider request will succeed.
        return self.client is not None and not self.client.is_closed

    def _client(self):
        return httpx.AsyncClient(trust_env=False, follow_redirects=False,
                                 timeout=httpx.Timeout(self.settings.timeout_seconds, connect=3))

    async def start(self):
        key = self.settings.proxyapi_api_key
        if not key or not key.isascii() or any(not 33 <= ord(c) <= 126 for c in key):
            raise ValueError('Set a valid PROXYAPI_API_KEY in OCR_API/.env')
        self._lock.acquire()
        try:
            self.client = self._client()
        except BaseException:
            self._lock.release()
            raise

    async def close(self):
        try:
            if self.client is not None:
                await self.client.aclose()
        finally:
            self.client = None
            self._lock.release()

    async def abort(self):
        # Closing the connection cannot cancel computation already running at the provider.
        if self.client is not None:
            await self.client.aclose()
            self.client = self._client()

    async def recognize(self, image):
        if not self.ready:
            raise OcrError('OCR_SERVICE_UNAVAILABLE')
        self.last_usage = {}
        payload = build_payload(image, model=self.settings.proxyapi_model,
                                max_completion_tokens=self.settings.max_completion_tokens)
        try:
            report = await send_request(self.client, payload, self.settings.proxyapi_api_key)
        except httpx.TimeoutException:
            raise OcrError('OCR_TIMEOUT') from None
        except httpx.HTTPError:
            raise OcrError('OCR_SERVICE_UNAVAILABLE') from None
        self.last_usage = {k: report[k] for k in ['usage', 'costRub'] if k in report}
        if report.get('error') == 'PROVIDER_HTTP_ERROR':
            if report.get('httpStatus') == 504:
                raise OcrError('OCR_TIMEOUT')
            raise OcrError('OCR_SERVICE_UNAVAILABLE')
        if 'error' in report:
            raise OcrError('RECEIPT_NOT_RECOGNIZED')
        if 'contractError' in report:
            raise OcrError(report['contractError'])
        return report['modelText']
