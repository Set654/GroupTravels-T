import copy
import json
import unittest
from unittest.mock import Mock

from fastapi.testclient import TestClient

from app.api import create_app
from app.errors import ProviderError, ProviderTimeoutError, ProviderUnavailableError
from app.service import AttractionService
from app.settings import Settings

KEY = "test-internal-key-" + "x" * 40
HEADERS = {"X-Internal-Api-Key": KEY}
SEARCH = "/internal/places/search"
IMPORT = "/internal/places/import"


def collection(features):
    return {"type": "FeatureCollection", "features": features}


def city_feature(identifier="city-minsk", name="Minsk", confidence=0.99):
    return {"type": "Feature", "properties": {
        "place_id": identifier, "result_type": "city", "city": name,
        "country_code": "by", "country": "Belarus", "state": None,
        "formatted": name + ", Belarus", "lat": 53.9, "lon": 27.56,
        "rank": {"confidence": confidence},
    }}


def place_feature(name="Museum", distance=100, **extra):
    return {"type": "Feature", "properties": {
        "place_id": "place-museum", "name": name, "lat": 53.9, "lon": 27.56,
        "categories": ["entertainment.museum"], "distance": distance, **extra,
    }}


def wiki_page(**extra):
    return {"query": {"pages": [{"pageid": 123, "ns": 0, "title": "Eiffel Tower",
                                "extract": "A tower in Paris.",
                                "coordinates": [{"lat": 48.8584, "lon": 2.2945, "globe": "earth"}],
                                **extra}]}}


