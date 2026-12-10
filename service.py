"""Поиск мест: получение ответа провайдера и нормализация карточек."""

from geocoding import resolve_city
from geoapify import get_places, get_places_in_city, validate_place_search
from normalization import normalize_places


def search_places(latitude, longitude, category, radius=3000, limit=10):
    """Найти места по координатам и вернуть список нормализованных карточек."""
    data = get_places(
        latitude=latitude,
        longitude=longitude,
        category=category,
        radius=radius,
        limit=limit,
    )
    return normalize_places(data)


def search_places_in_city(city, category="tourism.sights", country_code=None, limit=10, city_id=None):
    """Найти карточки мест по названию города, без ввода координат.

    country_code уточняет страну (by, fr, ru). При неоднозначности вызывающий
    код получает CitySelectionRequiredError с вариантами города в candidates.
    """
    validate_place_search(category, limit)
    selected = resolve_city(city, country_code=country_code, city_id=city_id)
    data = get_places_in_city(
        place_id=selected["source_id"],
        latitude=selected["latitude"],
        longitude=selected["longitude"],
        category=category,
        limit=limit,
    )
    return normalize_places(data)
