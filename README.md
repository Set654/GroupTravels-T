# Сервис мест и достопримечательностей

Поиск мест по названию города через Geoapify и импорт карточек из Wikipedia.
Сервис запускается локально на Python 3.12 или в Docker.

## Настройки

Создайте `.env` рядом с `compose.yaml`, скопировав `.env.example`.
Если `.env` уже существует, измените нужные строки в нём.

| Переменная | Что указать |
| --- | --- |
| GEOAPIFY_API_KEY | Ваш API-ключ из личного кабинета Geoapify. Нужен для поиска городов и мест. |
| INTERNAL_API_KEY | Случайную строку из 32–256 печатных ASCII-символов без пробелов. Клиент передаёт это же значение в заголовке `X-Internal-Api-Key`. Ключ должен отличаться от GEOAPIFY_API_KEY. |
| CONNECT_TIMEOUT_SECONDS | Оставьте `3`. Таймаут подключения к источнику в секундах. |
| READ_TIMEOUT_SECONDS | Оставьте `10`. Таймаут ожидания данных от источника в секундах. |
| MAX_CONCURRENT_REQUESTS | Оставьте `4`. Максимум одновременных операций в процессе. |
| PROVIDER_REQUESTS_PER_SECOND | Оставьте `4`. Лимит исходящих запросов в секунду на процесс. |
| CITY_CACHE_SECONDS | Оставьте `600`. Срок кэширования результатов поиска города в секундах. |

## Запуск локально

Установите Python 3.12. Из корня проекта выполните в PowerShell:

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
.\.venv\Scripts\python.exe scripts/configure_local.py
```

Если `.venv` уже существует, первую команду пропустите. Скрипт настройки
создаёт внутренний ключ при его отсутствии, сохраняя существующие значения.
После его выполнения заполните `GEOAPIFY_API_KEY` в `.env`.

Запустите сервер:

```powershell
.\.venv\Scripts\python.exe -m uvicorn app.api:create_app --factory --host 127.0.0.1 --port 8001 --workers 1 --no-access-log
```

Для остановки нажмите Ctrl+C.

## Запуск в Docker

Установите и запустите Docker Engine. После заполнения `.env` выполните:

```powershell
docker compose up --build -d
docker compose ps
```

Сервис доступен на `http://127.0.0.1:8001`. Порт опубликован только на этом
компьютере. Другие контейнеры в общей Docker-сети могут обращаться к
`http://places:8001`, если сервис называется `places`.

Остановка:

```powershell
docker compose down
```

## Проверка запуска

- `http://127.0.0.1:8001/health`: ответ `{"status":"ok"}` подтверждает запуск API.
  Он не проверяет ключ Geoapify и доступность внешних источников.
- `http://127.0.0.1:8001/docs`: интерактивная документация. Нажмите Authorize
  и введите значение `INTERNAL_API_KEY` из `.env`.
- `http://127.0.0.1:8001/openapi.json`: машиночитаемый контракт API.

Для проверки поиска выполните в `/docs` запрос
`GET /internal/places/search` с `city=Минск` и `countryCode=by`.
При ответе 409 выберите город из `candidates` и повторите запрос с его `cityId`.
Поиск обращается к Geoapify и расходует квоту API-ключа.
