import unittest
from unittest.mock import patch

from app.geoapify import GeoapifyTimeoutError
from app.geocoding import CityNotFoundError, CitySelectionRequiredError
from app.normalization import PlaceNormalizationError
from app.service import search_places, search_places_in_city


class TestService(unittest.TestCase):
    def test_search_returns_normalized_places(self):
        payload = {"type": "FeatureCollection", "features": [{
            "type": "Feature",
            "properties": {"name": "Museum", "lat": 53.9, "lon": 27.56},
        }]}
        with patch("app.service.get_places", return_value=payload) as request:
            result = search_places(53.9, 27.56, "entertainment.museum", radius=1000, limit=3)
        request.assert_called_once_with(latitude=53.9, longitude=27.56,
                                        category="entertainment.museum", radius=1000, limit=3)
        self.assertIsInstance(result, list)
        self.assertEqual(result[0]["name"], "Museum")
        self.assertEqual(result[0]["latitude"], 53.9)
        self.assertNotIn("properties", result[0])

    def test_empty_search_is_successful(self):
        with patch("app.service.get_places", return_value={"type": "FeatureCollection", "features": []}):
            self.assertEqual(search_places(53.9, 27.56, "tourism.sights"), [])

    def test_provider_timeout_is_propagated(self):
        with patch("app.service.get_places", side_effect=GeoapifyTimeoutError("Timeout")):
            with self.assertRaises(GeoapifyTimeoutError):
                search_places(53.9, 27.56, "tourism.sights")


class TestCitySearch(unittest.TestCase):
    def test_city_search_returns_normalized_cards(self):
        city = {"source_id": "minsk-id", "latitude": 53.9, "longitude": 27.56}
        payload = {"type": "FeatureCollection", "features": [{
            "type": "Feature", "properties": {"name": "Museum", "lat": 53.9, "lon": 27.56},
        }]}
        with patch("app.service.resolve_city", return_value=city) as geocode:
            with patch("app.service.get_places_in_city", return_value=payload) as places:
                result = search_places_in_city("Минск", "entertainment.museum", "by", limit=3)
        geocode.assert_called_once_with("Минск", country_code="by", city_id=None)
        places.assert_called_once_with(place_id="minsk-id", latitude=53.9, longitude=27.56,
                                       category="entertainment.museum", limit=3)
        self.assertEqual(result[0]["name"], "Museum")
        self.assertNotIn("properties", result[0])

    def test_city_not_found_or_ambiguous_does_not_search_places(self):
        for error in (CityNotFoundError("Not found"), CitySelectionRequiredError([])):
            with self.subTest(error=type(error).__name__):
                with patch("app.service.resolve_city", side_effect=error), patch("app.service.get_places_in_city") as places:
                    with self.assertRaises(type(error)):
                        search_places_in_city("Unknown")
                    places.assert_not_called()

    def test_invalid_search_parameters_do_not_geocode(self):
        with patch("app.service.resolve_city") as geocode:
            with self.assertRaises(ValueError):
                search_places_in_city("Минск", category="")
            with self.assertRaises(ValueError):
                search_places_in_city("Минск", limit=0)
            geocode.assert_not_called()

    def test_empty_city_places_is_successful(self):
        city = {"source_id": "minsk-id", "latitude": 53.9, "longitude": 27.56}
        with patch("app.service.resolve_city", return_value=city):
            with patch("app.service.get_places_in_city", return_value={"type": "FeatureCollection", "features": []}):
                self.assertEqual(search_places_in_city("Минск"), [])

    def test_boundary_request_failure_is_not_empty_places(self):
        city = {"source_id": "minsk-id", "latitude": 53.9, "longitude": 27.56}
        with patch("app.service.resolve_city", return_value=city):
            with patch("app.service.get_places_in_city", side_effect=GeoapifyTimeoutError("Timeout")):
                with self.assertRaises(GeoapifyTimeoutError):
                    search_places_in_city("Минск")

    def test_invalid_provider_data_is_not_empty_search(self):
        payload = {"type": "FeatureCollection", "features": [{"type": "Feature", "properties": {}}]}
        with patch("app.service.get_places", return_value=payload):
            with self.assertRaises(PlaceNormalizationError):
                search_places(53.9, 27.56, "tourism.sights")
