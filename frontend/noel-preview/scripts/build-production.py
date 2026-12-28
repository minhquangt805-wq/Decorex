#!/usr/bin/env python3
"""Build a production candidate (purchasing remains locked), never deploy or seed."""
import argparse,base64,hashlib,json,re,subprocess,sys
from pathlib import Path
root=Path(__file__).resolve().parents[1]
repo=root.parents[1]
p=argparse.ArgumentParser(description=__doc__)
p.add_argument("--hostname",required=True)
p.add_argument("--output-dir",type=Path,required=True)
a=p.parse_args()
host=a.hostname.strip().lower()
if not re.fullmatch(r'(?=.{1,253}$)(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}',host):p.error("Use an exact DNS hostname without scheme or path.")
o=a.output_dir.resolve()
if o==repo or o==root or o==root/"dist" or o.is_relative_to(root/"dist"):p.error("Output must be a separate staging folder.")
o.mkdir(parents=True,exist_ok=True)
if any(o.iterdir()):p.error("Output folder must be empty; do not overwrite a running release.")
subprocess.run([sys.executable,str(root/"scripts/build-preview.py")],check=True)
html=(root/"dist/index.html").read_text()
def js(x):return json.dumps(x,ensure_ascii=False,separators=(',',':')).replace('<','\\u003c').replace('>','\\u003e').replace('&','\\u0026')
# No bundled product records, commercial data, customer/account fixtures, sample orders,
# policies or locality aliases are used as public storefront data. Live API supplies all.
fixture={"productsPaged":{"items":[],"totalCount":0,"page":1,"pageSize":50,"totalPages":0},"occasions":[],"categories":[],"storeSettings":{},"cmsBlocks":[],"productDetailExample":{"id":None,"variants":[]},"customerProfile":{},"customerAddresses":[],"cartMixedExample":{"items":[]},"checkoutPreviewExample":{},"ordersExamples":[],"customRequestExample":{"messages":[],"revisions":[],"quotes":[],"proofs":[]},"reviewSummaryExample":{},"reviewsExample":[],"membershipExample":{},"vouchersExample":[],"notificationsExample":[],"sellerActionCenterExample":{},"analyticsSummaryExample":{}}
html,n=re.subn(r'(<script type="application/json" id="dx-fixtures">)[\s\S]*?(</script>)',lambda m:m.group(1)+js(fixture)+m.group(2),html,count=1)
if n!=1:raise RuntimeError("Missing or ambiguous fixture script")
core={"registrationPolicies":[],"catalogFacetsSample":{},"suggestedVoucherComboSample":{},"leaderboardV2PublicSample":[],"sellerActionCenterQueueSample":[],"localityMeta":{}}
# No sample account/policy fixtures. Official address dataset comes from authenticated runtime API.
html,n=re.subn(r'<script>window.DX_CORE_FIXTURES=[\s\S]*?</script>',lambda _: '<script>window.DX_CORE_FIXTURES='+js(core)+';window.DX_LOCALITIES='+js({"provinces":[],"wards":[]})+';</script>',html,count=1)
if n!=1:raise RuntimeError("Could not replace core fixture block")
old="const noelLocalLab=location.hostname==='127.0.0.1'&&new URLSearchParams(location.search).get('lab')==='1';"
if html.count(old)!=1:raise RuntimeError("Lab gate changed; revise production builder.")
html=html.replace(old,"const noelLocalLab=false;")
old="const local=location.protocol==='http:'&&location.hostname==='127.0.0.1'&&['3091','3092','13092'].includes(location.port);"
if html.count(old)!=1:raise RuntimeError("Local origin gate changed; revise production builder.")
html=html.replace(old,"const local=false;")
html=html.replace(' / XEM TRƯỚC · KHÔNG GIAO DỊCH THẬT</span>','</span>')
marker={"mode":"production","hostname":host,"apiBase":"/api/v1","authMode":"cookie","checkoutDisabled":True}
(o/"index.html").write_text(html,encoding="utf-8",newline="\n")
(o/"__decorex_local_config.json").write_text(json.dumps(marker,ensure_ascii=False,separators=(',',':'))+"\n")
# Browser CSP uses exact inline script hashes. Inline style attributes are required by the existing Noël animation.
scripts=re.findall(r'<script(?:\s+[^>]*)?>([\s\S]*?)</script>',html)
hashes=["'sha256-"+base64.b64encode(hashlib.sha256(x.encode()).digest()).decode()+"'" for x in scripts]
policy="; ".join(["default-src 'self'","script-src 'self' "+" ".join(hashes),"style-src 'self' 'unsafe-inline' https://fonts.googleapis.com","font-src 'self' data: https://fonts.gstatic.com","img-src 'self' data: blob: https://qr.sepay.vn https://vietqr.app","connect-src 'self'","object-src 'none'","frame-ancestors 'none'","base-uri 'self'","form-action 'self'"])
(o/"content-security-policy.txt").write_text(policy+"\n")
(o/"SHA256SUMS").write_text("".join(hashlib.sha256((o/name).read_bytes()).hexdigest()+"  "+name+"\n" for name in ["index.html","__decorex_local_config.json","content-security-policy.txt"]))
assert "demo-artificial-" not in fixture["productsPaged"]["items"]
assert not fixture["productsPaged"]["items"] and marker["checkoutDisabled"]
print(f"Built paused production candidate for {host}. {len(scripts)} script hashes, no fixture records. No deployment.")
