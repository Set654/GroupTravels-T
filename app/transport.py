"""Ограниченный HTTP-клиент для заранее известных API, без редиректов."""

import json
import threading
import time

import requests
from urllib3.exceptions import ReadTimeoutError

from app.errors import ProviderError, ProviderTimeoutError, ProviderUnavailableError

WIKIPEDIA_LANGUAGES = ("ru", "en", "be", "de", "fr", "es", "it", "pl", "uk", "pt")
ALLOWED_ENDPOINTS = frozenset({
    "https://api.geoapify.com/v2/places",
    "https://api.geoapify.com/v1/geocode/search",
    *(f"https://{language}.wikipedia.org/w/api.php" for language in WIKIPEDIA_LANGUAGES),
})
USER_AGENT = "TTravelPlaces/1.0 (https://github.com/Set654/GroupTravels-T)"


def _unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError("Duplicate JSON key")
        result[key] = value
    return result


def _reject_constant(value):
    raise ValueError("Non-finite JSON number")


class JsonTransport:
    def __init__(self, settings):
        self.settings = settings
        self._lock = threading.Lock()
        self._next_request = 0.0

    def _wait_for_slot(self):
        # Один ограничитель на процесс, общий для обоих источников.
        with self._lock:
            now = time.monotonic()
            delay = max(0, self._next_request - now)
            self._next_request = max(now, self._next_request) + 1 / self.settings.provider_requests_per_second
        if delay:
            time.sleep(delay)

    def get(self, url, params):
        if url not in ALLOWED_ENDPOINTS:
            raise ProviderError("Недопустимый адрес API.")
        self._wait_for_slot()
        response_received = False
        try:
            with requests.get(
                url, params=params,
                timeout=(self.settings.connect_timeout, self.settings.read_timeout),
                headers={"User-Agent": USER_AGENT, "Accept": "application/json", "Accept-Encoding": "identity"},
                allow_redirects=False, stream=True,
            ) as response:
                response_received = True
                if response.status_code != 200:
                    raise ProviderError("Источник вернул ошибку HTTP.")
                content_type = response.headers.get("Content-Type", "").split(";", 1)[0].strip().lower()
                if content_type != "application/json" and not content_type.endswith("+json"):
                    raise ProviderError("Источник вернул не JSON.")
                length = response.headers.get("Content-Length")
                if length is not None and (not length.isascii() or not length.isdecimal()
                                           or int(length) > self.settings.max_response_bytes):
                    raise ProviderError("Некорректный размер ответа источника.")
                body = bytearray()
                for chunk in response.iter_content(chunk_size=16384):
                    body.extend(chunk)
                    if len(body) > self.settings.max_response_bytes:
                        raise ProviderError("Ответ источника слишком большой.")
                data = json.loads(body, object_pairs_hook=_unique_object, parse_constant=_reject_constant)
        except requests.Timeout:
            raise ProviderTimeoutError("Источник не ответил вовремя.") from None
        except requests.ConnectionError as exc:
            if any(isinstance(arg, ReadTimeoutError) for arg in exc.args):
                raise ProviderTimeoutError("Источник не ответил вовремя.") from None
            if response_received:
                raise ProviderError("Ответ источника не дочитан.") from None
            raise ProviderUnavailableError("Соединение с источником недоступно.") from None
        except requests.RequestException:
            raise ProviderError("Не удалось прочитать ответ источника.") from None
        except (ValueError, UnicodeError, RecursionError):
            raise ProviderError("Источник вернул некорректный JSON.") from None
        if not isinstance(data, dict):
            raise ProviderError("Ожидался JSON-объект источника.")
        return data
