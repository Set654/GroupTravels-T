## Настройки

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

## Файлы

- `ocr_app/api.py` — внутренний HTTP-маршрут, ключ и общий таймаут.
- `ocr_app/proxyapi.py` — клиент ProxyAPI: фото, промпт, JSON Schema, ответ.
- `ocr_app/images.py`, `image_worker.py`, `uploads.py` — безопасная обработка файла.
- `ocr_app/normalization.py`, `assets/receipt.schema.json` — проверка и формат результата.
- `ocr_app/process_lock.py` — блокировка запуска второго API-процесса.
- `assets/prompt.txt` — инструкция для чтения чека.
- `docs/openapi.json` — машиночитаемый HTTP-контракт.
- `tests/` — проверки HTTP, ошибок, валюты, файлов и таймаутов.
- `results/` — приватные результаты ручных проверок; исключены из Git.

## Docker для общего сервера

`docker compose up --build -d` собирает обычный Python-контейнер без CUDA,
GPU и загрузки моделей. Ему нужны исходящий HTTPS к ProxyAPI и два ключа в `.env`.
В общей сети C# обращается к `http://ocr:8002`, если сервис называется `ocr`.
Локальная публикация порта ограничена `127.0.0.1:8002`; удалённый доступ и общую
сеть настраивает ответственный за стенд. Контейнер работает без root,
с read-only файловой системой и временным `/tmp`.

Синтаксис Compose проверяется отдельно от сборки/запуска Docker-образа.

Локальные модельные эксперименты и архив прежнего backend находятся отдельно,
в `C:/Users/ARDOR/ocr_service`. OCR_API не зависит от этой папки.
