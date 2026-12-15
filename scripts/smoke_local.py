"""Start the configured OCR API, check receipts over HTTP, then stop it."""
import argparse
import asyncio
import json
from pathlib import Path
import sys
import time

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import httpx
import uvicorn

from ocr_app.api import ROUTE, create_app
from ocr_app.settings import ROOT, Settings


async def main(args):
    settings=Settings.from_env()
    app=create_app(settings)
    server=uvicorn.Server(uvicorn.Config(app,host='127.0.0.1',port=args.port,
                                       access_log=False,log_level='warning',server_header=False))
    task=asyncio.create_task(server.serve())
    result={'backend':'proxyapi','model':settings.proxyapi_model,'checks':[],'note':'Real HTTP requests; recognition results remain unverified drafts.'}
    try:
        async with asyncio.timeout(10):
            while not server.started:
                if task.done():
                    await task
                    raise RuntimeError('API did not start')
                await asyncio.sleep(0.1)
        headers={'X-Internal-Api-Key':settings.internal_api_key}
        async with httpx.AsyncClient(base_url=f'http://127.0.0.1:{args.port}',trust_env=False,follow_redirects=False,timeout=60) as client:
            health=await client.get('/health')
            assert health.status_code==200
            result['checks'].append({'case':'health','status':health.status_code})
            wrong=await client.post(ROUTE,headers={'X-Internal-Api-Key':'wrong'},content=b'')
            assert wrong.status_code==401 and wrong.json()['code']=='UNAUTHORIZED'
            result['checks'].append({'case':'wrong-key','status':wrong.status_code})
            spec=await client.get('/openapi.json')
            assert spec.status_code==200 and ROUTE in spec.json()['paths']
            result['checks'].append({'case':'openapi','status':spec.status_code})
            for name in ['broken','gif']:
                data=b'not image' if name=='broken' else b'GIF89a'
                mime='image/png' if name=='broken' else 'image/gif'
                response=await client.post(ROUTE,headers=headers,files={'file':('receipt.bin',data,mime)})
                assert response.status_code==(400 if name=='broken' else 415),response.status_code
                result['checks'].append({'case':name,'status':response.status_code,'code':response.json()['code']})
            for directory in args.input:
                for path in sorted(directory.iterdir()):
                    if path.suffix.lower() not in {'.jpg','.jpeg','.png'}:
                        continue
                    started=time.monotonic()
                    mime='image/png' if path.suffix.lower()=='.png' else 'image/jpeg'
                    response=await client.post(ROUTE,headers=headers,files={'file':(path.name,path.read_bytes(),mime)})
                    payload=response.json()
                    if response.status_code==200:
                        assert set(payload)=={'suggestedAmount','suggestedTitle','suggestedCategory','currency'}
                        currency=payload['currency']
                        assert currency is None or (isinstance(currency,str) and
                            len(currency)==3 and all('A'<=letter<='Z' for letter in currency))
                    else:
                        assert response.status_code==422 and set(payload)=={'code','message'},response.status_code
                    result['checks'].append({'case':path.name,'status':response.status_code,
                                             'seconds':round(time.monotonic()-started,3),'response':payload,
                                             'metering':getattr(app.state.backend,'last_usage',{})})
                    print(path.name+': HTTP '+str(response.status_code),flush=True)
    finally:
        server.should_exit=True
        await task
        args.output.parent.mkdir(parents=True,exist_ok=True)
        args.output.write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
        print('Private smoke report saved; API/backend stopped. No keys displayed.',flush=True)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--input',required=True,type=Path,nargs='+')
    parser.add_argument('--port',type=int,default=8002)
    parser.add_argument('--output',type=Path,default=ROOT/'results/smoke-local.json')
    asyncio.run(main(parser.parse_args()))
