# OCR чеков — FastAPI + ProxyAPI

Рабочая папка: `C:\Users\ARDOR\OCR_API`. Сервис принимает фото чека от C#,
проверяет изображение и отправляет его в `qwen/qwen4-35b-a3b` через ProxyAPI.
Затем проверяет JSON и возвращает черновик расхода. PostgreSQL и JWT здесь нет.
Локальные веса, llama.cpp и GPU для основного режима не требуются.

## Запуск на этом компьютере

Собственное окружение `.venv` перенастроено после переноса. Ключи из прежнего
`.env` сохранены. Из этой папки выполните:

```powershell
.\.venv\Scripts\python.exe -m uvicorn ocr_app.api:create_app --factory --host 127.0.0.1 --port 8002 --workers 1 --no-access-log --no-server-header
```

Остановка — Ctrl+C. Один worker, без reload. Документация: `/docs`, контракт:
`/openapi.json`. `/health` показывает только работоспособность API; он не
проверяет баланс ProxyAPI, качество чтения или доступность публичного C# API.

## Настройки

Секреты находятся только в `.env` или переменных окружения; не публикуйте их.

| Переменная | Назначение |
| --- | --- |
| INTERNAL_API_KEY | Общий ключ C# → Python. Сохранён прежним. |
| PROXYAPI_API_KEY | Отдельный ключ Python → ProxyAPI. В C# не передаётся. |
| PROXYAPI_MODEL | `qwen/qwen4-35b-a3b`. |
| OCR_MAX_COMPLETION_TOKENS | 8192, включая рассуждения, чтобы не обрезать JSON на 1024 токенах. |
| OCR_TIMEOUT_SECONDS | Общий таймаут Python, максимум 50 секунд. |

На другом компьютере: Python 3.12, `python -m venv .venv`, затем
`.\.venv\Scripts\python.exe -m pip install -r requirements.txt`.
Скопируйте `.env.example` в `.env` и задайте два разных ключа. Скрипт
`scripts/configure_local.py` также создаёт шаблон, сохраняя уже существующий `.env`.

## Контракт для C#

`POST /internal/ocr/recognize`, multipart-поле `file`, `X-Internal-Api-Key`.
Все четыре поля ответа остаются прежними: suggestedAmount, suggestedTitle,
suggestedCategory, currency. В версии 1.1 читаемая итоговая сумма возвращается
независимо от валюты: неизвестная валюта — null, иностранная сохраняется отдельно.
Конвертации и подстановки RUB нет. Если сумма не прочитана, она остаётся null.
Для подключения требуется обновить старую C#-валидацию:
[INTEGRATION.md](docs/INTEGRATION.md#переход-с-10-на-11).

JPEG/PNG: максимум 10 МиБ, 20 млн пикселей, 10 000 на сторону; проверяется
настоящее декодирование. Один запрос без очереди; занятость — 503. Python —
50 секунд, C# — 60 секунд. Подробности: [INTEGRATION.md](docs/INTEGRATION.md).
Пользователь должен проверить и исправить черновик до сохранения через C#.
Модель может ошибаться и выдумывать значения; валидный JSON не доказывает точность.

## Файлы

- `ocr_app/api.py` — внутренний HTTP-маршрут, ключ и общий таймаут.
- `ocr_app/proxyapi.py` — клиент ProxyAPI: фото, промпт, JSON Schema, ответ.
- `ocr_app/images.py`, `image_worker.py`, `uploads.py` — безопасная обработка файла.
- `ocr_app/normalization.py`, `assets/receipt.schema.json` — проверка и формат результата.
- `ocr_app/process_lock.py` — блокировка запуска второго API-процесса.
- `assets/prompt.txt` — текущая инструкция для чтения чека.
- `docs/` — контракт, отложенные решения, инструкции и сообщение команде.
- `tests/` — проверки HTTP, ошибок, валюты, файлов и таймаутов.
- `results/` — приватные результаты ручных проверок; исключены из Git.

## Проверки

```powershell
.\.venv\Scripts\python.exe -m unittest discover -s tests -v
```

Прямой одиночный платный запрос к ProxyAPI:

```powershell
.\.venv\Scripts\python.exe scripts/test_proxyapi.py --input "C:\путь\к\чеку.jpg"
```

Ответ, время, токены и стоимость сохраняются в `results/proxyapi-test.json`.
Для проверки картинки без сетевого запроса добавьте `--dry-run`.

Реальная HTTP-проверка FastAPI → выбранный backend по всем фото каталога:

```powershell
.\.venv\Scripts\python.exe scripts/smoke_local.py --input "C:\путь\к\чекам" --output results/api-smoke.json
```

Скрипт сам запускает и останавливает API. В ProxyAPI-режиме запросы платные,
фотографии отправляются внешнему провайдеру. Автоматических повторов нет.
При отмене/таймауте закрывается HTTP-соединение; провайдер может продолжить
обработку и списать оплату. Сами чеки и ключи в обычные логи не выводятся.

## Docker для общего сервера

`docker compose up --build -d` собирает обычный Python-контейнер без CUDA,
GPU и загрузки моделей. Ему нужны исходящий HTTPS к ProxyAPI и два ключа в `.env`.
В общей сети C# обращается к `http://ocr:8002`, если сервис называется `ocr`.
Локальная публикация порта ограничена `127.0.0.1:8002`; удалённый доступ и общую
сеть настраивает ответственный за стенд. Контейнер работает без root,
с read-only файловой системой и временным `/tmp`.

Синтаксис Compose проверяется отдельно от сборки/запуска Docker-образа.
Результаты выполненных проверок описаны в [TESTING.md](docs/TESTING.md).

Локальные модельные эксперименты и архив прежнего backend находятся отдельно,
в `C:/Users/ARDOR/ocr_service`. OCR_API не зависит от этой папки.
