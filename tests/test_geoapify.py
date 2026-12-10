"""Проверки клиента на подставных ответах, без сети и настоящего API-ключа."""

import json
import os
import unittest
from unittest.mock import patch

import requests

from app.geoapify import (
    GeoapifyError, GeoapifyTimeoutError, get_places, get_city_candidates,
    get_places_in_city,
)


TEST_KEY = "test-key-do-not-log"
PLACE = {
    "type": "Feature",
    "properties": {"name": "Test museum", "lat": 59.94, "lon": 30.31},
    "geometry": {"type": "Point", "coordinates": [30.31, 59.94]},
}


def make_response(payload=None, status=200, raw=None):
    response = requests.Response()
    response.status_code = status
    response.url = f"https://api.geoapify.com/v2/places?apiKey={TEST_KEY}"
    response._content = raw if raw is not None else json.dumps(payload).encode("utf-8")
    response._content_consumed = True
    return response


class TestGeoapify(unittest.TestCase):
    def setUp(self):
        environment = patch.dict(os.environ, {"GEOAPIFY_API_KEY": TEST_KEY}, clear=True)
        environment.start()
        self.addCleanup(environment.stop)

    def test_search_passes_coordinates_in_provider_order(self):
        payload = {"type": "FeatureCollection", "features": [PLACE]}
        with patch("app.geoapify.requests.get", return_value=make_response(payload)) as request:
            result = get_places(59.94, 30.31, "tourism.sights")

        self.assertEqual(result, payload)
        self.assertEqual(request.call_args.args, ("https://api.geoapify.com/v2/places",))
        arguments = request.call_args.kwargs
        self.assertEqual(arguments["params"]["filter"], "circle:30.31,59.94,3000")
        self.assertEqual(arguments["params"]["bias"], "proximity:30.31,59.94")
        self.assertEqual(arguments["params"]["apiKey"], TEST_KEY)
        self.assertEqual(arguments["timeout"], (3, 10))
        self.assertIs(arguments["allow_redirects"], False)

    def test_empty_search_is_successful(self):
        payload = {"type": "FeatureCollection", "features": []}
        with patch("app.geoapify.requests.get", return_value=make_response(payload)):
            self.assertEqual(get_places(48.86, 2.35, "leisure.park"), payload)

    def test_invalid_parameters_do_not_make_network_requests(self):
        cases = [
            {"latitude": 91}, {"latitude": -91}, {"latitude": True},
            {"latitude": "59.94"}, {"latitude": float("nan")},
            {"longitude": 181}, {"longitude": -181}, {"longitude": float("inf")},
            {"category": ""}, {"category": "   "}, {"category": None},
            {"radius": 0}, {"radius": -1}, {"radius": True}, {"radius": 1.5},
            {"limit": 0}, {"limit": 501}, {"limit": True}, {"limit": 1.5},
        ]
        with patch("app.geoapify.requests.get") as request:
            for changes in cases:
                arguments = {"latitude": 59.94, "longitude": 30.31, "category": "tourism.sights"}
                arguments.update(changes)
                with self.subTest(changes=changes), self.assertRaises(ValueError):
                    get_places(**arguments)
            request.assert_not_called()

    def test_missing_key_does_not_make_network_requests(self):
        for value in (None, "", "   "):
            with self.subTest(value=value), patch.dict(os.environ, {}, clear=True):
                if value is not None:
                    os.environ["GEOAPIFY_API_KEY"] = value
                with patch("app.geoapify.requests.get") as request:
                    with self.assertRaisesRegex(RuntimeError, "GEOAPIFY_API_KEY"):
                        get_places(59.94, 30.31, "tourism.sights")
                    request.assert_not_called()

    def test_http_errors_hide_the_key_and_url(self):
        for status in (400, 401, 403, 429, 500, 503):
            with self.subTest(status=status):
                with patch("app.geoapify.requests.get", return_value=make_response({}, status)):
                    with self.assertRaises(GeoapifyError) as caught:
                        get_places(59.94, 30.31, "tourism.sights")
                self.assertIn(str(status), str(caught.exception))
                self.assertNotIn(TEST_KEY, str(caught.exception))
                self.assertNotIn("https://", str(caught.exception))
                self.assertTrue(caught.exception.__suppress_context__)

    def test_redirect_is_rejected(self):
        with patch("app.geoapify.requests.get", return_value=make_response({}, 302)):
            with self.assertRaisesRegex(GeoapifyError, "302"):
                get_places(59.94, 30.31, "tourism.sights")

    def test_timeout_has_its_own_exception(self):
        with patch("app.geoapify.requests.get", side_effect=requests.Timeout(TEST_KEY)):
            with self.assertRaises(GeoapifyTimeoutError) as caught:
                get_places(59.94, 30.31, "tourism.sights")
        self.assertNotIn(TEST_KEY, str(caught.exception))

    def test_connection_failure_is_not_empty_search(self):
        with patch("app.geoapify.requests.get", side_effect=requests.ConnectionError(TEST_KEY)):
            with self.assertRaises(GeoapifyError) as caught:
                get_places(59.94, 30.31, "tourism.sights")
        self.assertNotIn(TEST_KEY, str(caught.exception))

    def test_invalid_json_is_rejected(self):
        with patch("app.geoapify.requests.get", return_value=make_response(raw=b"not json")):
            with self.assertRaisesRegex(GeoapifyError, "JSON"):
                get_places(59.94, 30.31, "tourism.sights")

    def test_invalid_response_structure_is_rejected(self):
        cases = [None, [], {}, {"type": "FeatureCollection", "features": {}},
                 {"type": "FeatureCollection", "features": [None]},
                 {"type": "FeatureCollection", "features": [{"type": "Feature", "properties": []}]}]
        for payload in cases:
            with self.subTest(payload=payload):
                with patch("app.geoapify.requests.get", return_value=make_response(payload)):
                    with self.assertRaises(GeoapifyError):
                        get_places(59.94, 30.31, "tourism.sights")

    def test_city_request_uses_country_filter_without_ip_bias(self):
        payload = {"type": "FeatureCollection", "features": []}
        with patch("app.geoapify.requests.get", return_value=make_response(payload)) as request:
            self.assertEqual(get_city_candidates("  Минск  ", " BY "), payload)
        self.assertEqual(request.call_args.args, ("https://api.geoapify.com/v1/geocode/search",))
        params = request.call_args.kwargs["params"]
        self.assertEqual(params["text"], "Минск")
        self.assertEqual(params["type"], "city")
        self.assertEqual(params["filter"], "countrycode:by")
        self.assertEqual(params["bias"], "countrycode:none")
        self.assertEqual(params["limit"], 10)
        self.assertIs(request.call_args.kwargs["allow_redirects"], False)

    def test_city_request_without_country_searches_worldwide(self):
        with patch("app.geoapify.requests.get", return_value=make_response({"type": "FeatureCollection", "features": []})) as request:
            get_city_candidates("Berlin")
        self.assertNotIn("filter", request.call_args.kwargs["params"])

    def test_invalid_city_query_does_not_make_requests(self):
        cases = [("", None), ("  ", None), (None, None), (123, None),
                 ("Minsk", "BLR"), ("Minsk", ""), ("Minsk", "1a"),
                 ("Minsk", True), ("Minsk", "Åa")]
        with patch("app.geoapify.requests.get") as request:
            for city, country in cases:
                with self.subTest(city=city, country=country), self.assertRaises(ValueError):
                    get_city_candidates(city, country)
            request.assert_not_called()

    def test_city_boundary_is_used_instead_of_circle(self):
        with patch("app.geoapify.requests.get", return_value=make_response({"type": "FeatureCollection", "features": []})) as request:
            get_places_in_city("city-minsk", 53.9, 27.56, "tourism.sights", limit=3)
        params = request.call_args.kwargs["params"]
        self.assertEqual(params["filter"], "place:city-minsk")
        self.assertEqual(params["bias"], "proximity:27.56,53.9")
        self.assertEqual(params["limit"], 3)

    def test_invalid_boundary_identifier_does_not_make_requests(self):
        with patch("app.geoapify.requests.get") as request:
            for identifier in (None, "", "id|countrycode:ru", "id,other", "x" * 2049):
                with self.subTest(identifier=identifier), self.assertRaises(ValueError):
                    get_places_in_city(identifier, 53.9, 27.56, "tourism.sights")
            request.assert_not_called()

    def test_geocoding_http_errors_hide_key(self):
        with patch("app.geoapify.requests.get", return_value=make_response({}, 401)):
            with self.assertRaises(GeoapifyError) as caught:
                get_city_candidates("Minsk", "by")
        self.assertIn("401", str(caught.exception))
        self.assertNotIn(TEST_KEY, str(caught.exception))


if __name__ == "__main__":
    unittest.main()
