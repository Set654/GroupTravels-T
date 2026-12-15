"""Create a private ProxyAPI configuration without overwriting existing secrets."""
import os
from pathlib import Path
import secrets

ROOT = Path(__file__).resolve().parents[1]


def main():
    target = ROOT/'.env'
    if target.exists():
        print('Existing OCR .env preserved; key not displayed.')
        return
    values = {
        'INTERNAL_API_KEY': secrets.token_hex(32),
        'PROXYAPI_API_KEY': '',
        'PROXYAPI_MODEL': 'qwen/qwen4-35b-a3b',
        'OCR_MAX_COMPLETION_TOKENS': '8192', 'OCR_TIMEOUT_SECONDS': '50',
    }
    fd = os.open(target, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
    with os.fdopen(fd, 'w', encoding='utf-8') as stream:
        stream.write(''.join(f'{name}="{value}"\n' for name, value in values.items()))
    print('OCR .env created. Fill PROXYAPI_API_KEY before starting. No secrets displayed.')


if __name__ == '__main__':
    main()
