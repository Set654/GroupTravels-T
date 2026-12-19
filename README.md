## Настройки

Создайте файл `.env` рядом с `compose.yaml`, скопировав `.env.example`.
Заполните два ключа в первых строках. Остальные значения оставьте как в примере.
Если `.env` уже существует, измените нужные строки в нём.

| Переменная | Что указать |
| --- | --- |
| INTERNAL_API_KEY | Случайную строку из 32–256 печатных ASCII-символов без пробелов. Если команда уже согласовала ключ OCR, используйте его. Такое же значение задайте в C# в `PythonOcr:ApiKey`. |
| PROXYAPI_API_KEY | Ваш ключ из личного кабинета ProxyAPI. Он нужен Python для обращения к модели. Это другой ключ, в C# его указывать не нужно. |
| PROXYAPI_MODEL | Оставьте `qwen/qwen4-35b-a3b`. Это модель для распознавания. |
| OCR_MAX_COMPLETION_TOKENS | Оставьте `8192`. Это бюджет ответа модели, включая рассуждения. |
| OCR_TIMEOUT_SECONDS | Оставьте `50`. Это общий таймаут обработки в секундах. |

На другом компьютере: Python 3.12, `python -m venv .venv`, затем
`.\.venv\Scripts\python.exe -m pip install -r requirements.txt`.
Если `.env` ещё не создан, команда ниже создаст его со случайным
`INTERNAL_API_KEY` и стандартными настройками:

```powershell
.\.venv\Scripts\python.exe scripts/configure_local.py
```

После этого заполните `PROXYAPI_API_KEY` в созданном `.env` и передайте
сгенерированный внутренний ключ разработчику C#. Если файл уже есть,
скрипт оставит его без изменений.

## Файлы

- `ocr_app/api.py`: внутренний HTTP-маршрут, ключ и общий таймаут.
- `ocr_app/proxyapi.py`: клиент ProxyAPI: фото, промпт, JSON Schema, ответ.
- `ocr_app/images.py`, `image_worker.py`, `uploads.py`: безопасная обработка файла.
- `ocr_app/normalization.py`, `assets/receipt.schema.json`: проверка и формат результата.
- `ocr_app/process_lock.py`: блокировка запуска второго API-процесса.
- `assets/prompt.txt`: инструкция для чтения чека.
- `docs/openapi.json`: машиночитаемый HTTP-контракт.
- `tests/`: проверки HTTP, ошибок, валюты, файлов и таймаутов.
- `results/`: приватные результаты ручных проверок; исключены из Git.

## Docker для общего сервера

`docker compose up --build -d` собирает обычный Python-контейнер без CUDA,
GPU и загрузки моделей. Ему нужны исходящий HTTPS к ProxyAPI и два ключа в `.env`.
В общей сети C# обращается к `http://ocr:8002`, если сервис называется `ocr`.
В C# задайте `PythonOcr:BaseUrl=http://ocr:8002`, `PythonOcr:ApiKey` равным
`INTERNAL_API_KEY` из `.env` OCR и `PythonOcr:TimeoutSeconds=60`.
Если общий Compose использует `PYTHON_OCR_INTERNAL_API_KEY`, укажите в этой
переменной тот же внутренний ключ. В `.env` самого Python имя остаётся
`INTERNAL_API_KEY`. Для `PYTHON_OCR_BASE_URL` используйте `http://ocr:8002`.
Локальная публикация порта ограничена `127.0.0.1:8002`; удалённый доступ и общую
сеть настраивает ответственный за стенд. Контейнер работает без root,
с read-only файловой системой и временным `/tmp`.
