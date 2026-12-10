import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from dotenv import dotenv_values

from app.errors import ConfigurationError
from scripts.configure_local import configure
from app.settings import Settings

KEY = "test-internal-key-" + "x" * 40


class TestSettings(unittest.TestCase):
    def test_invalid_keys_and_configuration_are_rejected(self):
        for key in ["", "short", "x" * 257, "x" * 31 + " ", "x" * 31 + "\n", "я" * 40]:
            with self.subTest(key_length=len(key)), self.assertRaises(ConfigurationError):
                Settings(internal_api_key=key)
        for values in [{"read_timeout": float("nan")}, {"connect_timeout": 0},
                       {"max_concurrent_requests": 0}, {"max_concurrent_requests": True},
                       {"provider_requests_per_second": 6}, {"geoapify_api_key": KEY}]:
            with self.subTest(values=values), self.assertRaises(ConfigurationError):
                Settings(internal_api_key=KEY, **values)

    def test_repr_never_contains_keys(self):
        settings = Settings(internal_api_key=KEY, geoapify_api_key="provider-secret-test")
        self.assertNotIn(KEY, repr(settings))
        self.assertNotIn("provider-secret-test", repr(settings))

    def test_environment_overrides_dotenv_and_invalid_numbers_are_sanitized(self):
        with patch.dict("os.environ", {"INTERNAL_API_KEY": KEY, "CONNECT_TIMEOUT_SECONDS": "2"}):
            self.assertEqual(Settings.from_env().connect_timeout, 2)
        with patch.dict("os.environ", {"INTERNAL_API_KEY": KEY, "CONNECT_TIMEOUT_SECONDS": "secret-invalid-value"}):
            with self.assertRaises(ConfigurationError) as caught:
                Settings.from_env()
        self.assertNotIn("secret-invalid-value", str(caught.exception))

    def test_key_configuration_preserves_provider_key_and_is_idempotent(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / ".env"
            path.write_text("GEOAPIFY_API_KEY=provider-test\nINTERNAL_API_KEY=\n", encoding="utf-8")
            self.assertTrue(configure(path))
            values = dotenv_values(path)
            self.assertEqual(values["GEOAPIFY_API_KEY"], "provider-test")
            self.assertEqual(len(values["INTERNAL_API_KEY"]), 64)
            original = path.read_bytes()
            self.assertFalse(configure(path))
            self.assertEqual(path.read_bytes(), original)
