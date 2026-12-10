"""Поиск мест: получение ответа провайдера и нормализация карточек."""

from app.geocoding import resolve_city
from app.geoapify import get_places, get_places_in_city, validate_place_search
from app.normalization import normalize_places

import copy
import threading
import time
from collections import OrderedDict
from contextlib import contextmanager

from app.errors import ProviderError, ServiceBusyError
from app.geocoding import CityNotFoundError, CitySelectionRequiredError, find_cities
from app.geoapify import GeoapifyClient
from app.schemas import Attribution, City, CityResponse, ImportResponse, Place, SearchResponse
from app.transport import JsonTransport
from app.wikipedia import import_wikipedia

CATEGORIES = {
    "sights": ("Достопримечательности", "tourism.sights"),
    "museums": ("Музеи", "entertainment.museum"),
    "parks": ("Парки", "leisure.park"),
    "culture": ("Культура", "entertainment.culture"),
    "entertainment": ("Развлечения", "entertainment"),
}
GEOAPIFY_ATTRIBUTIONS = [
    Attribution(name="Geoapify", url="https://www.geoapify.com/"),
    Attribution(name="OpenStreetMap contributors", url="https://www.openstreetmap.org/copyright"),
]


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


class AttractionService:
    """Прикладной слой HTTP-сервиса: лимит нагрузки, выбор города, карточки."""

    def __init__(self, settings, transport=None):
        self.settings = settings
        self.transport = transport if transport is not None else JsonTransport(settings)
        self.client = GeoapifyClient(settings.geoapify_api_key, self.transport)
        self.slots = threading.BoundedSemaphore(settings.max_concurrent_requests)
        self._city_cache = OrderedDict()
        self._cache_lock = threading.Lock()

    @contextmanager
    def _slot(self):
        if not self.slots.acquire(blocking=False):
            raise ServiceBusyError("Сервис занят.")
        try:
            yield
        finally:
            self.slots.release()

    def _cities(self, name, country):
        key = (name.casefold(), country)
        with self._cache_lock:
            cached = self._city_cache.get(key)
            if cached is not None and cached[0] > time.monotonic():
                self._city_cache.move_to_end(key)
                return copy.deepcopy(cached[1])
        cities = [City.model_validate(item) for item in find_cities(name, country, client=self.client)]
        if len(cities) > 10:
            raise ProviderError("Слишком много вариантов города.")
        if self.settings.city_cache_seconds:
            with self._cache_lock:
                self._city_cache[key] = (time.monotonic() + self.settings.city_cache_seconds, copy.deepcopy(cities))
                self._city_cache.move_to_end(key)
                while len(self._city_cache) > 128:
                    self._city_cache.popitem(last=False)
        return cities

    def cities(self, query):
        with self._slot():
            return CityResponse(source="Geoapify", cities=self._cities(query.query, query.country_code), attributions=GEOAPIFY_ATTRIBUTIONS)

    def search(self, query):
        with self._slot():
            cities = self._cities(query.city, query.country_code)
            if not cities:
                raise CityNotFoundError("Город не найден.")
            if query.city_id is not None:
                selected = next((city for city in cities if city.source_id == query.city_id), None)
                if selected is None:
                    raise CityNotFoundError("Выбранный город отсутствует в результатах запроса.")
            else:
                if len(cities) != 1 or (cities[0].confidence or 0) < 0.9:
                    raise CitySelectionRequiredError([city.model_dump() for city in cities])
                selected = cities[0]
            raw = get_places_in_city(
                selected.source_id, selected.latitude, selected.longitude,
                CATEGORIES[query.category][1], limit=query.limit, client=self.client,
            )
            places = [Place(**item, description=None, source_url=None) for item in normalize_places(raw)]
            if len(places) > query.limit:
                raise ProviderError("Источник нарушил лимит выдачи.")
            if query.sort == "distance":
                places.sort(key=lambda place: (place.distance_meters is None, place.distance_meters or 0))
            elif query.sort == "name":
                places.sort(key=lambda place: (place.name is None, (place.name or "").casefold()))
            return SearchResponse(source="Geoapify", city=selected, places=places, attributions=GEOAPIFY_ATTRIBUTIONS)

    def import_place(self, request):
        with self._slot():
            place = import_wikipedia(request.source_url, self.transport)
            return ImportResponse(place=place, attributions=[
                Attribution(name="Wikipedia contributors", url=place.source_url),
            ])
