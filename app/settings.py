"""Настройки отдельного процесса сервиса мест."""

import math
import os
from dataclasses import dataclass, field
from pathlib import Path

from dotenv import load_dotenv

from app.errors import ConfigurationError


@dataclass(frozen=True)
class Settings:
    internal_api_key: str = field(repr=False)
    geoapify_api_key: str = field(default="", repr=False)
    connect_timeout: float = 3
    read_timeout: float = 10
    max_concurrent_requests: int = 4
    provider_requests_per_second: float = 4
    city_cache_seconds: int = 600
    max_response_bytes: int = 2 * 1024 * 1024
    max_request_bytes: int = 8192

    def __post_init__(self):
        key = self.internal_api_key
        if (not isinstance(key, str) or not 32 <= len(key) <= 256
                or not key.isascii() or any(not 33 <= ord(c) <= 126 for c in key)):
            raise ConfigurationError("INTERNAL_API_KEY: нужны 32–256 печатных ASCII-символов без пробелов.")
        if not isinstance(self.geoapify_api_key, str):
            raise ConfigurationError("Некорректный GEOAPIFY_API_KEY.")
        if key == self.geoapify_api_key:
            raise ConfigurationError("Внутренний ключ должен отличаться от ключа провайдера.")
        for name, lower, upper in (
            ("connect_timeout", 0.1, 10), ("read_timeout", 0.1, 30),
            ("provider_requests_per_second", 0.1, 5),
        ):
            value = getattr(self, name)
            if (isinstance(value, bool) or not isinstance(value, (int, float))
                    or not math.isfinite(value) or not lower <= value <= upper):
                raise ConfigurationError(f"Некорректная настройка {name}.")
        for name, lower, upper in (
            ("max_concurrent_requests", 1, 16), ("city_cache_seconds", 0, 3600),
            ("max_response_bytes", 1024, 8 * 1024 * 1024),
            ("max_request_bytes", 1024, 65536),
        ):
            value = getattr(self, name)
            if isinstance(value, bool) or not isinstance(value, int) or not lower <= value <= upper:
                raise ConfigurationError(f"Некорректная настройка {name}.")

    @classmethod
    def from_env(cls):
        load_dotenv(Path(__file__).resolve().parents[1] / ".env", override=False)
        try:
            return cls(
                internal_api_key=os.getenv("INTERNAL_API_KEY", ""),
                geoapify_api_key=os.getenv("GEOAPIFY_API_KEY", "").strip(),
                connect_timeout=float(os.getenv("CONNECT_TIMEOUT_SECONDS", "3")),
                read_timeout=float(os.getenv("READ_TIMEOUT_SECONDS", "10")),
                max_concurrent_requests=int(os.getenv("MAX_CONCURRENT_REQUESTS", "4")),
                provider_requests_per_second=float(os.getenv("PROVIDER_REQUESTS_PER_SECOND", "4")),
                city_cache_seconds=int(os.getenv("CITY_CACHE_SECONDS", "600")),
            )
        except (ValueError, OverflowError):
            raise ConfigurationError("Некорректное числовое значение настройки.") from None
