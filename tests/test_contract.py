import json
import unittest
from pathlib import Path
from unittest.mock import patch

from fastapi.testclient import TestClient

from app.api import create_app
from app.schemas import CityResponse, ErrorResponse, ImportResponse, SearchResponse
from app.service import AttractionService
from app.settings import Settings
from tests.test_http_api import HEADERS, KEY
from tests import test_http_api as fixtures

ROOT = Path(__file__).resolve().parents[1]


class TestContract(unittest.TestCase):
    def test_checked_in_openapi_matches_runtime(self):
        app = create_app(Settings(internal_api_key=KEY))
        expected = json.loads((ROOT / "docs/openapi.json").read_text(encoding="utf-8"))
        self.assertEqual(app.openapi(), expected)

    def test_json_examples_match_models_and_all_nullable_keys_are_present(self):
        for name, model in [("cities.json", CityResponse), ("search-success.json", SearchResponse),
                            ("search-empty.json", SearchResponse), ("import-success.json", ImportResponse),
                            ("city-selection-required.json", ErrorResponse)]:
            with self.subTest(name=name):
                payload = json.loads((ROOT / "examples/responses" / name).read_text(encoding="utf-8"))
                parsed = model.model_validate(payload)
                self.assertEqual(parsed.model_dump(mode="json", by_alias=True), payload)

    def test_missing_provider_configuration_does_not_break_health_or_leak_config(self):
        settings = Settings(internal_api_key=KEY)
        app = create_app(settings)
        client = TestClient(app)
        with patch("app.transport.requests.get") as network:
            self.assertEqual(client.get("/health").status_code, 200)
            response = client.get("/internal/places/search?city=Minsk", headers=HEADERS)
        self.assertEqual(response.status_code, 503)
        network.assert_not_called()

    def test_malformed_service_output_is_a_bad_gateway(self):
        settings = Settings(internal_api_key=KEY)
        service = AttractionService(settings)
        service.search = lambda query: {"source": "Geoapify", "places": None}
        client = TestClient(create_app(settings, service))
        self.assertEqual(client.get("/internal/places/search?city=Minsk", headers=HEADERS).status_code, 502)

    def test_city_cache_expires(self):
        case = fixtures.TestHttpApi()
        case.setUp()
        with patch("app.service.time.monotonic", return_value=100):
            self.assertEqual(case.search().status_code, 200)
            self.assertEqual(case.search().status_code, 200)
        geocodes = lambda: [c for c in case.transport.get.call_args_list if "/geocode/" in c.args[0]]
        self.assertEqual(len(geocodes()), 1)
        with patch("app.service.time.monotonic", return_value=701):
            self.assertEqual(case.search().status_code, 200)
        self.assertEqual(len(geocodes()), 2)

    def test_post_to_search_is_method_not_allowed(self):
        app = create_app(Settings(internal_api_key=KEY))
        self.assertEqual(TestClient(app).post("/internal/places/search", headers=HEADERS).status_code, 405)
