"""Безопасные ошибки согласованного внутреннего API."""


MESSAGES = {
    'INVALID_RECEIPT_FILE': (400, 'Не удалось прочитать изображение чека.'),
    'UNAUTHORIZED': (401, 'Неверный внутренний ключ.'),
    'RECEIPT_TOO_LARGE': (413, 'Изображение чека превышает допустимые ограничения.'),
    'UNSUPPORTED_RECEIPT_TYPE': (415, 'Поддерживаются только JPEG и PNG.'),
    'RECEIPT_NOT_RECOGNIZED': (422, 'Не удалось распознать полезные данные чека.'),
    'OCR_UNSUPPORTED_CURRENCY': (422, 'В MVP поддерживаются только чеки в рублях.'),
    'OCR_SERVICE_UNAVAILABLE': (503, 'Сервис распознавания временно недоступен.'),
    'OCR_TIMEOUT': (504, 'Не удалось распознать чек вовремя.'),
}


class OcrError(Exception):
    def __init__(self, code):
        self.code = code
        self.status, self.message = MESSAGES[code]
        super().__init__(code)
