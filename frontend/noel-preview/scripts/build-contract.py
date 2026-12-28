from pathlib import Path
import json,hashlib,sys
root=Path(__file__).resolve().parents[1]
source=Path(sys.argv[1]) if len(sys.argv)>1 else root.parents[1]/'openapi/openapi.v1.json'
raw=source.read_bytes();api=json.loads(raw)
prefixes=('auth','policies','localities','catalog','wishlist','cart','checkout','orders','addresses','custom-requests','support','seller','owner','leaderboard','after-sales','reviews','membership','vouchers','store','notifications','shipments','media','onboarding','cms','analytics','audit-events')
paths={p:{method:{'operationId':v.get('operationId'),'parameters':v.get('parameters',[]),'requestBody':v.get('requestBody'),'responses':v.get('responses',{})} for method,v in methods.items() if method in ('get','post','put','patch','delete')} for p,methods in api['paths'].items() if p.startswith(tuple('/api/v1/'+k for k in prefixes))}
(root/'api-contract.json').write_text(json.dumps({'sourceSha256':hashlib.sha256(raw).hexdigest(),'sourcePath':'openapi/openapi.v1.json','mode':'local-simulation-preview','paths':paths,'schemas':api['components']['schemas']},ensure_ascii=False,indent=2), encoding='utf-8', newline='\n')
print('Contract snapshot:',len(paths),'paths;',len(api['components']['schemas']),'schemas')
