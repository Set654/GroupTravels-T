from decimal import Decimal
import json
import unittest

from ocr_app.errors import OcrError
from ocr_app.normalization import normalize
from tests.test_api import VALID


class NormalizationTests(unittest.TestCase):
    def test_json_amount_is_a_number_with_exact_decimal_digits(self):
        text=VALID.replace('3450.00','123456789012345678901.23')
        result=normalize(text).json_bytes()
        parsed=json.loads(result,parse_float=Decimal)
        self.assertEqual(parsed['suggestedAmount'],Decimal('123456789012345678901.23'))
        self.assertNotIsInstance(parsed['suggestedAmount'],str)

    def test_no_rounding_or_coercion_of_bad_amounts(self):
        for number in ['0','-1','1.234','true','"12.50"','NaN','Infinity','1e999999999']:
            with self.subTest(number=number):
                with self.assertRaises(OcrError) as caught:
                    normalize(VALID.replace('3450.00',number))
                self.assertEqual(caught.exception.code,'RECEIPT_NOT_RECOGNIZED')

    def test_duplicate_keys_and_markdown_are_rejected(self):
        for text in [VALID.replace('3450.00','3450.00,"suggestedAmount":1'), '```json\n'+VALID+'\n```']:
            with self.assertRaises(OcrError):
                normalize(text)

    def test_placeholder_title_and_500_character_limit(self):
        for title in ['null','none','unknown',' ']:
            result=normalize(VALID.replace('Cafe',title))
            self.assertIsNone(result.title)
        result=normalize(VALID.replace('Cafe','x'*501))
        self.assertEqual(len(result.title),500)

    def test_unreadable_amount_stays_null(self):
        result=normalize(VALID.replace('3450.00','null'))
        self.assertIsNone(result.amount)

    def test_readable_amount_is_independent_of_currency(self):
        for value, expected in [('null', None), ('"???"', None),
                                ('"USD"', 'USD'), ('"eur"', 'EUR'), ('"RUB"', 'RUB')]:
            with self.subTest(currency=value):
                result=normalize(VALID.replace('"RUB"',value).replace('"Cafe"','null'))
                parsed=json.loads(result.json_bytes(),parse_float=Decimal)
                self.assertEqual(parsed['suggestedAmount'],Decimal('3450.00'))
                self.assertEqual(parsed['currency'],expected)
                self.assertIsNone(parsed['suggestedTitle'])

    def test_missing_currency_does_not_allow_invalid_amounts(self):
        for number in ['0', '-1', '1.234', 'true', '"12.50"', 'NaN']:
            with self.subTest(number=number):
                with self.assertRaises(OcrError):
                    normalize(VALID.replace('"RUB"','null').replace('3450.00',number))

    def test_error_does_not_expose_model_content(self):
        private='PRIVATE_TEST_CONTENT'
        with self.assertRaises(OcrError) as caught:
            normalize(private)
        self.assertNotIn(private,str(caught.exception))
