# Сервис мест и достопримечательностей

Отдельный внутренний Python/FastAPI-сервис «Т-Путешествия», ветка
attractions-service. Поиск мест по городу через Geoapify, выбор неоднозначного
города, категории, сортировка и импорт статей Wikipedia с координатами.
Авторизация пользователей, поездки и PostgreSQL принадлежат C#.

**Контракт реализован как предложение для команды:**
[docs/INTEGRATION.md](docs/INTEGRATION.md),
[docs/openapi.json](docs/openapi.json). Реальный C# клиент и сквозной
пользовательский сценарий ещё предстоит подключить и проверить.

## Быстрый запуск Windows / Python 3.12

Из корня этой папки, независимо от сервиса авиабилетов:

    python -m venv .venv
    .\.venv\Scripts\python.exe -m pip install -r requirements.txt
    .\.venv\Scripts\python.exe scripts/configure_local.py

Если .venv уже существует, первый шаг пропустить. Если python недоступен,
указать полный путь к установленному Python 3.12.

Скрипт добавляет случайный INTERNAL_API_KEY в локальный .env, сохраняя
существующий GEOAPIFY_API_KEY. Значение не выводится; существующий
непустой внутренний ключ не меняется. Заполнить GEOAPIFY_API_KEY локально.
Настройки — [.env.example](.env.example). .env не коммитится.

    .\.venv\Scripts\python.exe -m uvicorn app.api:create_app --factory --host 127.0.0.1 --port 8001 --workers 1 --no-access-log

- Swagger: http://127.0.0.1:8001/docs — кнопка Authorize, внутренний ключ.
- OpenAPI: http://127.0.0.1:8001/openapi.json
- Liveness: http://127.0.0.1:8001/health — не проверяет внешние API и интеграцию.
- Авиапоиск продолжает работать отдельно на порту 8000.

На разных компьютерах loopback недоступен другим участникам: адрес,
интерфейс прослушивания и защищённое соединение согласуются отдельно.

## Возможности

- GET /internal/places/categories — поддерживаемые категории.
- GET /internal/places/cities?query=Минск&countryCode=by — выбор города.
- GET /internal/places/search?city=Минск&countryCode=by — до 20 мест.
- POST /internal/places/import с JSON {"sourceUrl":"https://en.wikipedia.org/wiki/Eiffel_Tower"}.

Внутренние маршруты требуют X-Internal-Api-Key. Поиск международный,
ручной ввод координат не нужен. При неоднозначном городе ответ 409
с candidates, затем повторный запрос с cityId выбранного варианта.
Пустые места — 200 с places: [], недоступность источника — отдельная ошибка.

Это поиск мест/заведений, а не афиша с датами и ценами. Импорт поддерживает
только перечисленные в контракте языковые разделы Wikipedia. KudaGo и
произвольные ссылки не поддерживаются. Дата посещения и сохранение
карточки в поездку реализуются в основном бэкенде.

## Структура

    app/                  клиент источников, нормализация, сервис, схемы и FastAPI
    tests/                модульные и HTTP-тесты без реальных обращений к API
    docs/                 контракт для C# и экспорт OpenAPI
    examples/             иллюстративные JSON-ответы и HTTP-запросы
    scripts/              настройка ключа, экспорт контракта, HTTP smoke-test
    Dockerfile            контейнер сервиса
    compose.yaml          локальный запуск одного сервиса, без БД

В app: geoapify.py — клиент Geoapify, geocoding.py — города,
normalization.py — карточки, wikipedia.py — безопасный импорт,
transport.py — фиксированные API/лимиты ответа/сетевые ошибки,
service.py — выбор города, сортировка, кэш и лимит параллельности,
schemas.py — DTO, settings.py — конфигурация, api.py — HTTP-слой.

Старые Python-функции теперь импортируются из app.service:

    from app.service import search_places_in_city
    places = search_places_in_city("Минск", country_code="by", limit=10)

Они возвращают внутренние словари со snake_case. Для C# используется HTTP
с camelCase и ограничениями AttractionService. Вспомогательный поиск по
координатам остался в Python; HTTP-маршрута для него нет.

## Тесты и живая проверка

    .\.venv\Scripts\python.exe -m pip install -r requirements-dev.txt
    .\.venv\Scripts\python.exe -m unittest discover -s tests -v
    .\.venv\Scripts\python.exe -m pip check
    .\.venv\Scripts\python.exe scripts/export_contract.py
    .\.venv\Scripts\python.exe scripts/smoke_test.py

Unit/HTTP-тесты используют подставные источники, не расходуют квоту.
Smoke-test поднимает временный настоящий HTTP-сервер, проверяет liveness,
ключ, параметры и запрет внутреннего URL, затем останавливает сервер.
Для реальных поисков в Минске, Париже, Петербурге и импорта Wikipedia:

    .\.venv\Scripts\python.exe scripts/smoke_test.py --live

--live расходует квоту провайдеров. Отчёт без ключей попадает в игнорируемый
dist/smoke-live.json. Флаг не нужен для обычных unit-тестов.

## Docker

После заполнения локального .env и запуска Docker Engine:

    docker compose up --build -d
    docker compose ps
    docker compose down

Порт 8001 опубликован только на loopback. Из C# на этом же компьютере адрес
http://127.0.0.1:8001; из другого контейнера общей Docker-сети —
http://places:8001. Docker не создаёт БД и не подключает фронтенд автоматически.
В образ не копируются .env, .git и виртуальное окружение; env передаётся при
запуске. Контейнер работает без root и с одним worker.
