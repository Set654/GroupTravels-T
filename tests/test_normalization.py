"""Нормализация полных, неполных и некорректных данных провайдера."""

from copy import deepcopy
import json
import unittest

from app.normalization import PlaceNormalizationError, normalize_places


def collection(properties=None, geometry=None):
    return {
        "type": "FeatureCollection",
        "features": [{
            "type": "Feature",
            "properties": {} if properties is None else properties,
            "geometry": {"type": "Point", "coordinates": [27.56, 53.9]} if geometry is None else geometry,
        }],
    }


class TestNormalization(unittest.TestCase):
    def test_full_card_and_source_data_preserved(self):
        payload = collection({
            "place_id": "provider-place-123",
            "name": "  Музей  ",
            "formatted": "  Минск, Беларусь  ",
            "categories": ["entertainment.museum", "tourism"],
            "distance": 125,
            "irrelevant_provider_field": "not copied",
        })
        original = deepcopy(payload)
        result = normalize_places(payload)
        self.assertEqual(result, [{
            "source": "Geoapify",
            "source_id": "provider-place-123",
            "name": "Музей",
            "address": "Минск, Беларусь",
            "latitude": 53.9,
            "longitude": 27.56,
            "categories": ["entertainment.museum", "tourism"],
            "distance_meters": 125.0,
        }])
        self.assertEqual(payload, original)
        json.dumps(result, ensure_ascii=False, allow_nan=False)

    def test_missing_optional_fields_do_not_discard_place(self):
        card = normalize_places(collection())[0]
        for field in ("name", "address", "source_id", "distance_meters"):
            self.assertIsNone(card[field])
        self.assertEqual(card["categories"], [])
        self.assertEqual(card["latitude"], 53.9)

    def test_empty_features_returns_empty_list(self):
        self.assertEqual(normalize_places({"type": "FeatureCollection", "features": []}), [])

    def test_address_lines_used_when_formatted_is_missing(self):
        card = normalize_places(collection({
            "formatted": " ",
            "address_line1": "  Улица, 1 ",
            "address_line2": "Минск, Беларусь",
        }))[0]
        self.assertEqual(card["address"], "Улица, 1, Минск, Беларусь")

    def test_repeated_and_blank_categories_are_removed(self):
        card = normalize_places(collection({"categories": [" tourism ", "", "tourism", "leisure.park"]}))[0]
        self.assertEqual(card["categories"], ["tourism", "leisure.park"])

    def test_coordinates_fall_back_to_properties_when_geometry_is_absent(self):
        payload = collection({"lat": -33.86, "lon": 151.21})
        del payload["features"][0]["geometry"]
        card = normalize_places(payload)[0]
        self.assertEqual((card["latitude"], card["longitude"]), (-33.86, 151.21))

    def test_zero_coordinates_and_distance_are_preserved(self):
        card = normalize_places(collection({"distance": 0}, {"type": "Point", "coordinates": [0, 0]}))[0]
        self.assertEqual((card["latitude"], card["longitude"], card["distance_meters"]), (0, 0, 0))

    def test_invalid_coordinates_are_rejected(self):
        for coordinates in ([], [1], [181, 0], [0, 91], [True, 0], ["27.56", 53.9], [0, float("nan")], [float("inf"), 0]):
            with self.subTest(coordinates=coordinates):
                with self.assertRaises(PlaceNormalizationError):
                    normalize_places(collection(geometry={"type": "Point", "coordinates": coordinates}))

    def test_missing_coordinates_are_rejected(self):
        payload = collection()
        payload["features"][0]["geometry"] = None
        with self.assertRaises(PlaceNormalizationError):
            normalize_places(payload)

    def test_invalid_optional_field_types_are_rejected(self):
        for properties in ({"name": 123}, {"formatted": []}, {"categories": "tourism"},
                           {"categories": [123]}, {"distance": -1}, {"distance": True},
                           {"distance": float("inf")}, {"place_id": {}}):
            with self.subTest(properties=properties):
                with self.assertRaises(PlaceNormalizationError):
                    normalize_places(collection(properties))

    def test_invalid_collection_and_features_are_rejected(self):
        for payload in (None, [], {}, {"type": "FeatureCollection", "features": {}},
                        {"type": "FeatureCollection", "features": [None]},
                        {"type": "FeatureCollection", "features": [{"type": "Feature", "properties": []}]}):
            with self.subTest(payload=payload):
                with self.assertRaises(PlaceNormalizationError):
                    normalize_places(payload)

    def test_bad_record_does_not_turn_result_into_successful_empty_list(self):
        payload = collection({"name": "Valid place"})
        payload["features"].append({"type": "Feature", "properties": {}})
        with self.assertRaises(PlaceNormalizationError):
            normalize_places(payload)

    def test_provider_order_is_preserved(self):
        payload = collection({"name": "First"})
        payload["features"].append(collection({"name": "Second"})["features"][0])
        self.assertEqual([card["name"] for card in normalize_places(payload)], ["First", "Second"])


if __name__ == "__main__":
    unittest.main()
