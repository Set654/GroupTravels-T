"""Проверка настоящего HTTP-сервера; --live расходует квоту провайдеров."""

import argparse
import json
import secrets
import socket
import sys
import threading
import time
from dataclasses import replace
from pathlib import Path

import requests
import uvicorn

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from app.api import create_app
from app.settings import Settings


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--live", action="store_true", help="Выполнить реальные поиски и импорт Wikipedia")
    args = parser.parse_args()
    settings = replace(Settings.from_env(), internal_api_key=secrets.token_hex(32))
    server = uvicorn.Server(uvicorn.Config(create_app(settings), log_level="critical", access_log=False))
    listener = socket.socket()
    listener.bind(("127.0.0.1", 0))
    base = f"http://127.0.0.1:{listener.getsockname()[1]}"
    thread = threading.Thread(target=server.run, kwargs={"sockets": [listener]}, daemon=True)
    headers = {"X-Internal-Api-Key": settings.internal_api_key}
    rows = []

    def check(method, path, expected, **kwargs):
        response = requests.request(method, base + path, timeout=(3, 35), allow_redirects=False, **kwargs)
        if response.status_code != expected:
            code = response.json().get("code", "unknown")
            raise RuntimeError(f"{path}: expected {expected}, got {response.status_code}, code={code}")
        return response.json()

    try:
        thread.start()
        deadline = time.monotonic() + 10
        while not server.started:
            if not thread.is_alive() or time.monotonic() > deadline:
                raise RuntimeError("Local server did not start")
            time.sleep(0.05)
        check("GET", "/health", 200)
        rows.append({"case": "health", "status": 200})
        check("GET", "/internal/places/categories", 401)
        rows.append({"case": "missing_key", "status": 401})
        check("GET", "/internal/places/search", 400, headers=headers,
              params={"city": "Minsk", "limit": 21})
        rows.append({"case": "invalid_limit", "status": 400})
        check("POST", "/internal/places/import", 422, headers=headers,
              json={"sourceUrl": "https://127.0.0.1/private"})
        rows.append({"case": "ssrf_url_rejected", "status": 422})
        if args.live:
            for city, country in [("Минск", "by"), ("Париж", "fr"), ("Санкт-Петербург", "ru")]:
                cities = check("GET", "/internal/places/cities", 200, headers=headers,
                               params={"query": city, "countryCode": country})["cities"]
                if not cities:
                    raise RuntimeError("Live city lookup returned no candidates")
                # Для технической проверки явно выбираем первый вариант; UI предлагает выбор пользователю.
                data = check("GET", "/internal/places/search", 200, headers=headers,
                             params={"city": city, "countryCode": country,
                                     "cityId": cities[0]["sourceId"], "limit": 3})
                if not data["places"]:
                    raise RuntimeError("Live place search returned no places")
                rows.append({"case": "live_city_search", "countryCode": country,
                             "city": city, "status": 200, "placesCount": len(data["places"]),
                             "names": [place["name"] for place in data["places"]]})
            data = check("POST", "/internal/places/import", 200, headers=headers,
                         json={"sourceUrl": "https://en.wikipedia.org/wiki/Eiffel_Tower"})
            rows.append({"case": "live_wikipedia_import", "status": 200,
                         "name": data["place"]["name"], "source": data["place"]["source"]})
        for row in rows:
            print(json.dumps(row, ensure_ascii=True))
        output = ROOT / "dist"
        output.mkdir(exist_ok=True)
        filename = "smoke-live.json" if args.live else "smoke-local.json"
        (output / filename).write_text(json.dumps(rows, ensure_ascii=False, indent=2), encoding="utf-8")
    finally:
        server.should_exit = True
        thread.join(timeout=5)
        listener.close()


if __name__ == "__main__":
    main()
