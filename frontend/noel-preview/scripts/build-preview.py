from pathlib import Path
import re, json, base64
root=Path(__file__).resolve().parents[1]
dist=root/'dist'
html=(root/'src/index.template.html').read_text(encoding='utf-8')
assets={p.stem:'data:image/webp;base64,'+base64.b64encode(p.read_bytes()).decode('ascii') for p in sorted((dist/'assets').glob('*.webp'))}
# Keep HTML, runtime scripts, stylesheet, sample data in the same response.
# Images are embedded too, so authenticated preview cannot produce asset-load failures.
css=(dist/'style.css').read_text(encoding='utf-8')+'\n'+(dist/'core.css').read_text(encoding='utf-8')+'\n'+(dist/'account-noel.css').read_text(encoding='utf-8')
css=re.sub(r"url\(['\"]?assets/([\w-]+)\.webp['\"]?\)",lambda m:'url("'+assets[m.group(1)]+'")' if m.group(1) in assets else m.group(0),css)
fixture=json.loads((dist/'fixtures.json').read_text(encoding='utf-8'))
def json_safe(x): return json.dumps(x,ensure_ascii=False,separators=(',',':')).replace('<','\\u003c').replace('>','\\u003e').replace('&','\\u0026')
def js_safe(s): return re.sub(r'</script',r'<\\/script',s,flags=re.I)
html=html.replace('<link rel="stylesheet" href="style.css">','<style>'+css+'</style>')
html=re.sub(r'<script defer src="(?:app|spring)\.js"></script>\s*','',html)
scripts='\n<script type="application/json" id="dx-fixtures">'+json_safe(fixture)+'</script>\n<script>window.DX_ASSETS='+json_safe(assets)+';</script>\n'
scripts+='<script>window.DX_CORE_FIXTURES='+json_safe(json.loads((root/'core-fixtures.json').read_text(encoding='utf-8')))+';window.DX_LOCALITIES='+json_safe(json.loads((root/'localities.json').read_text(encoding='utf-8')))+';</script>\n'
scripts+='<script>window.DX_CONTRACT_PATHS='+json_safe({k:list(v.keys()) for k,v in json.loads((root/'api-contract.json').read_text(encoding='utf-8'))['paths'].items()})+';</script>\n'
for f in ['app.js','spring.js','experience.js','editorial.js','core.js','live.js','operations.js','ai-support.js','account-noel.js','security.js','owner-admin.js','custom-media.js','store-admin.js','notifications.js','commerce-ops.js','seller-catalog.js','bulk.js','reviews.js','marketing.js','loyalty.js','seller-reconciliation.js']:
 scripts+='<script>'+js_safe((dist/f).read_text(encoding='utf-8'))+'</script>\n'
scripts+='<script>if(typeof liveBoot==="function"){liveBoot()}else{document.querySelector("#stage").textContent="Không thể khởi tạo API local."}</script>\n'
html=html.replace('</body>',scripts+'</body>')
(dist/'index.html').write_text(html, encoding='utf-8', newline='\n')
print(f'Built self-contained index: {len(html):,} chars; {len(assets)} images; {len(fixture["productsPaged"]["items"])} products.')
