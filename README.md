# Авиапоиск

HTTP-сервис поиска кэшированных предложений Travelpayouts. Локальный запуск:
Python 3.12. Контейнерный запуск: Docker Engine с Linux-контейнерами.
Все команды ниже рассчитаны на PowerShell и выполняются из корня сервиса.

## Настройки

Используйте содержимое ветки `Ticket_search`. Для запуска нужны `api.py`,
папки `app/`, `data/`, `requirements.txt` и заполненный `.env`.
Справочник `data/iata_locations.json` уже включён в репозиторий.

Создайте `.env` по `.env.example`. Заполните два ключа, остальные параметры
можно оставить по умолчанию. Переменные окружения процесса имеют приоритет
над значениями `.env`.

| Переменная | Значение |
| --- | --- |
| TRAVELPAYOUTS_TOKEN | Ваш действующий токен Travelpayouts Data API. Для запросов нужен доступ к `https://api.travelpayouts.com`. |
| INTERNAL_API_KEY | Отдельный случайный ключ: минимум 32 печатных ASCII-символа без пробелов. Клиент передаёт его в `X-Internal-Api-Key`. Не должен совпадать с токеном Travelpayouts. |
| PROVIDER_CONNECT_TIMEOUT_SECONDS | `3`, таймаут подключения к провайдеру, с. Допустимо больше 0 и не больше 60. |
| PROVIDER_READ_TIMEOUT_SECONDS | `10`, таймаут ожидания данных от провайдера, с. Допустимо больше 0 и не больше 60. |
| MAX_CONCURRENT_SEARCHES | `4`, параллельные поиски на процесс. Допустимо 1–32. |
| SEARCH_TIMEZONE | `Europe/Moscow`, часовой пояс проверки прошедшей даты. |

Значение `INTERNAL_API_KEY` должно совпадать с настройкой вызывающего клиента.
Для C# это `PythonFlightSearch:ApiKey`; токен Travelpayouts туда не передаётся.

## Локальный запуск

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
.\.venv\Scripts\python.exe scripts/configure_local.py
```

`configure_local.py` создаёт `.env` по шаблону и генерирует отсутствующий
внутренний ключ, сохраняя уже заданные значения. Заполните
`TRAVELPAYOUTS_TOKEN` перед запуском. Если `python` не найден, используйте
полный путь к Python 3.12 либо `py -3.12` при установленном Python Launcher.

```powershell
.\.venv\Scripts\python.exe -m uvicorn api:create_app --factory --host 127.0.0.1 --port 8000 --workers 1 --no-access-log
```

## Запуск отдельного контейнера

В этой ветке нет отдельного Dockerfile и Compose. Для самостоятельного
запуска используйте сборку ниже: Dockerfile передаётся через стандартный
ввод. Python и `.venv` на хосте для этого варианта не требуются.
`.env` подготовьте вручную по `.env.example`.

```powershell
@'
FROM python:3.12-slim
ENV PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1
WORKDIR /service
COPY requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt && useradd --create-home --uid 10001 flights
COPY api.py .
COPY app/ app/
COPY data/ data/
USER flights
EXPOSE 8000
CMD ["python", "-m", "uvicorn", "api:create_app", "--factory", "--host", "0.0.0.0", "--port", "8000", "--workers", "1", "--no-access-log"]
'@ | docker build -t ttravel-flights -f - .

