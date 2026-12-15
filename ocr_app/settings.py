"""Настройки именно OCR; .env сервиса билетов не читается."""
from dataclasses import dataclass, field
import os
from pathlib import Path

from dotenv import dotenv_values

ROOT = Path(__file__).resolve().parents[1]
MAX_FILE_BYTES = 10 * 1024 * 1024
MAX_BODY_BYTES = MAX_FILE_BYTES + 64 * 1024
MAX_PIXELS = 20_000_000
MAX_SIDE = 10_000
MAX_MODEL_RESPONSE_BYTES = 256 * 1024


@dataclass(frozen=True)
class Settings:
    internal_api_key: str
    proxyapi_api_key: str = field(default='', repr=False)
    proxyapi_model: str = 'qwen/qwen4-35b-a3b'
    max_completion_tokens: int = 8192
    timeout_seconds: float = 50
    runtime_directory: Path = ROOT/'.runtime'

    def __post_init__(self):
        if not 1 <= self.max_completion_tokens <= 65536:
            raise ValueError('OCR_MAX_COMPLETION_TOKENS must be between 1 and 65536')
        if not self.proxyapi_model or not self.proxyapi_model.isascii() or any(c.isspace() for c in self.proxyapi_model):
            raise ValueError('PROXYAPI_MODEL must be a non-empty model identifier')
        key = self.internal_api_key
        if (not isinstance(key, str) or not 32 <= len(key) <= 256
                or not key.isascii() or any(not 33 <= ord(c) <= 126 for c in key)):
            raise ValueError('OCR INTERNAL_API_KEY must contain 32-256 printable ASCII characters without spaces')
        if not 0 < self.timeout_seconds <= 50:
            raise ValueError('OCR_TIMEOUT_SECONDS must be greater than 0 and no greater than 50')

    @classmethod
    def from_env(cls):
        env = {**dotenv_values(ROOT/'.env'), **os.environ}

        def path(name, default):
            value = Path(env.get(name) or default).expanduser()
            return value if value.is_absolute() else ROOT/value

        return cls(
            internal_api_key=env.get('INTERNAL_API_KEY') or '',
            proxyapi_api_key=env.get('PROXYAPI_API_KEY') or '',
            proxyapi_model=env.get('PROXYAPI_MODEL') or 'qwen/qwen4-35b-a3b',
            max_completion_tokens=int(env.get('OCR_MAX_COMPLETION_TOKENS') or 8192),
            timeout_seconds=float(env.get('OCR_TIMEOUT_SECONDS') or 50),
            runtime_directory=path('OCR_RUNTIME_DIRECTORY', '.runtime'),
        )