class TestHttpApi(unittest.TestCase):
    def setUp(self):
        self.settings = Settings(internal_api_key=KEY, geoapify_api_key="fake-provider-key")
        self.transport = Mock()
        self.city_payload = collection([city_feature()])
        self.places_payload = collection([place_feature()])
        self.wiki_payload = wiki_page()

        def get(url, params):
            if "/geocode/" in url:
                return copy.deepcopy(self.city_payload)
            if "/v2/places" in url:
                return copy.deepcopy(self.places_payload)
            return copy.deepcopy(self.wiki_payload)

        self.transport.get.side_effect = get
        self.service = AttractionService(self.settings, transport=self.transport)
        self.client = TestClient(create_app(self.settings, self.service))

    def search(self, **params):
        return self.client.get(SEARCH, params={"city": "Minsk", "countryCode": "BY", **params}, headers=HEADERS)

    def test_search_contract_and_provider_parameters(self):
        response = self.search(category="museums", limit=3)
        self.assertEqual(response.status_code, 200, response.text)
        data = response.json()
        self.assertEqual(data["source"], "Geoapify")
        self.assertEqual(data["city"]["sourceId"], "city-minsk")
        place = data["places"][0]
        self.assertEqual(set(place), {"source", "sourceId", "name", "address", "latitude", "longitude",
                                     "categories", "distanceMeters", "description", "sourceUrl"})
        self.assertIsNone(place["address"])
        self.assertIsNone(place["sourceUrl"])
        self.assertEqual(response.headers["cache-control"], "no-store")
        calls = self.transport.get.call_args_list
        self.assertEqual(calls[0].args[1]["filter"], "countrycode:by")
        self.assertEqual(calls[0].args[1]["bias"], "countrycode:none")
        self.assertEqual(calls[1].args[1]["filter"], "place:city-minsk")
        self.assertEqual(calls[1].args[1]["categories"], "entertainment.museum")
        self.assertEqual(calls[1].args[1]["limit"], 3)

    def test_health_is_liveness_and_does_not_call_sources(self):
        self.assertEqual(self.client.get("/health").json(), {"status": "ok"})
        self.transport.get.assert_not_called()

    def test_all_internal_routes_require_one_correct_key(self):
        for path in [SEARCH, "/internal/places/cities", "/internal/places/categories", IMPORT]:
            for headers in [{}, {"X-Internal-Api-Key": "wrong"},
                            [("X-Internal-Api-Key", KEY), ("X-Internal-Api-Key", KEY)]]:
                with self.subTest(path=path, headers_type=type(headers).__name__):
                    response = self.client.get(path, headers=headers)
                    self.assertEqual(response.status_code, 401)
                    self.assertEqual(set(response.json()), {"code", "message", "candidates"})
        self.transport.get.assert_not_called()

    def test_categories_are_stable_public_codes(self):
        response = self.client.get("/internal/places/categories", headers=HEADERS)
        self.assertEqual(response.status_code, 200)
        self.assertEqual({x["code"] for x in response.json()["categories"]},
                         {"sights", "museums", "parks", "culture", "entertainment"})
        self.transport.get.assert_not_called()

    def test_invalid_queries_never_call_provider(self):
        for params in [{"city": ""}, {"city": "   "}, {"city": "Minsk\n"}, {"city": "x" * 201},
                       {"countryCode": "BLR"}, {"countryCode": "1a"}, {"limit": "true"},
                       {"limit": "1.0"}, {"limit": "-1"}, {"limit": "21"}, {"limit": "0"},
                       {"category": "unknown"}, {"sort": "price"}, {"cityId": "id|injection"},
                       {"country_code": "by"}, {"latitude": "53.9"}]:
            with self.subTest(params=params):
                response = self.search(**params)
                self.assertEqual(response.status_code, 400, response.text)
        self.transport.get.assert_not_called()

    def test_duplicate_parameters_and_unknown_import_query_are_rejected(self):
        response = self.client.get(SEARCH + "?city=Minsk&city=Paris", headers=HEADERS)
        self.assertEqual(response.status_code, 400)
        response = self.client.post(IMPORT + "?unknown=1", json={"sourceUrl": "https://en.wikipedia.org/wiki/Eiffel_Tower"}, headers=HEADERS)
        self.assertEqual(response.status_code, 400)
        self.transport.get.assert_not_called()

    def test_empty_places_are_200_but_city_not_found_is_404(self):
        self.places_payload = collection([])
        self.assertEqual(self.search().json()["places"], [])
        self.service._city_cache.clear()
        self.city_payload = collection([])
        self.assertEqual(self.search().status_code, 404)
        response = self.client.get("/internal/places/cities?query=Unknown", headers=HEADERS)
        self.assertEqual(response.status_code, 200)
        self.assertEqual(response.json()["cities"], [])

    def test_ambiguity_can_be_resolved_using_returned_id_without_regeocoding(self):
        self.city_payload = collection([city_feature(), city_feature("city-other", "Other Minsk")])
        response = self.search()
        self.assertEqual(response.status_code, 409, response.text)
        candidates = response.json()["candidates"]
        self.assertEqual(len(candidates), 2)
        response = self.search(cityId=candidates[1]["sourceId"])
        self.assertEqual(response.status_code, 200, response.text)
        self.assertEqual(response.json()["city"]["sourceId"], "city-other")
        geocodes = [call for call in self.transport.get.call_args_list if "/geocode/" in call.args[0]]
        self.assertEqual(len(geocodes), 1)

    def test_low_confidence_requires_selection_and_unknown_id_cannot_be_used(self):
        self.city_payload = collection([city_feature(confidence=0.7)])
        self.assertEqual(self.search().status_code, 409)
        self.assertEqual(self.search(cityId="forged-city").status_code, 404)
        self.assertEqual(len(self.transport.get.call_args_list), 1)

    def test_sorting_distance_name_and_provider_order(self):
        self.places_payload = collection([place_feature("Zulu", None), place_feature("Beta", 30),
                                          place_feature("Alpha", 10), place_feature("Tie", 30)])
        for sort, expected in [("distance", ["Alpha", "Beta", "Tie", "Zulu"]),
                               ("name", ["Alpha", "Beta", "Tie", "Zulu"]),
                               ("provider", ["Zulu", "Beta", "Alpha", "Tie"])]:
            with self.subTest(sort=sort):
                response = self.search(sort=sort)
                self.assertEqual(response.status_code, 200)
                self.assertEqual([p["name"] for p in response.json()["places"]], expected)

    def test_one_corrupt_record_fails_entire_search(self):
        self.places_payload = collection([place_feature(), place_feature(lat=True)])
        response = self.search()
        self.assertEqual(response.status_code, 502)
        self.assertNotIn("places", response.json())

    def test_provider_errors_have_distinct_statuses_and_do_not_leak_details(self):
        for exc, status in [(ProviderTimeoutError(KEY), 504), (ProviderUnavailableError(KEY), 503),
                            (ProviderError(KEY), 502)]:
            with self.subTest(error=type(exc).__name__):
                self.transport.get.side_effect = exc
                response = self.search()
                self.assertEqual(response.status_code, status)
                self.assertNotIn(KEY, response.text)

    def test_unexpected_error_is_sanitized_in_response_and_logs(self):
        self.transport.get.side_effect = RuntimeError("https://example.test?apiKey=" + KEY)
        with self.assertLogs("app.api", level="ERROR") as logs:
            response = self.search()
        self.assertEqual(response.status_code, 500)
        self.assertNotIn(KEY, response.text + " ".join(logs.output))
        self.assertNotIn("https://", " ".join(logs.output))

    def test_concurrency_overload_is_503_and_capacity_is_released_after_error(self):
        for _ in range(self.settings.max_concurrent_requests):
            self.service.slots.acquire()
        try:
            response = self.search()
            self.assertEqual(response.status_code, 503)
            self.assertEqual(response.headers["retry-after"], "1")
            self.transport.get.assert_not_called()
        finally:
            for _ in range(self.settings.max_concurrent_requests):
                self.service.slots.release()
        self.city_payload = collection([])
        self.assertEqual(self.search().status_code, 404)
        self.city_payload = collection([city_feature()])
        self.service._city_cache.clear()
        self.assertEqual(self.search().status_code, 200)

    def test_wikipedia_import_uses_fixed_api_and_constructed_source_url(self):
        response = self.client.post(IMPORT, json={"sourceUrl": "https://en.m.wikipedia.org/wiki/Eiffel_Tower#History"}, headers=HEADERS)
        self.assertEqual(response.status_code, 200, response.text)
        place = response.json()["place"]
        self.assertEqual(place["sourceId"], "en:123")
        self.assertEqual(place["sourceUrl"], "https://en.wikipedia.org/wiki/Eiffel_Tower")
        self.assertEqual(place["latitude"], 48.8584)
        self.assertEqual(self.transport.get.call_args.args[0], "https://en.wikipedia.org/w/api.php")
        self.assertEqual(self.transport.get.call_args.args[1]["titles"], "Eiffel Tower")

    def test_unsafe_or_unsupported_urls_never_reach_network(self):
        urls = ["http://en.wikipedia.org/wiki/Test", "https://127.0.0.1/wiki/Test", "https://localhost/wiki/Test",
                "https://169.254.169.254/wiki/Test", "file:///etc/passwd", "https://en.wikipedia.org.evil.test/wiki/Test",
                "https://user@en.wikipedia.org/wiki/Test", "https://@en.wikipedia.org/wiki/Test",
                "https://en.wikipedia.org:8443/wiki/Test", "https://en.wikipedia.org/w/api.php",
                "https://en.wikipedia.org/wiki/Test?redirect=https://localhost", "//en.wikipedia.org/wiki/Test",
                "https://en.wikipedia.org/wiki/A%7CB", "https://en.wikipedia.org/wiki/%252e%252e",
                "https://en.wikipedia.org/wiki/%00A", "https://en.wikipedia.org/wiki/../Test",
                "https://en.wikipedia.org/wiki/", "https://ru.wikipedia.org\\@localhost/wiki/Test"]
        for url in urls:
            with self.subTest(url=url):
                response = self.client.post(IMPORT, json={"sourceUrl": url}, headers=HEADERS)
                self.assertEqual(response.status_code, 422, response.text)
        self.transport.get.assert_not_called()

    def test_wikipedia_missing_page_and_non_places(self):
        for extra, status in [({"missing": True}, 404), ({"coordinates": []}, 422),
                              ({"ns": 1}, 422), ({"pageprops": {"disambiguation": ""}}, 422),
                              ({"coordinates": [{"lat": 1, "lon": 2, "globe": "moon"}]}, 422),
                              ({"coordinates": [{"lat": 200, "lon": 2}]}, 502)]:
            with self.subTest(extra=extra):
                self.wiki_payload = wiki_page(**extra)
                response = self.client.post(IMPORT, json={"sourceUrl": "https://en.wikipedia.org/wiki/Test"}, headers=HEADERS)
                self.assertEqual(response.status_code, status, response.text)

    def test_import_mime_json_size_and_fields_are_validated(self):
        for body in [{}, {"sourceUrl": 123}, {"sourceUrl": "x", "extra": True}, {"sourceUrl": "x" * 2049},
                     {"url": "https://en.wikipedia.org/wiki/Test"},
                     {"source_url": "https://en.wikipedia.org/wiki/Test"}]:
            with self.subTest(body_type=type(body).__name__):
                self.assertEqual(self.client.post(IMPORT, json=body, headers=HEADERS).status_code, 400)
        for body in [b'{"sourceUrl":', b'{"sourceUrl":"a","sourceUrl":"b"}', b'{"sourceUrl":NaN}']:
            response = self.client.post(IMPORT, content=body, headers={**HEADERS, "Content-Type": "application/json"})
            self.assertEqual(response.status_code, 400)
        self.assertEqual(self.client.post(IMPORT, content="plain", headers=HEADERS).status_code, 415)
        response = self.client.post(IMPORT, content=b"x" * 9000, headers={**HEADERS, "Content-Type": "application/json"})
        self.assertEqual(response.status_code, 413)
        response = self.client.post(IMPORT, content=iter([b"x" * 5000, b"y" * 5000]),
                                    headers={**HEADERS, "Content-Type": "application/json"})
        self.assertEqual(response.status_code, 413)
        self.transport.get.assert_not_called()

    def test_unknown_route_and_method_have_normalized_errors_without_redirect(self):
        self.assertEqual(self.client.get(SEARCH + "/", headers=HEADERS, follow_redirects=False).status_code, 404)
        self.assertEqual(self.client.delete(SEARCH, headers=HEADERS).status_code, 405)

    def test_openapi_exposes_header_security_and_required_nullable_fields(self):
        schema = self.client.get("/openapi.json").json()
        self.assertEqual(schema["components"]["securitySchemes"]["APIKeyHeader"]["name"], "X-Internal-Api-Key")
        place = schema["components"]["schemas"]["Place"]
        self.assertEqual(set(place["required"]), set(place["properties"]))
        self.assertIn("sourceUrl", place["required"])


if __name__ == "__main__":
    unittest.main()
