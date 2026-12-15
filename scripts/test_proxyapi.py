"""One receipt -> ProxyAPI -> private JSON report. Does not start the local model."""
import argparse
import asyncio
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import sys
import time

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import httpx
from dotenv import dotenv_values

from ocr_app.errors import OcrError
from ocr_app.images import ImageProcessor
from ocr_app.normalization import normalize
from ocr_app.settings import MAX_FILE_BYTES, ROOT

from ocr_app.proxyapi import ENDPOINT, MODEL, build_payload, send_request


async def run(args):
    env = {**dotenv_values(ROOT/'.env'), **os.environ}
    key = env.get('PROXYAPI_API_KEY') or ''
    if not args.dry_run and not key:
        print('Add PROXYAPI_API_KEY to OCR_API/.env. This is not INTERNAL_API_KEY.')
        return 2
    report = {'model': MODEL, 'image': args.input.name,
              'createdAt': datetime.now(timezone.utc).isoformat(),
              'note': 'Recognition is an unverified draft. Compare it with the original receipt.'}
    started = time.monotonic()
    try:
        async with asyncio.timeout(50):
            with args.input.open('rb') as stream:
                data = stream.read(MAX_FILE_BYTES+1)
            if len(data) > MAX_FILE_BYTES:
                raise OcrError('RECEIPT_TOO_LARGE')
            image = await ImageProcessor().prepare(data, 'application/octet-stream')
            payload = build_payload(image, model=env.get('PROXYAPI_MODEL') or MODEL,
                                    max_completion_tokens=int(env.get('OCR_MAX_COMPLETION_TOKENS') or 8192))
            if args.dry_run:
                print('Dry run OK: image decoded, prompt/schema loaded. No network request made.')
                return 0
            async with httpx.AsyncClient(
                trust_env=False, follow_redirects=False,
                timeout=httpx.Timeout(50, connect=3),
            ) as client:
                report.update(await send_request(client, payload, key))
    except OcrError as exc:
        report['error'] = exc.code
    except (TimeoutError, httpx.TimeoutException):
        report['error'] = 'OCR_TIMEOUT'
    except httpx.HTTPError:
        report['error'] = 'PROVIDER_CONNECTION_ERROR'
    except OSError:
        report['error'] = 'FILE_ACCESS_ERROR'
    report['seconds'] = round(time.monotonic()-started, 3)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')
    print('HTTP:', report.get('httpStatus', 'not received'))
    print('Seconds:', report['seconds'])
    print('Input/output tokens:', report.get('usage', {}).get('prompt_tokens'),
          report.get('usage', {}).get('completion_tokens'))
    print('Billed RUB:', report.get('costRub', 'not reported; check provider dashboard'))
    print('Contract:', report.get('contractAccepted', False))
    if 'error' in report or 'contractError' in report:
        print('Error:', report.get('error') or report['contractError'])
    print('Private report:', args.output)
    return 0 if report.get('contractAccepted') else 1


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--input', type=Path, required=True, help='One JPEG/PNG receipt')
    parser.add_argument('--output', type=Path, default=ROOT/'results/proxyapi-test.json')
    parser.add_argument('--dry-run', action='store_true', help='Validate image and payload without an API call')
    raise SystemExit(asyncio.run(run(parser.parse_args())))
