import json
import unittest
from unittest.mock import Mock, patch

import requests
from urllib3.exceptions import ReadTimeoutError

from app.errors import ProviderError, ProviderTimeoutError, ProviderUnavailableError
from app.settings import Settings
from app.transport import JsonTransport

URL = "https://api.geoapify.com/v2/places"
SECRET = "not-a-real-provider-secret"


def response(body=b'{"features":[]}', status=200, **headers):
    result = Mock()
    result.__enter__ = Mock(return_value=result)
    result.__exit__ = Mock(return_value=False)
    result.status_code = status
    result.headers = {"Content-Type": "application/json", **headers}
    result.iter_content.return_value = [body]
    return result


class TestTransport(unittest.TestCase):
    def setUp(self):
        self.settings = Settings(internal_api_key="internal-test-" + "x" * 40, max_response_bytes=1024)
        self.client = JsonTransport(self.settings)
        self.client._wait_for_slot = Mock()

    def test_fixed_endpoint_timeouts_redirect_policy_and_response_close(self):
        reply = response()
        with patch("app.transport.requests.get", return_value=reply) as get:
            self.assertEqual(self.client.get(URL, {"apiKey": SECRET}), {"features": []})
        self.assertEqual(get.call_args.args[0], URL)
        self.assertEqual(get.call_args.kwargs["timeout"], (3, 10))
        self.assertIs(get.call_args.kwargs["allow_redirects"], False)
        self.assertIs(get.call_args.kwargs["stream"], True)
        reply.__exit__.assert_called_once()

    def test_arbitrary_endpoint_never_reaches_network(self):
        with patch("app.transport.requests.get") as get:
            for url in ["https://127.0.0.1/", "https://example.org", URL + "/", "http://api.geoapify.com/v2/places"]:
                with self.subTest(url=url), self.assertRaises(ProviderError):
                    self.client.get(url, {})
            get.assert_not_called()

    def test_redirects_and_http_errors_are_not_successful_empty_results(self):
        for status in [301, 302, 307, 400, 401, 403, 429, 500, 503]:
            with self.subTest(status=status), patch("app.transport.requests.get", return_value=response(status=status)):
                with self.assertRaises(ProviderError):
                    self.client.get(URL, {})

    def test_size_limit_works_for_declared_and_streamed_responses(self):
        for reply in [response(**{"Content-Length": "1025"}), response(body=b"x" * 1025),
                      response(**{"Content-Length": "-1"}), response(**{"Content-Length": "invalid"})]:
            with patch("app.transport.requests.get", return_value=reply), self.assertRaises(ProviderError):
                self.client.get(URL, {})
            reply.__exit__.assert_called_once()

    def test_invalid_json_mime_duplicate_keys_and_nonfinite_constants_are_rejected(self):
        replies = [response(b"invalid"), response(b"[]"), response(b"null"), response(b'{"a":1,"a":2}'),
                   response(b'{"a":NaN}'), response(b'{"a":Infinity}'),
                   response(**{"Content-Type": "text/html"})]
        for reply in replies:
            with self.subTest(body=reply.iter_content.return_value), patch("app.transport.requests.get", return_value=reply):
                with self.assertRaises(ProviderError):
                    self.client.get(URL, {})

    def test_network_failures_are_sanitized_and_distinguished(self):
        for exception, expected in [(requests.Timeout(SECRET), ProviderTimeoutError),
                                    (requests.ConnectionError(SECRET), ProviderUnavailableError),
                                    (requests.RequestException(SECRET), ProviderError)]:
            with self.subTest(error=type(exception).__name__), patch("app.transport.requests.get", side_effect=exception):
                with self.assertRaises(expected) as caught:
                    self.client.get(URL, {"apiKey": SECRET})
                self.assertNotIn(SECRET, str(caught.exception))
                self.assertTrue(caught.exception.__suppress_context__)

    def test_read_timeout_wrapped_by_requests_remains_timeout(self):
        reply = response()
        reply.iter_content.side_effect = requests.ConnectionError(ReadTimeoutError(None, "/", SECRET))
        with patch("app.transport.requests.get", return_value=reply), self.assertRaises(ProviderTimeoutError):
            self.client.get(URL, {})

    def test_broken_body_is_a_bad_response_not_connection_unavailable(self):
        reply = response()
        reply.iter_content.side_effect = requests.ConnectionError(SECRET)
        with patch("app.transport.requests.get", return_value=reply), self.assertRaises(ProviderError) as caught:
            self.client.get(URL, {})
        self.assertNotIsInstance(caught.exception, ProviderUnavailableError)

    def test_provider_requests_are_spaced_with_one_shared_limiter(self):
        client = JsonTransport(self.settings)
        with patch("app.transport.time.monotonic", return_value=100), patch("app.transport.time.sleep") as sleep:
            client._wait_for_slot()
            client._wait_for_slot()
            client._wait_for_slot()
        self.assertEqual([call.args[0] for call in sleep.call_args_list], [0.25, 0.5])
