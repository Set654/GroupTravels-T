"""Проверка данных модели и точная сериализация денежных значений."""
from dataclasses import dataclass
from decimal import Decimal, InvalidOperation
import json
import re

from .errors import OcrError

CATEGORIES = {'Food', 'Transport', 'House', 'Leisure', 'Other'}
FIELDS = {'suggestedAmount', 'suggestedTitle', 'suggestedCategory', 'currency'}


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError('Duplicate JSON key')
        result[key] = value
    return result


def reject_constant(value):
    raise ValueError('Non-finite JSON number')


def load_json(text):
    return json.loads(text, parse_float=Decimal, object_pairs_hook=unique_object,
                      parse_constant=reject_constant)


@dataclass(frozen=True)
class ReceiptSuggestion:
    amount: Decimal | None
    title: str | None
    category: str
    currency: str | None

    def json_bytes(self):
        # Decimal -> float loses precision; Pydantic's default Decimal serializer
        # returns a string. The contract needs a JSON number, including large sums.
        amount = 'null' if self.amount is None else format(self.amount, '.2f')
        rest = json.dumps({'suggestedTitle': self.title, 'suggestedCategory': self.category,
                           'currency': self.currency}, ensure_ascii=False, allow_nan=False)
        return ('{"suggestedAmount":'+amount+','+rest[1:]).encode('utf-8')


def normalize(text):
    try:
        data = load_json(text)
        if not isinstance(data, dict) or set(data) != FIELDS:
            raise ValueError('Unexpected fields')
        title = data['suggestedTitle']
        if title is not None and not isinstance(title, str):
            raise ValueError('Invalid title')
        if title is not None:
            title = title.strip()
            if not title or title.lower() in {'null', 'none', 'unknown'}:
                title = None
            elif len(title) > 500:
                title = title[:500]
        category = data['suggestedCategory']
        if not isinstance(category, str) or category not in CATEGORIES:
            category = 'Other'
        currency = data['currency']
        if currency is not None:
            if not isinstance(currency, str):
                raise ValueError('Invalid currency type')
            currency = currency.strip().upper()
            if not re.fullmatch('[A-Z]{3}', currency):
                currency = None
        amount = data['suggestedAmount']
        if amount is not None:
            if isinstance(amount, bool) or not isinstance(amount, (int, Decimal)):
                raise ValueError('Invalid amount type')
            amount = Decimal(amount)
            if not amount.is_finite() or amount <= 0 or amount % Decimal('0.01'):
                raise ValueError('Invalid monetary value')
        if currency not in {None, 'RUB'}:
            raise OcrError('OCR_UNSUPPORTED_CURRENCY')
        if currency is None:
            amount = None
        if amount is None and title is None:
            raise OcrError('RECEIPT_NOT_RECOGNIZED')
        return ReceiptSuggestion(amount, title, category, currency)
    except (ValueError, TypeError, InvalidOperation, RecursionError, OverflowError):
        raise OcrError('RECEIPT_NOT_RECOGNIZED') from None
