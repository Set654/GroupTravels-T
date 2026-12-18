Т-Путешествия - Веб-приложение для организации совместных путешествий, распределения расходов и расчёта долгов между участниками.

Стек технологий:
C# / .NET 10
ASP.NET Core Web API
Entity Framework Core
PostgreSQL
JWT Authentication
React
Python FastAPI

Архитектура Backend:
TripService.Api - контроллеры, HTTP-контракты и конфигурация приложения.
TripService.Application - сценарии приложения, сервисы и интерфейсы.
TripService.Domain - сущности и бизнес-алгоритмы.
TripService.Infrastructure - работа с БД, репозитории и инфраструктурные сервисы.

Настройка локального запуска
Для запуска Backend необходимо установить .NET 10 SDK и PostgreSQL.
Все команды выполняются из корневой папки репозитория.
 1. Восстановление зависимостей
powershell
dotnet restore TTravel.slnx
 2. Настройка подключения к PostgreSQL
Создайте локальную базу данных PostgreSQL и укажите строку подключения через User Secrets:
powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=GroupTravels;Username=postgres;Password=YOUR\_PASSWORD" --project TripService.Api
Замените YOUR\_PASSWORD на свой пароль от PostgreSQL. При необходимости измените остальные параметры подключения.
 3. Настройка JWT
powershell
dotnet user-secrets set "Jwt:Issuer" "TTravel" --project TripService.Api
dotnet user-secrets set "Jwt:Audience" "TTravelApi" --project TripService.Api
dotnet user-secrets set "Jwt:ExpirationMinutes" "60" --project TripService.Api

