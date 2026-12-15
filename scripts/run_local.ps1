param([string]$BindAddress = '127.0.0.1', [int]$Port = 8002)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    & .\.venv\Scripts\python.exe -m uvicorn ocr_app.api:create_app --factory --host $BindAddress --port $Port --workers 1 --no-access-log --no-server-header
    exit $LASTEXITCODE
} finally {
    Pop-Location
}
