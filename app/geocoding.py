"""Определение города по названию и обработка неоднозначного выбора."""

import math

from app.geoapify import GeoapifyError, get_city_candidates


class CityNotFoundError(ValueError):
    """По запросу не найдено подходящего города."""


class CitySelectionRequiredError(ValueError):
    """Нужно выбрать один из candidates, используя его source_id."""

    def __init__(self, candidates):
        super().__init__("Уточните город или выберите вариант из списка candidates.")
        self.candidates = candidates


def _text(properties, field, required=False):
    value = properties.get(field)
    if value is None and not required:
        return None
    if not isinstance(value, str) or (required and not value.strip()):
        raise GeoapifyError(f"Некорректное поле города: {field}.")
    return value.strip() or None


def _coordinate(properties, field, bound):
    value = properties.get(field)
    if (
        isinstance(value, bool)
        or not isinstance(value, (int, float))
        or not -bound <= value <= bound
        or not math.isfinite(value)
    ):
        raise GeoapifyError(f"Некорректные координаты города: {field}.")
    return float(value)


def _confidence(properties):
    rank = properties.get("rank")
    if rank is None:
        return None
    if not isinstance(rank, dict):
        raise GeoapifyError("Некорректная оценка точности геокодирования.")
    value = rank.get("confidence")
    if value is None:
        return None
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not 0 <= value <= 1:
        raise GeoapifyError("Некорректная оценка точности геокодирования.")
    return float(value)


def find_cities(city, country_code=None, *, client=None):
    """Вернуть варианты города, исключая районы и другие типы результатов."""
    data = (get_city_candidates(city, country_code) if client is None else
            get_city_candidates(city, country_code, client=client))
    candidates = []
    seen = set()
    for feature in data["features"]:
        properties = feature["properties"]
        result_type = _text(properties, "result_type", required=True)
        # Даже type=city у провайдера иногда возвращает suburb.
        if result_type != "city":
            continue
        source_id = _text(properties, "place_id", required=True)
        name = _text(properties, "city") or _text(properties, "name", required=True)
        country = _text(properties, "country_code", required=True).lower()
        if len(country) != 2 or not country.isascii() or not country.isalpha():
            raise GeoapifyError("Некорректный код страны найденного города.")
        if country_code is not None and country != country_code.strip().lower():
            raise GeoapifyError("Геокодер вернул город вне запрошенной страны.")
        candidate = {
            "source_id": source_id,
            "name": name,
            "country": _text(properties, "country"),
            "country_code": country,
            "state": _text(properties, "state"),
            "display_name": _text(properties, "formatted") or name,
            "latitude": _coordinate(properties, "lat", 90),
            "longitude": _coordinate(properties, "lon", 180),
            "confidence": _confidence(properties),
        }
        if source_id not in seen:
            candidates.append(candidate)
            seen.add(source_id)
    return candidates


def resolve_city(city, country_code=None, city_id=None, *, client=None):
    """Выбрать город; неоднозначность и низкая уверенность требуют уточнения.

    Единственный результат выбирается автоматически при confidence >= 0.9.
    Это локальное правило MVP, не гарантия точности провайдера. При выборе
    пользователем city_id должен соответствовать одному из найденных вариантов.
    """
    if city_id is not None and (not isinstance(city_id, str) or not city_id.strip()):
        raise ValueError("city_id должен быть непустой строкой.")
    candidates = (find_cities(city, country_code) if client is None else
                  find_cities(city, country_code, client=client))
    if not candidates:
        raise CityNotFoundError("Город не найден. Уточните название и страну.")
    if city_id is not None:
        for candidate in candidates:
            if candidate["source_id"] == city_id:
                return candidate
        raise CityNotFoundError("Выбранный город отсутствует среди результатов этого запроса.")
    if len(candidates) != 1 or (candidates[0]["confidence"] or 0) < 0.9:
        raise CitySelectionRequiredError(candidates)
    return candidates[0]