Создание случайного ключа подписи:
powershell
$keyBytes = New-Object byte\[] 32
$rng = \[System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($keyBytes)
$rng.Dispose()
$jwtKey = \[Convert]::ToBase64String($keyBytes)
dotnet user-secrets set "Jwt:SigningKeyBase64" $jwtKey --project TripService.Api

4. Применение миграций
Если инструмент dotnet-ef не установлен:
powershell
dotnet tool install --global dotnet-ef --version 10.0.0

Применение существующих миграций к локальной базе данных:
powershell
dotnet ef database update --project TripService.Infrastructure --startup-project TripService.Api

5. Запуск приложения
powershell
dotnet run --project TripService.Api --launch-profile https
Локальный адрес API:
`https://localhost:7247`

Проверка работы сервера:

`GET /api/health/live`

OpenAPI-спецификация в режиме Development:
 `https://localhost:7247/openapi/v1.json`
 
## Локальный запуск API и PostgreSQL в Docker

Из корня репозитория подготовьте `.env`. Команды PowerShell заполняют недостающие ключи и сохраняют существующие значения.

```powershell
$composeEnvPath = Join-Path (Get-Location) '.env'
$composeEnv = if (Test-Path -LiteralPath $composeEnvPath) {
    [IO.File]::ReadAllText($composeEnvPath)
} else {
    Get-Content -Raw -LiteralPath .env.example
}
$composeKeys = @(
    'POSTGRES_PASSWORD', 'JWT_SIGNING_KEY_BASE64', 'OTP_HMAC_KEY_BASE64',
    'PYTHON_FLIGHTS_INTERNAL_API_KEY', 'PYTHON_PLACES_INTERNAL_API_KEY', 'PYTHON_OCR_INTERNAL_API_KEY'
)
$composeRandom = [System.Security.Cryptography.RandomNumberGenerator]::Create()
try {
    foreach ($composeKey in $composeKeys) {
        $composeLine = [regex]::Match($composeEnv, "(?m)^${composeKey}=([^\r\n]*)")
        if ($composeLine.Success -and -not [string]::IsNullOrWhiteSpace($composeLine.Groups[1].Value)) {
            continue
        }
        $composeBytes = New-Object byte[] 32
        $composeRandom.GetBytes($composeBytes)
        $composeAssignment = "$composeKey=$([Convert]::ToBase64String($composeBytes))"
        if ($composeLine.Success) {
            $composeEnv = $composeEnv.Remove($composeLine.Index, $composeLine.Length)
            $composeEnv = $composeEnv.Insert($composeLine.Index, $composeAssignment)
        } else {
            $composeEnv = $composeEnv.TrimEnd() + [Environment]::NewLine + $composeAssignment + [Environment]::NewLine
        }
    }
    [IO.File]::WriteAllText($composeEnvPath, $composeEnv)
} finally {
    $composeRandom.Dispose()
}
```

Для запуска нужен Docker с командой `docker compose`.

```powershell
docker compose config --quiet
docker compose up --build -d
docker compose ps -a
Invoke-RestMethod http://127.0.0.1:8080/api/health/live
```

Сначала `db` поднимает PostgreSQL 18, затем одноразовый сервис `migrate` выполняет идемпотентный SQL из миграций EF Core. API стартует после успешного завершения `migrate`. При ошибке миграции причину можно посмотреть через `docker compose logs migrate`.

API доступен на `http://127.0.0.1:8080`, а OpenAPI — по `/openapi/v1.json`. Порт можно изменить через `TTRAVEL_API_PORT` в `.env`. PostgreSQL доступен контейнерам внутри сети Compose и хранит данные в томе `postgres-data`. Команда `docker compose down` останавливает сервисы и сохраняет том. Пароль базы применяется при первом создании тома.

Базовый Compose поднимает API и базу для локальной разработки. Локальный `.env` содержит секреты и исключён из Git и контекста сборки.

### SMSPILOT

В локальном `.env` задайте `SMSPILOT_API_KEY` из личного кабинета. По умолчанию используется общее имя `INFORM`, его можно изменить через `SMSPILOT_SENDER`. Сообщение использует общий шаблон «Код подтверждения». Если настроены ключи обоих шлюзов, API выбирает SMSPILOT.

Первый прогон выполняйте с `SMSPILOT_TEST_MODE=true`. Пересоздайте API и вызовите `POST /api/auth/phone/send-code`. Ответ `200` с `{"status":"Sent"}` подтверждает приём запроса эмулятором SMSPILOT. Для проверки получения кода на телефоне после согласования цены и номера установите `SMSPILOT_TEST_MODE=false` и пересоздайте API.

Без Compose настройте `SmsPilot:ApiKey`, `SmsPilot:Sender` и `SmsPilot:TestMode` через User Secrets или переменные окружения. Тестовый режим включён по умолчанию. [Документация API SMSPILOT](https://smspilot.ru/apikey.php?tab=api1).

### SMS.RU

В локальном `.env` задайте `SMS_RU_API_ID` из кабинета SMS.RU. Даже в тестовом режиме SMS.RU требует одобренное буквенное имя отправителя. Укажите его в `SMS_RU_SENDER` или настройте в кабинете отправителем по умолчанию. Если в кабинете ещё нет одобренного имени, SMS.RU возвращает код `221`, а .NET API отвечает `503 SMS_SERVICE_UNAVAILABLE`. Оставьте `SMS_RU_TEST_MODE=true` для первого прогона и пересоздайте API.

```powershell
docker compose -f compose.yaml -f compose.web.yaml up --build -d --no-deps api
```

Отправьте запрос к `POST /api/auth/phone/send-code` с номером участника тестирования. Если SMS.RU примет запрос, .NET API вернёт `200` и `{"status":"Sent"}`. В этом режиме провайдер имитирует отправку без SMS и списаний. Проверку получения кода и входа проводите после согласования имени и бюджета. Для неё задайте `SMS_RU_TEST_MODE=false`, пересоздайте API и используйте номер участника с его согласия.

При запуске .NET без Compose используются параметры `SmsRu:ApiId`, `SmsRu:Sender` и `SmsRu:TestMode` через User Secrets или переменные окружения. Тестовый режим включён по умолчанию. Документация провайдера доступна в [справке SMS.RU](https://sms.ru/docs/api/api_group_sms/send).

### Запуск с авиапоиском и Places

Дополнение `compose.python.yaml` подключает два FastAPI-сервиса к тому же API. Исходники Python остаются в отдельных рабочих копиях на проверенных коммитах. Если соседних каталогов ещё нет, создайте их из корня репозитория.

```powershell
git fetch origin
git worktree add --detach ../GroupTravels-T-Python-Flights 6f6ba0914f4f621bf5f36a3c15d322af905a978c
git worktree add --detach ../GroupTravels-T-Python-Places 8de7090ea08c172ad2a066508c9a51034fb5c8b9
```

Выполните генерацию ключей выше и заполните `TRAVELPAYOUTS_TOKEN` и `GEOAPIFY_API_KEY` в `.env` репозитория C#. `PYTHON_FLIGHTS_INTERNAL_API_KEY` и `PYTHON_PLACES_INTERNAL_API_KEY` используются для межсервисных запросов. Каждый из них генерируется отдельно от токенов провайдеров.

```powershell
docker compose -f compose.yaml -f compose.python.yaml config --quiet
docker compose -f compose.yaml -f compose.python.yaml up --build -d
docker compose -f compose.yaml -f compose.python.yaml ps -a
Invoke-RestMethod http://127.0.0.1:8080/api/health/live
```

В этой конфигурации .NET обращается к `http://flights:8000/` и `http://places:8001/` внутри сети Compose. Docker публикует только порт .NET API на loopback. Проверки `/health` показывают, что экземпляры Python отвечают. Работу внешних провайдеров подтверждают отдельные запросы поиска и импорта.

### Запуск с OCR

Дополнение `compose.ocr.yaml` подключает OCR к общей сети Compose. Оно использует Dockerfile из ветки `OCR-service`. Если рабочей копии ещё нет, создайте её из корня репозитория.

```powershell
git fetch origin
git worktree add --detach ../GroupTravels-T-Python-Ocr bd0d5f10ccccc99bc9aa59819820d5075fbc1202
```

В локальном `.env` задайте `PYTHON_OCR_INTERNAL_API_KEY` и `PROXYAPI_API_KEY`. Одно значение межсервисного ключа передаётся .NET как `PythonOcr__ApiKey` и OCR как `INTERNAL_API_KEY`. Ключ ProxyAPI поступает только в OCR. Модель и бюджет по умолчанию заданы в PROXYAPI_MODEL и OCR_MAX_COMPLETION_TOKENS. При необходимости их можно переопределить в .env. В сети Compose API обращается к `http://ocr:8002/`. Для OCR используется один worker из Dockerfile.

Запуск всех трёх Python-сервисов и React.

```powershell
docker compose -f compose.yaml -f compose.python.yaml -f compose.ocr.yaml -f compose.web.yaml config --quiet
docker compose -f compose.yaml -f compose.python.yaml -f compose.ocr.yaml -f compose.web.yaml up --build -d
```

Чтобы запустить OCR отдельно от Flights и Places, уберите `-f compose.python.yaml`. Результат OCR заполняет черновик формы расхода. Расход появляется в PostgreSQL после подтверждения пользователем.

### Запуск с React

Сборка `frontend1` использует .NET API через прокси `/api/`. Поездки, расходы и погашения хранятся в PostgreSQL. Отправка OTP через веб-прокси требует настроенного SMS-провайдера.

Из корня репозитория подготовьте соседнюю рабочую копию фронтенда, если её ещё нет.

```powershell
git fetch origin
git worktree add --detach ../GroupTravels-T-Frontend 9058b4f337bbe94fbdf5c975fa78a1fc9c4a84e5
```

Если соседняя рабочая копия уже есть, переключите её на проверенный коммит.

```powershell
git fetch origin
git -C ../GroupTravels-T-Frontend switch --detach 9058b4f337bbe94fbdf5c975fa78a1fc9c4a84e5
```

Запуск с базой и .NET API.

```powershell
docker compose -f compose.yaml -f compose.web.yaml up --build -d
```

Интерфейс доступен на `http://127.0.0.1:5173`, проверка прокси — на `/api/health/live`. Порт интерфейса можно задать через `TTRAVEL_WEB_PORT` в `.env`. Для запуска вместе с Python добавьте `-f compose.python.yaml` перед `-f compose.web.yaml` и заполните настройки из предыдущего раздела.

### Локальная демонстрация без SMS

Подготовьте рабочую копию фронтенда на коммите `9058b4f` по инструкции выше. Запустите отдельный проект Compose с базой `GroupTravels_Demo`.

```powershell
docker compose -f compose.yaml -f compose.python.yaml -f compose.ocr.yaml -f compose.web.yaml -f compose.demo.yaml up -d --build --wait
```

Откройте `http://127.0.0.1:5180` и выберите **«Войти как тестовый пользователь»**. Каждый вход создаёт отдельный профиль с примерами поездок и приглашением. В демонстрационной конфигурации ключи SMS отключены. Поиск и распознавание чеков продолжают обращаться к настроенным провайдерам.

```powershell
docker compose -f compose.yaml -f compose.python.yaml -f compose.ocr.yaml -f compose.web.yaml -f compose.demo.yaml down
```

Реализованные API-маршруты
| Метод | Маршрут | Назначение |
| GET | /api/health/live | Проверка работы сервера |
| POST | /api/trips | Создание поездки |
| GET | /api/trips | Получение списка поездок |
| GET | /api/trips/{tripId} | Получение поездки |
| GET | /api/trips/{tripId}/members | Получение участников |
| POST | /api/trips/{tripId}/members/virtual | Добавление виртуального участника |
| POST | /api/trips/{tripId}/invite | Приглашение пользователя |
| GET | /api/trips/invitations | Получение входящих приглашений |
| PUT | /api/trips/{tripId}/invite/respond | Ответ на приглашение |

| GET | /api/trips/{tripId}/logs | История действий |
| GET | /api/trips/{tripId}/flights/search | Поиск авиабилетов |
| GET | /api/trips/{tripId}/expenses | Лента расходов |
| POST | /api/trips/{tripId}/expenses | Создание расхода |
| GET | /api/trips/{tripId}/balances | Оптимизированные переводы |

Все маршруты, кроме проверки работы сервера, требуют JWT.

Для авиапоиска настройте `PythonFlightSearch:BaseUrl`, `PythonFlightSearch:ApiKey` и `PythonFlightSearch:TimeoutSeconds` через User Secrets. Реальные ключи не сохраняйте в Git.


## Auth, profile and dashboard

- POST /api/auth/phone/send-code — request OTP (anonymous).
- POST /api/auth/phone/verify-code — verify OTP and obtain `token`, `userId`, `isNewUser` (anonymous).
- GET /api/user/profile — current user profile (JWT).
- PUT /api/user/profile — update email, T-Bank payment URL or theme (JWT). Omitted fields are preserved; explicit null clears email or payment URL. Theme null is treated as omitted.
- GET /api/user/balance — `{ "owedToMe": 0, "iOwe": 0 }` in RUB (JWT), sums positive and negative per-trip balances separately.

Configure a separate random 32-byte Base64 `Otp:HmacKeyBase64` via User Secrets. Do not reuse the JWT key.
The API selects SMSPILOT when `SmsPilot:ApiKey` is configured, or SMS.RU when `SmsRu:ApiId` is configured. Without a provider key, the public send-code endpoint returns 503 by default. For local manual testing only, set `Otp:EnableLocalConsoleDelivery` to `true` in User Secrets and run in Development on loopback; the code is printed in the local console, never returned via HTTP. Do not use this mode on a shared server or behind a proxy. Disable it after local testing. No fixed OTP or real key belongs in Git.


## Activities and debt settlement

The API requires registered `IActivityRepository` and `ISettlementRepository` implementations and their database migrations. Do not deploy or merge the API branch until those dependencies are integrated and verified.

- GET /api/trips/{tripId}/activities — saved activities in `{ "activities": [...] }`.
- POST /api/trips/{tripId}/activities — save manual activity or selected flight; returns 201 with `activityId`, `tripId`, `type`. `scheduledAt` is UTC (Z) or null; `sourceUrl` is null or a valid HTTPS URL. Flights use the same Aviasales URL validator as the search client. Saving a flight is not a payment or booking.
- POST /api/trips/{tripId}/balances/settle — confirm a full recommended transfer with one `Idempotency-Key` header (1–128 printable ASCII characters without spaces or commas). Reuse the key for an identical retry. Only the debtor or Owner for a virtual debtor may confirm. The repository checks the current transfer and replays atomically.

All three endpoints require JWT and accepted trip membership. External activity import is not implemented by these endpoints.

## Places search and preview

Uses the IPlacesClient and ActivityAttributions implementation already merged into main.
Configure PythonPlaces:BaseUrl, PythonPlaces:ApiKey (internal key, not the Geoapify key), and PythonPlaces:TimeoutSeconds (35 by default). Keep secrets outside Git; use a protected connection for non-local traffic.

All endpoints require JWT and accepted trip membership:
- GET /api/trips/{tripId}/places/categories
- GET /api/trips/{tripId}/places/cities?query=...&countryCode=...
- GET /api/trips/{tripId}/places/search?city=...&countryCode=...&cityId=...&category=sights&limit=20&sort=distance
- POST /api/trips/{tripId}/places/import with {"sourceUrl":"https://en.wikipedia.org/wiki/Eiffel_Tower"}

Success returns the Places DTO (including attributions where provided). A 409 CITY_SELECTION_REQUIRED is ProblemDetails with top-level candidates; repeat the search with the selected sourceId as cityId, keeping the original city and countryCode. Import only previews a Wikipedia place, without saving it. This preview-only flow is a proposed change to SRS, to be agreed with the analyst. No new migration is needed for these endpoints.

Search and import are preview-only. A user-confirmed activity can be saved with its unchanged attributions using the existing activity API; do not bulk-save or cache external place results. Source usage requirements still need to be respected.

After preview, send `POST /api/trips/{tripId}/activities` with `type: "Sight"`, `title`, `location`, `description`, `sourceUrl`, UTC `scheduledAt` (or null), and the unchanged `attributions` array. Use editable title/location for missing or long values. GET activities returns persisted attributions. Apply migration `20261213104206_AddActivityAttributions` before starting the API.

## Receipt recognition (OCR)

See [public OCR API and test instructions](docs/OCR/PUBLIC_API.md) and the agreed [internal contract](docs/OCR/INTEGRATION.md). The C# adapter targets OCR v1.1 from Python branch `OCR-service` (commit `bd0d5f1`). Joint live verification remains required. No receipt image or expense is persisted by recognition.

## Receipt thumbnails

See [receipt thumbnail API and acceptance checks](docs/OCR/RECEIPT_THUMBNAIL.md). Existing JSON expense creation is unchanged; multipart confirmation accepts the existing request as text field `expense` and JPEG/PNG field `file`. Only a bounded JPEG thumbnail is stored with the expense in PostgreSQL. Read it using the authorized route returned as `receiptThumbnailUrl`. OCR itself does not persist attachments. Apply migration `20261217160000_AddExpenseReceiptThumbnail` to the target database; rebuild the nginx proxy for the new multipart expense route.
