FROM python:3.12-slim
RUN groupadd --gid 10001 ocr && useradd --uid 10001 --gid 10001 --create-home ocr
WORKDIR /service
COPY requirements.txt ./
RUN python -m pip install --no-cache-dir -r requirements.txt
COPY ocr_app ./ocr_app
COPY assets/receipt.schema.json ./assets/receipt.schema.json
COPY docs/openapi.json ./docs/openapi.json
ENV PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1 \
    OCR_RUNTIME_DIRECTORY=/tmp/ocr-runtime
USER 10001:10001
EXPOSE 8002
HEALTHCHECK --interval=30s --timeout=3s --start-period=10s CMD ["python", "-c", "import urllib.request; urllib.request.urlopen('http://127.0.0.1:8002/health',timeout=2).close()"]
ENTRYPOINT ["python", "-m", "uvicorn"]
CMD ["ocr_app.api:create_app", "--factory", "--host", "0.0.0.0", "--port", "8002", "--workers", "1", "--no-access-log", "--no-server-header"]
