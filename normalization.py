"""Преобразование ответа Geoapify во внутренние карточки мест.

Функции этого модуля не обращаются к сети и не читают настройки.
"""

import math


class PlaceNormalizationError(RuntimeError):
    """Данные провайдера нельзя преобразовать в корректную карточку."""


def _optional_text(value, field):
    if value is None:
        return None
    if not isinstance(value, str):
        raise PlaceNormalizationError(f"Поле {field} должно быть строкой.")
    return value.strip() or None


def _number(value, field):
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise PlaceNormalizationError(f"Поле {field} должно быть числом.")
    try:
        result = float(value)
    except OverflowError:
        raise PlaceNormalizationError(f"Поле {field} содержит слишком большое число.") from None
    if not math.isfinite(result):
        raise PlaceNormalizationError(f"Поле {field} должно быть конечным числом.")
    return result


def _coordinates(feature, properties):
    geometry = feature.get("geometry")
    if geometry is None:
        longitude = properties.get("lon")
        latitude = properties.get("lat")
    else:
        if not isinstance(geometry, dict) or geometry.get("type") != "Point":
            raise PlaceNormalizationError("Ожидалась геометрия Point.")
        coordinates = geometry.get("coordinates")
        if not isinstance(coordinates, list) or len(coordinates) < 2:
            raise PlaceNormalizationError("Ожидалась пара координат места.")
        # GeoJSON хранит координаты в порядке [долгота, широта].
        longitude, latitude = coordinates[:2]

    latitude = _number(latitude, "latitude")
    longitude = _number(longitude, "longitude")
    if not -90 <= latitude <= 90 or not -180 <= longitude <= 180:
        raise PlaceNormalizationError("Координаты места выходят за допустимые границы.")
    return latitude, longitude


def _address(properties):
    formatted = _optional_text(properties.get("formatted"), "formatted")
    if formatted is not None:
        return formatted

    # Если готового адреса нет, используем предоставленные провайдером строки.
    lines = []
    for field in ("address_line1", "address_line2"):
        line = _optional_text(properties.get(field), field)
        if line is not None and line not in lines:
            lines.append(line)
    return ", ".join(lines) or None


def _categories(value):
    if value is None:
        return []
    if not isinstance(value, list):
        raise PlaceNormalizationError("Поле categories должно быть списком.")
    result = []
    for item in value:
        category = _optional_text(item, "categories[]")
        if category is not None and category not in result:
            result.append(category)
    return result


def normalize_places(data):
    """Вернуть список карточек из Geoapify FeatureCollection, сохранив порядок.

    Координаты обязательны. Отсутствующие название, адрес, идентификатор и
    расстояние обозначаются None, отсутствующие категории - пустым списком.
    Некорректная запись вызывает ошибку: она не скрывается за пустой выдачей.
    Исходный словарь не изменяется. Это внутренний формат, не HTTP-контракт.
    """
    if (
        not isinstance(data, dict)
        or data.get("type") != "FeatureCollection"
        or not isinstance(data.get("features"), list)
    ):
        raise PlaceNormalizationError("Ожидался ответ Geoapify FeatureCollection.")

    places = []
    for feature in data["features"]:
        if (
            not isinstance(feature, dict)
            or feature.get("type") != "Feature"
            or not isinstance(feature.get("properties"), dict)
        ):
            raise PlaceNormalizationError("Некорректная запись места в ответе Geoapify.")

        properties = feature["properties"]
        latitude, longitude = _coordinates(feature, properties)
        distance = properties.get("distance")
        if distance is not None:
            distance = _number(distance, "distance")
            if distance < 0:
                raise PlaceNormalizationError("Расстояние до места не может быть отрицательным.")

        places.append({
            "source": "Geoapify",
            "source_id": _optional_text(properties.get("place_id"), "place_id"),
            "name": _optional_text(properties.get("name"), "name"),
            "address": _address(properties),
            "latitude": latitude,
            "longitude": longitude,
            "categories": _categories(properties.get("categories")),
            "distance_meters": distance,
        })

    return places
