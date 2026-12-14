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
SMS delivery requires a production implementation of `ISmsSender`. Until then the public send-code endpoint returns 503 by default. For local manual testing only, set `Otp:EnableLocalConsoleDelivery` to `true` in User Secrets and run in Development on loopback; the code is printed in the local console, never returned via HTTP. Do not use this mode on a shared server or behind a proxy. Disable it after local testing. No fixed OTP or real key belongs in Git.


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

Do not enable saving external place cards in the frontend until attribution persistence and source usage requirements have been agreed and implemented. Existing manual activity creation remains unchanged.

After preview, send `POST /api/trips/{tripId}/activities` with `type: "Sight"`, `title`, `location`, `description`, `sourceUrl`, UTC `scheduledAt` (or null), and the unchanged `attributions` array. Use editable title/location for missing or long values. GET activities returns persisted attributions. Apply migration `20261213104206_AddActivityAttributions` before starting the API.
