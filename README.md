# Сервис мест и достопримечательностей

Поиск мест по названию города через Geoapify и импорт карточек из Wikipedia.
Python 3.12, порт 8001.

## Настройки

Настройки в `.env`, шаблон: `.env.example`. Обязательны два ключа;
остальные параметры можно оставить по умолчанию.

| Переменная | Что указать |
| --- | --- |
| GEOAPIFY_API_KEY | Ключ Geoapify для поиска городов и мест. |
| INTERNAL_API_KEY | 32–256 печатных ASCII-символов без пробелов. Передаётся в `X-Internal-Api-Key`, отличается от ключа Geoapify. |
| CONNECT_TIMEOUT_SECONDS | `3`, подключение к источнику, с. |
| READ_TIMEOUT_SECONDS | `10`, ожидание данных от источника, с. |
| MAX_CONCURRENT_REQUESTS | `4`, параллельные операции на процесс. |
| PROVIDER_REQUESTS_PER_SECOND | `4`, исходящие запросы/с на процесс. |
| CITY_CACHE_SECONDS | `600`, кэш поиска города, с. |

## Запуск локально

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
.\.venv\Scripts\python.exe scripts/configure_local.py
```

`configure_local.py` добавляет отсутствующий внутренний ключ, сохраняя
существующие значения. `GEOAPIFY_API_KEY` заполняется вручную.

```powershell
.\.venv\Scripts\python.exe -m uvicorn app.api:create_app --factory --host 127.0.0.1 --port 8001 --workers 1 --no-access-log
```

## Запуск в Docker

```powershell
docker compose up --build -d
```

## Проверка запуска

- `/health`: liveness без обращения к источникам.
- `/docs`: Swagger, авторизация через `X-Internal-Api-Key`.
- `/openapi.json`: контракт API.

Проверка поиска: `GET /internal/places/search?city=Минск&countryCode=by`.
При ответе 409 выберите город из `candidates` и повторите запрос с его `cityId`.
Живой поиск расходует квоту Geoapify.
