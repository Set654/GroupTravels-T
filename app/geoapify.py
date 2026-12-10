"""Получение мест из Geoapify. Нормализация и HTTP-сервис подключаются отдельно"""

import math
import os
import re
from pathlib import Path

import requests
from dotenv import load_dotenv

from app.errors import ConfigurationError, ProviderError, ProviderTimeoutError


# Ищем настройки рядом с модулем, независимо от папки запуска терминала.
# Переменные, заданные при запуске сервиса, имеют приоритет над .env.
load_dotenv(Path(__file__).resolve().parents[1] / ".env", override=False)

PLACES_URL = "https://api.geoapify.com/v2/places"
GEOCODING_URL = "https://api.geoapify.com/v1/geocode/search"
REQUEST_TIMEOUT = (3, 10)


class GeoapifyError(ProviderError):
    """Ошибка запроса или некорректный ответ Geoapify."""


class GeoapifyTimeoutError(GeoapifyError, ProviderTimeoutError):
    """Geoapify не ответил за установленное время."""


def _validate_coordinates(latitude, longitude):
    for name, value, minimum, maximum in (
        ("latitude", latitude, -90, 90),
        ("longitude", longitude, -180, 180),
    ):
        if (
            isinstance(value, bool)
            or not isinstance(value, (int, float))
            or not minimum <= value <= maximum
            or not math.isfinite(value)
        ):
            raise ValueError(f"{name} должен быть числом от {minimum} до {maximum}.")


def validate_place_search(category, limit):
    """Проверить параметры поиска до выполнения сетевых запросов."""
    if not isinstance(category, str) or not category.strip():
        raise ValueError("category должна быть непустой строкой.")
    if isinstance(limit, bool) or not isinstance(limit, int) or not 1 <= limit <= 500:
        raise ValueError("limit должен быть целым числом от 1 до 500.")


def _request_feature_collection(url, params, client=None):
    """Общий запрос к фиксированным API Geoapify с безопасными ошибками."""
    if client is not None:
        if not client.api_key:
            raise ConfigurationError("Не настроен GEOAPIFY_API_KEY.")
        data = client.transport.get(url, {**params, "apiKey": client.api_key})
        return _validate_feature_collection(data)
    api_key = (os.getenv("GEOAPIFY_API_KEY") or "").strip()
    if not api_key:
        raise RuntimeError("Задайте GEOAPIFY_API_KEY в .env или переменных окружения.")

    params = {**params, "apiKey": api_key}

    try:
        with requests.get(
            url,
            params=params,
            timeout=REQUEST_TIMEOUT,
            allow_redirects=False,
        ) as response:
            response.raise_for_status()
            if response.status_code != 200:
                raise GeoapifyError(f"Неожиданный статус Geoapify: HTTP {response.status_code}.")
            data = response.json()
    except requests.Timeout:
        raise GeoapifyTimeoutError("Превышено время ожидания ответа Geoapify.") from None
    except requests.HTTPError as error:
        status = error.response.status_code if error.response is not None else "unknown"
        raise GeoapifyError(f"Geoapify вернул ошибку HTTP {status}.") from None
    except requests.exceptions.JSONDecodeError:
        raise GeoapifyError("Geoapify вернул некорректный JSON.") from None
    except requests.RequestException:
        raise GeoapifyError("Не удалось выполнить запрос к Geoapify.") from None

    return _validate_feature_collection(data)


def _validate_feature_collection(data):
    if (
        not isinstance(data, dict)
        or data.get("type") != "FeatureCollection"
        or not isinstance(data.get("features"), list)
    ):
        raise GeoapifyError("Неожиданный формат ответа Geoapify: ожидался FeatureCollection.")

    for feature in data["features"]:
        if (
            not isinstance(feature, dict)
            or feature.get("type") != "Feature"
            or not isinstance(feature.get("properties"), dict)
        ):
            raise GeoapifyError("Geoapify вернул некорректную запись места.")

    return data


def get_places(latitude, longitude, category, radius=3000, limit=10, *, client=None):
    """Найти места в радиусе (метры), начиная с ближайших; вернуть GeoJSON."""
    _validate_coordinates(latitude, longitude)
    validate_place_search(category, limit)
    if isinstance(radius, bool) or not isinstance(radius, int) or radius <= 0:
        raise ValueError("radius должен быть положительным целым числом метров.")
    return _request_feature_collection(PLACES_URL, {
        "categories": category.strip(),
        "filter": f"circle:{longitude},{latitude},{radius}",
        "bias": f"proximity:{longitude},{latitude}",
        "limit": limit,
        "lang": "ru",
    }, client=client)


def get_city_candidates(city, country_code=None, *, client=None):
    """Найти до 10 вариантов города; country_code — две латинские буквы."""
    if not isinstance(city, str) or not city.strip():
        raise ValueError("city должна быть непустой строкой с названием города.")
    params = {
        "text": city.strip(),
        "type": "city",
        "limit": 10,
        "lang": "ru",
        # Убираем влияние IP сервера на выбор страны поиска.
        "bias": "countrycode:none",
    }
    if country_code is not None:
        if not isinstance(country_code, str) or not re.fullmatch(r"[A-Za-z]{2}", country_code.strip()):
            raise ValueError("country_code должен содержать две латинские буквы, например by.")
        params["filter"] = f"countrycode:{country_code.strip().lower()}"
    return _request_feature_collection(GEOCODING_URL, params, client=client)


def get_places_in_city(place_id, latitude, longitude, category, limit=10, *, client=None):
    """Искать в границе города Geoapify, сортируя от его опорной точки.

    place_id берётся из результатов геокодирования. Если граница недоступна,
    ошибка провайдера передаётся вызывающему коду; радиус не подставляется.
    """
    _validate_coordinates(latitude, longitude)
    validate_place_search(category, limit)
    if not isinstance(place_id, str) or not re.fullmatch(r"[A-Za-z0-9._~-]{2,2048}", place_id):
        raise ValueError("Некорректный идентификатор границы города.")
    return _request_feature_collection(PLACES_URL, {
        "categories": category.strip(),
        "filter": f"place:{place_id}",
        "bias": f"proximity:{longitude},{latitude}",
        "limit": limit,
        "lang": "ru",
    }, client=client)


class GeoapifyClient:
    """Настроенный клиент HTTP-приложения; ключ не читается на каждый запрос."""

    def __init__(self, api_key, transport):
        self.api_key = api_key
        self.transport = transport