docker run -d --name ttravel-flights --restart unless-stopped --env-file .env -p 127.0.0.1:8000:8000 ttravel-flights
```

`.env` не копируется в образ, значения передаются через `--env-file`.
Локальный файл `.env` не должен содержать PowerShell-команды: только строки
`ИМЯ=значение`. Для совместимости с `docker run --env-file` задавайте значения
без окружающих кавычек, например `SEARCH_TIMEZONE=Europe/Moscow`.
Не используйте здесь имя `PYTHON_FLIGHTS_INTERNAL_API_KEY`: контейнер Python
ожидает именно `INTERNAL_API_KEY`.

Логи и остановка:

```powershell
docker logs --tail 100 ttravel-flights
docker stop ttravel-flights
```

После изменения `.env` контейнер нужно пересоздать, обычный restart не
обновляет переданные переменные:

```powershell
docker rm -f ttravel-flights
docker run -d --name ttravel-flights --restart unless-stopped --env-file .env -p 127.0.0.1:8000:8000 ttravel-flights
```

После изменения исходников сначала повторите сборку образа, затем пересоздайте
контейнер. Для контейнерного клиента используйте общую Docker-сеть и имя
контейнера с портом 8000. Адрес ниже относится к доступу с хоста.

### Запуск через общий Compose

Ветка `main` содержит `compose.python.yaml` со встроенным Dockerfile для
сервиса `flights`. Этот вариант предназначен для общего стенда:

- Исходники ветки `Ticket_search` должны лежать в
  `../GroupTravels-T-Python-Flights` относительно каталога общего Compose,
  либо нужно изменить `services.flights.build.context`.
- В `.env` общего Compose используются `TRAVELPAYOUTS_TOKEN` и
  `PYTHON_FLIGHTS_INTERNAL_API_KEY`. Последний передаётся в Python как
  `INTERNAL_API_KEY` и в C# как `PythonFlightSearch:ApiKey`.
- Используйте комплект Compose-файлов и `.env` из `main`: этот файл также
  описывает места и настройки C#, а не только отдельный авиапоиск.
- В существующей конфигурации `flights` не публикует порт на хост;
  внутренний адрес для соседних сервисов: `http://flights:8000`.

Для проверки только Python без остальных компонентов используйте отдельный
контейнер из предыдущего раздела. Команда `docker compose up` непосредственно
из этой ветки не работает без предоставленного Compose-файла.

## Проверка запуска

Адрес при приведённых командах: `http://127.0.0.1:8000`.

- `/health`: ожидается `{"status":"ok"}`. Это проверка процесса, без
  обращения к Travelpayouts и проверки действительности токена.
- `/docs`: Swagger. В Authorize укажите `INTERNAL_API_KEY`.
- `/openapi.json`: HTTP-контракт.

Для проверки реального поиска в Swagger выполните:

```http
GET /internal/flights/search?origin=MOW&destination=LED&departureDate=2027-01-15
X-Internal-Api-Key: <INTERNAL_API_KEY>
```

Дата приведена для примера: укажите текущую или будущую дату с учётом
`SEARCH_TIMEZONE`. Используются разные IATA-коды, не названия городов.
Дополнительные и повторяющиеся параметры не принимаются.

Успешный ответ содержит `flights`. Пустой массив при HTTP 200 допустим:
в кэше источника может не оказаться предложений. Кэшированные цены не
подтверждают наличие и стоимость на момент покупки.

## Возможные проблемы запуска

| Симптом | Что проверить |
| --- | --- |
| Ошибка TRAVELPAYOUTS_TOKEN / INTERNAL_API_KEY при запуске | Оба значения заданы, внутренний ключ имеет допустимый формат и отличается от токена. При `docker run` передан `--env-file .env`. |
| Location reference is missing or invalid | В исходниках и образе присутствует `data/iata_locations.json`. |
| Ошибка часового пояса | `SEARCH_TIMEZONE` содержит корректное имя, например `Europe/Moscow`; установлены зависимости из requirements.txt. |
| Address already in use / port is already allocated | Порт 8000 занят. Локально измените `--port`; в Docker измените только порт хоста, например `-p 127.0.0.1:8003:8000`. |
| Container name is already in use | Уже существует `ttravel-flights`; запустите его через `docker start` или пересоздайте для новых настроек. |
| 401 | Передайте правильный `X-Internal-Api-Key`, соответствующий запущенному сервису. |
| 400 | Проверьте IATA-коды, дату и отсутствие лишних параметров. |
| 502 / 503 / 504 при поиске | Проверьте токен, исходящий HTTPS к Travelpayouts и логи. 503 также возможен при занятости всех слотов поиска. |
| Не собирается образ / не устанавливаются зависимости | Проверьте доступ Docker или pip к реестру образов и пакетам, а также работу Docker Engine в режиме Linux-контейнеров. |

Необходимости в PostgreSQL, .NET SDK, GPU или локальной нейросети для
самостоятельного запуска этого сервиса нет.
