"""Внутренний HTTP API сервиса мест. Пользователи и поездки принадлежат C#."""

import hmac
import json
import logging
from typing import Annotated

from fastapi import Depends, FastAPI, Query
from fastapi.exceptions import RequestValidationError, ResponseValidationError
from fastapi.responses import JSONResponse
from fastapi.security import APIKeyHeader
from pydantic import ValidationError
from starlette.exceptions import HTTPException

from app.errors import (ConfigurationError, PlaceNotFoundError, PlaceNotImportableError,
                    ProviderError, ProviderTimeoutError, ProviderUnavailableError,
                    ServiceBusyError, UnsupportedPlaceUrl)
from app.geocoding import CityNotFoundError, CitySelectionRequiredError
from app.normalization import PlaceNormalizationError
from app.schemas import (CategoryItem, CategoryResponse, CityLookup, CityResponse,
                     ErrorResponse, HealthResponse, ImportRequest, ImportResponse,
                     SearchQuery, SearchResponse)
from app.service import AttractionService, CATEGORIES
from app.settings import Settings
from app.transport import _reject_constant, _unique_object

logger = logging.getLogger(__name__)
api_key_header = APIKeyHeader(name="X-Internal-Api-Key", auto_error=False)


def error(status, code, message, candidates=None):
    payload = ErrorResponse(code=code, message=message, candidates=candidates or [])
    return JSONResponse(status_code=status, content=payload.model_dump(mode="json", by_alias=True),
                        headers={"Cache-Control": "no-store"})


class InternalBoundary:
    """Авторизация до чтения тела, ограничение JSON и одинаковые ошибки."""

    def __init__(self, app, settings):
        self.app = app
        self.settings = settings

    async def __call__(self, scope, receive, send):
        if scope["type"] != "http":
            return await self.app(scope, receive, send)
        headers = scope.get("headers", [])
        internal = scope["path"].startswith("/internal/")
        if internal:
            keys = [value for name, value in headers if name.lower() == b"x-internal-api-key"]
            if len(keys) != 1 or not hmac.compare_digest(keys[0], self.settings.internal_api_key.encode("ascii")):
                return await error(401, "UNAUTHORIZED", "Неверный внутренний ключ.")(scope, receive, send)
            # Неоднозначные параметры не интерпретируются по принципу «последний победил».
            from urllib.parse import parse_qsl
            names = [name for name, _ in parse_qsl(scope.get("query_string", b"").decode("latin-1"), keep_blank_values=True)]
            allowed = {
                "/internal/places/cities": {"query", "countryCode"},
                "/internal/places/search": {"city", "countryCode", "cityId", "category", "limit", "sort"},
                "/internal/places/categories": set(), "/internal/places/import": set(),
            }.get(scope["path"])
            if (len(scope.get("query_string", b"")) > 8192 or len(names) != len(set(names))
                    or (allowed is not None and not set(names) <= allowed)):
                return await error(400, "INVALID_PLACE_PARAMETERS", "Некорректные или повторяющиеся параметры.")(scope, receive, send)
        if scope["path"] == "/internal/places/import" and scope["method"] == "POST":
            content_types = [value for name, value in headers if name.lower() == b"content-type"]
            if len(content_types) != 1 or content_types[0].split(b";", 1)[0].strip().lower() != b"application/json":
                return await error(415, "UNSUPPORTED_MEDIA_TYPE", "Ожидается application/json.")(scope, receive, send)
            lengths = [value for name, value in headers if name.lower() == b"content-length"]
            if lengths and (len(lengths) != 1 or not lengths[0].isdigit() or len(lengths[0]) > 10):
                return await error(400, "INVALID_PLACE_PARAMETERS", "Некорректный Content-Length.")(scope, receive, send)
            if lengths and int(lengths[0]) > self.settings.max_request_bytes:
                return await error(413, "REQUEST_TOO_LARGE", "Тело запроса слишком большое.")(scope, receive, send)
            body = bytearray()
            while True:
                message = await receive()
                if message["type"] == "http.disconnect":
                    return
                chunk = message.get("body", b"")
                if len(body) + len(chunk) > self.settings.max_request_bytes:
                    return await error(413, "REQUEST_TOO_LARGE", "Тело запроса слишком большое.")(scope, receive, send)
                body.extend(chunk)
                if not message.get("more_body", False):
                    break
            try:
                json.loads(body, object_pairs_hook=_unique_object, parse_constant=_reject_constant)
            except (ValueError, UnicodeError, RecursionError):
                return await error(400, "INVALID_PLACE_PARAMETERS", "Некорректный JSON.")(scope, receive, send)
            consumed = False
            original_receive = receive

            async def body_receive():
                nonlocal consumed
                if not consumed:
                    consumed = True
                    return {"type": "http.request", "body": bytes(body), "more_body": False}
                return await original_receive()

            receive = body_receive

        response_started = False

        async def no_store_send(message):
            nonlocal response_started
            if message["type"] == "http.response.start":
                response_started = True
                message["headers"] = [(k, v) for k, v in message.get("headers", []) if k.lower() != b"cache-control"]
                message["headers"].append((b"cache-control", b"no-store"))
            await send(message)

        try:
            await self.app(scope, receive, no_store_send)
        except Exception as exc:
            # Не передаём сырое исключение Uvicorn, где оно попало бы в traceback.
            logger.error("Unhandled places exception: %s", type(exc).__name__)
            if response_started:
                raise RuntimeError("Response delivery failed") from None
            await error(500, "INTERNAL_ERROR", "Внутренняя ошибка сервиса.")(scope, receive, send)


