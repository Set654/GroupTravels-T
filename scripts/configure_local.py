"""Добавить внутренний ключ, сохранив существующий .env и ключ Geoapify."""

import secrets
from pathlib import Path

from dotenv import dotenv_values, set_key


def configure(path):
    if path.exists():
        values = dotenv_values(path)
        if values.get("INTERNAL_API_KEY"):
            return False
    else:
        path.write_text("GEOAPIFY_API_KEY=\n", encoding="utf-8")
    set_key(path, "INTERNAL_API_KEY", secrets.token_hex(32), quote_mode="never")
    return True


def main():
    changed = configure(Path(__file__).resolve().parents[1] / ".env")
    print("INTERNAL_API_KEY added to local .env; value is not printed." if changed else
          "INTERNAL_API_KEY already configured; .env unchanged.")


if __name__ == "__main__":
    main()
