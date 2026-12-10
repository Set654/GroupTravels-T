from copy import deepcopy
import unittest
from unittest.mock import patch

from app.geoapify import GeoapifyError, GeoapifyTimeoutError
from app.geocoding import (
    CityNotFoundError, CitySelectionRequiredError, find_cities, resolve_city,
)


def city_feature(source_id="minsk-id", **changes):
    properties = {
        "place_id": source_id,
        "city": "Минск",
        "country": "Беларусь",
        "country_code": "by",
        "formatted": "Минск, Беларусь",
        "lat": 53.9,
        "lon": 27.56,
        "result_type": "city",
        "rank": {"confidence": 1},
    }
    properties.update(changes)
    return {"type": "Feature", "properties": properties}


def collection(*features):
    return {"type": "FeatureCollection", "features": list(features)}


class TestGeocoding(unittest.TestCase):
    def test_unique_confident_city_is_resolved(self):
        with patch("app.geocoding.get_city_candidates", return_value=collection(city_feature())):
            result = resolve_city("Минск", "by")
        self.assertEqual(result["name"], "Минск")
        self.assertEqual(result["source_id"], "minsk-id")
        self.assertEqual(result["country_code"], "by")
        self.assertEqual((result["latitude"], result["longitude"]), (53.9, 27.56))

    def test_suburb_is_not_treated_as_second_city(self):
        payload = collection(city_feature(), city_feature("suburb-id", result_type="suburb"))
        original = deepcopy(payload)
        with patch("app.geocoding.get_city_candidates", return_value=payload):
            result = resolve_city("Минск", "by")
        self.assertEqual(result["source_id"], "minsk-id")
        self.assertEqual(payload, original)

    def test_multiple_cities_require_selection(self):
        payload = collection(city_feature(), city_feature("second-id", state="Другой регион"))
        with patch("app.geocoding.get_city_candidates", return_value=payload):
            with self.assertRaises(CitySelectionRequiredError) as caught:
                resolve_city("Минск", "by")
        self.assertEqual(len(caught.exception.candidates), 2)

    def test_explicit_selection_uses_candidate_identifier(self):
        payload = collection(city_feature(), city_feature("second-id", state="Другой регион"))
        with patch("app.geocoding.get_city_candidates", return_value=payload):
            self.assertEqual(resolve_city("Минск", "by", "second-id")["source_id"], "second-id")
            with self.assertRaises(CityNotFoundError):
                resolve_city("Минск", "by", "unrelated-id")

    def test_low_or_missing_confidence_requires_confirmation(self):
        for rank in (None, {}, {"confidence": 0.5}):
            with self.subTest(rank=rank):
                with patch("app.geocoding.get_city_candidates", return_value=collection(city_feature(rank=rank))):
                    with self.assertRaises(CitySelectionRequiredError):
                        resolve_city("Минск", "by")
                    self.assertEqual(resolve_city("Минск", "by", "minsk-id")["name"], "Минск")

    def test_no_city_is_distinct_from_empty_places(self):
        for payload in (collection(), collection(city_feature(result_type="suburb"))):
            with patch("app.geocoding.get_city_candidates", return_value=payload):
                self.assertEqual(find_cities("Минск", "by"), [])
                with self.assertRaises(CityNotFoundError):
                    resolve_city("Минск", "by")

    def test_provider_timeout_is_propagated(self):
        with patch("app.geocoding.get_city_candidates", side_effect=GeoapifyTimeoutError("Timeout")):
            with self.assertRaises(GeoapifyTimeoutError):
                resolve_city("Минск", "by")

    def test_wrong_country_is_provider_error(self):
        with patch("app.geocoding.get_city_candidates", return_value=collection(city_feature(country_code="fr"))):
            with self.assertRaises(GeoapifyError):
                resolve_city("Минск", "by")

    def test_invalid_provider_city_is_rejected(self):
        changes = [{"lat": 91}, {"lon": True}, {"lat": float("nan")},
                   {"place_id": None}, {"city": None, "name": None},
                   {"country_code": "BLR"}, {"rank": []},
                   {"rank": {"confidence": True}}, {"rank": {"confidence": float("nan")}}]
        for change in changes:
            with self.subTest(change=change):
                with patch("app.geocoding.get_city_candidates", return_value=collection(city_feature(**change))):
                    with self.assertRaises(GeoapifyError):
                        resolve_city("Минск", "by")

    def test_duplicate_source_ids_do_not_create_false_ambiguity(self):
        payload = collection(city_feature(), city_feature())
        with patch("app.geocoding.get_city_candidates", return_value=payload):
            self.assertEqual(len(find_cities("Минск", "by")), 1)

    def test_blank_selected_id_does_not_call_geocoder(self):
        with patch("app.geocoding.get_city_candidates") as request:
            for identifier in ("", " ", 123):
                with self.subTest(identifier=identifier), self.assertRaises(ValueError):
                    resolve_city("Минск", "by", identifier)
            request.assert_not_called()