def create_app(settings=None, service=None):
    settings = settings if settings is not None else Settings.from_env()
    app = FastAPI(title="T-Travel Places Internal API", version="1.0.0",
                  description="Реализованное предложение контракта; согласование C# стороной ещё требуется.",
                  redirect_slashes=False)
    app.state.settings = settings
    app.state.place_service = service if service is not None else AttractionService(settings)
    app.add_middleware(InternalBoundary, settings=settings)

    @app.exception_handler(RequestValidationError)
    async def invalid_parameters(request, exc):
        return error(400, "INVALID_PLACE_PARAMETERS", "Некорректные параметры запроса.")

    @app.exception_handler(HTTPException)
    async def http_error(request, exc):
        if exc.status_code == 404:
            return error(404, "NOT_FOUND", "Маршрут не найден.")
        if exc.status_code == 405:
            result = error(405, "METHOD_NOT_ALLOWED", "Метод не поддерживается.")
            if exc.headers:
                result.headers.update(exc.headers)
            return result
        return error(exc.status_code, "INVALID_PLACE_PARAMETERS", "Некорректный HTTP-запрос.")

    @app.exception_handler(ResponseValidationError)
    async def invalid_response(request, exc):
        return error(502, "PLACE_PROVIDER_ERROR", "Некорректный результат источника.")

    def invoke(operation, argument):
        try:
            return operation(argument)
        except CitySelectionRequiredError as exc:
            return error(409, "CITY_SELECTION_REQUIRED", "Выберите город из вариантов.", exc.candidates)
        except CityNotFoundError:
            return error(404, "CITY_NOT_FOUND", "Город не найден среди результатов запроса.")
        except PlaceNotFoundError:
            return error(404, "PLACE_NOT_FOUND", "Статья не найдена.")
        except UnsupportedPlaceUrl:
            return error(422, "UNSUPPORTED_PLACE_URL", "Поддерживается ссылка на статью Wikipedia из разрешённого списка языков.")
        except PlaceNotImportableError:
            return error(422, "PLACE_NOT_IMPORTABLE", "Нужна статья об одном месте с координатами Земли.")
        except (ConfigurationError, ProviderUnavailableError):
            return error(503, "PLACE_SERVICE_UNAVAILABLE", "Источник мест недоступен или не настроен.")
        except ServiceBusyError:
            result = error(503, "PLACE_SERVICE_UNAVAILABLE", "Сервис занят. Повторите запрос позже.")
            result.headers["Retry-After"] = "1"
            return result
        except ProviderTimeoutError:
            return error(504, "PLACE_REQUEST_TIMEOUT", "Источник не ответил вовремя.")
        except (ProviderError, PlaceNormalizationError, ValidationError, ResponseValidationError):
            return error(502, "PLACE_PROVIDER_ERROR", "Не удалось получить корректные данные источника.")

    common = {status: {"model": ErrorResponse} for status in (400, 401, 500, 502, 503, 504)}
    protected = [Depends(api_key_header)]

    @app.get("/health", response_model=HealthResponse)
    def health():
        return HealthResponse()

    @app.get("/internal/places/categories", response_model=CategoryResponse,
             dependencies=protected, responses={401: {"model": ErrorResponse}})
    def categories():
        return CategoryResponse(categories=[CategoryItem(code=code, name=value[0]) for code, value in CATEGORIES.items()])

    @app.get("/internal/places/cities", response_model=CityResponse,
             dependencies=protected, responses=common)
    def cities(query: Annotated[CityLookup, Query()]):
        return invoke(app.state.place_service.cities, query)

    @app.get("/internal/places/search", response_model=SearchResponse,
             dependencies=protected, responses={**common, 404: {"model": ErrorResponse}, 409: {"model": ErrorResponse}})
    def search(query: Annotated[SearchQuery, Query()]):
        return invoke(app.state.place_service.search, query)

    @app.post("/internal/places/import", response_model=ImportResponse,
              dependencies=protected, responses={**common, 404: {"model": ErrorResponse},
                                                 413: {"model": ErrorResponse}, 415: {"model": ErrorResponse},
                                                 422: {"model": ErrorResponse}})
    def import_place(body: ImportRequest):
        return invoke(app.state.place_service.import_place, body)

    default_openapi = app.openapi

    def openapi():
        schema = default_openapi()
        # FastAPI по умолчанию описывает 422 для query, у нас вход даёт 400.
        for path in ("/internal/places/search", "/internal/places/cities"):
            schema["paths"][path]["get"]["responses"].pop("422", None)
        return schema

    app.openapi = openapi
    return app
