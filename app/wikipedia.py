"""Импорт только статей Wikipedia; пользовательские URL не открываются."""

import re
from urllib.parse import quote, unquote, urlsplit

from app.errors import PlaceNotFoundError, PlaceNotImportableError, ProviderError, UnsupportedPlaceUrl
from app.schemas import Place
from app.transport import WIKIPEDIA_LANGUAGES


def parse_wikipedia_url(url):
    if (not isinstance(url, str) or not 1 <= len(url) <= 2048
            or re.search(r"[\s\\\x00-\x1f\x7f]", url)):
        raise UnsupportedPlaceUrl("Неподдерживаемая ссылка.")
    try:
        parts = urlsplit(url)
        if (parts.scheme != "https" or parts.username is not None or parts.password is not None
                or parts.port not in (None, 443) or parts.query):
            raise ValueError
        language = next((lang for lang in WIKIPEDIA_LANGUAGES
                         if parts.hostname in (f"{lang}.wikipedia.org", f"{lang}.m.wikipedia.org")), None)
        if language is None or not parts.path.startswith("/wiki/"):
            raise ValueError
        title = unquote(parts.path[len("/wiki/"):], encoding="utf-8", errors="strict").replace("_", " ")
        if (not title.strip() or len(title) > 500 or re.search(r"[|#\\\x00-\x1f\x7f]", title)
                or re.search(r"%[0-9a-fA-F]{2}", title)
                or any(segment in (".", "..") for segment in title.split("/"))):
            raise ValueError
    except (ValueError, UnicodeError):
        raise UnsupportedPlaceUrl("Поддерживаются только ссылки на статьи Wikipedia.") from None
    return language, title


def import_wikipedia(url, transport):
    language, title = parse_wikipedia_url(url)
    data = transport.get(f"https://{language}.wikipedia.org/w/api.php", {
        "action": "query", "format": "json", "formatversion": 2,
        "prop": "extracts|coordinates|pageprops", "titles": title, "redirects": 1,
        "exintro": 1, "explaintext": 1, "exchars": 500,
        "coprimary": "primary", "colimit": 1,
        "ppprop": "disambiguation", "maxlag": 5,
    })
    query = data.get("query")
    pages = query.get("pages") if isinstance(query, dict) else None
    if "error" in data or not isinstance(pages, list) or len(pages) != 1 or not isinstance(pages[0], dict):
        raise ProviderError("Некорректный ответ Wikipedia.")
    page = pages[0]
    if "missing" in page or "invalid" in page:
        raise PlaceNotFoundError("Статья не найдена.")
    namespace = page.get("ns")
    props = page.get("pageprops", {})
    if not isinstance(props, dict):
        raise ProviderError("Некорректные свойства статьи.")
    if isinstance(namespace, bool) or namespace != 0 or "disambiguation" in props:
        raise PlaceNotImportableError("Нужна статья об одном конкретном месте.")
    coordinates = page.get("coordinates")
    if coordinates is None or coordinates == []:
        raise PlaceNotImportableError("У статьи нет координат места.")
    if not isinstance(coordinates, list) or not isinstance(coordinates[0], dict):
        raise ProviderError("Некорректные координаты Wikipedia.")
    if coordinates[0].get("globe", "earth") != "earth":
        raise PlaceNotImportableError("Поддерживаются только места на Земле.")
    canonical_title = page.get("title")
    page_id = page.get("pageid")
    extract = page.get("extract")
    if (not isinstance(canonical_title, str) or not canonical_title.strip()
            or len(canonical_title) > 500 or isinstance(page_id, bool)
            or not isinstance(page_id, int) or page_id <= 0
            or (extract is not None and not isinstance(extract, str))):
        raise ProviderError("Некорректная статья Wikipedia.")
    coordinate = coordinates[0]
    canonical_url = f"https://{language}.wikipedia.org/wiki/" + quote(canonical_title.replace(" ", "_"), safe="()_,-.")
    return Place(
        source="Wikipedia", source_id=f"{language}:{page_id}",
        name=canonical_title, address=None,
        latitude=coordinate.get("lat"), longitude=coordinate.get("lon"),
        categories=[], distance_meters=None,
        description=extract.strip()[:500] or None if extract is not None else None,
        source_url=canonical_url,
    )
