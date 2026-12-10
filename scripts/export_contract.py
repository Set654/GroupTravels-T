"""Экспортировать OpenAPI без сетевых обращений и настоящих ключей."""

import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from app.api import create_app
from app.settings import Settings


def export():
    app = create_app(Settings(internal_api_key="openapi-placeholder-" + "x" * 40))
    path = ROOT / "docs" / "openapi.json"
    path.parent.mkdir(exist_ok=True)
    path.write_text(json.dumps(app.openapi(), ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print("Exported docs/openapi.json; no provider requests made.")


if __name__ == "__main__":
    export()
