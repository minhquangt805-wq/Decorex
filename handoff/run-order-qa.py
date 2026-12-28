#!/usr/bin/env python3
"""Disposable, isolated simulated order QA. Never connects to merchant DB or live services."""
import argparse, json, os, secrets, socket, subprocess, sys, time, signal, pathlib
from urllib.request import Request, build_opener, ProxyHandler, HTTPRedirectHandler
from urllib.error import URLError, HTTPError
root=pathlib.Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument("--manual",action="store_true",help="Keep isolated synthetic order fixture open for human role testing.")
parser.add_argument("--pg-port",type=int,choices=(55440,55441),default=55440,help="Dedicated loopback test PostgreSQL only; use 55441 with handoff Compose.")
args=parser.parse_args()
api,ui,pg=15199,13092,args.pg_port
class NoRedirect(HTTPRedirectHandler):
 def redirect_request(self,*a,**kw):return None
opener=build_opener(ProxyHandler({}),NoRedirect())
nonce=secrets.token_hex(5)
db="decorex_uiqa_"+nonce
run=root/"handoff/.runtime"/("order-qa-"+nonce);run.mkdir(mode=0o700,parents=True)
api_log=open(run/"api.log","w");ui_log=open(run/"ui.log","w")
children=[]
def req(path,method="GET",body=None,token=None,port=api,extra_headers=None):
 h={"Accept":"application/json"}
 if token:h["Authorization"]="Bearer "+token
 if extra_headers:h.update(extra_headers)
 if body is not None:h["Content-Type"]="application/json"
 with opener.open(Request(f"http://127.0.0.1:{port}"+path,data=None if body is None else json.dumps(body).encode(),headers=h,method=method),timeout=12) as r:
  raw=r.read()
  if not raw:return None
  if path=="/health/ready":return raw.decode()
  return json.loads(raw)
def wait(port,path,proc):
 for _ in range(180):
  if proc.poll() is not None:raise RuntimeError("Child exited, see QA logs.")
  try:return req(path,port=port)
  except (URLError,OSError,ValueError):time.sleep(.5)
 raise RuntimeError("Loopback readiness timed out")
def start(args,env,log,cwd):
 flags={"creationflags":subprocess.CREATE_NEW_PROCESS_GROUP} if os.name=="nt" else {"start_new_session":True}
 proc=subprocess.Popen(args,env=env,stdout=log,stderr=subprocess.STDOUT,cwd=cwd,**flags);children.append(proc);return proc
def stop(proc):
 if proc.poll() is None:
  try:
   if os.name=="nt":proc.send_signal(signal.CTRL_BREAK_EVENT)
   else:os.killpg(proc.pid,signal.SIGTERM)
   proc.wait(timeout=8)
  except (ProcessLookupError,subprocess.TimeoutExpired,OSError):
   if proc.poll() is None:
    if os.name=="nt":subprocess.run(["taskkill","/PID",str(proc.pid),"/T","/F"],capture_output=True)
    else:os.killpg(proc.pid,signal.SIGKILL)
for port in (api,ui):
 with socket.socket() as s:
  s.settimeout(1)
  if s.connect_ex(("127.0.0.1",port))==0:raise RuntimeError("QA port already used; will not stop another server.")
if not args.manual and not os.environ.get("DECOREX_CHROMIUM_PATH"):raise RuntimeError("Specify local Chromium executable.")
try:
 subprocess.run(["dotnet","build","Decorex.slnx","-c","Release","--nologo","-m:1","-nr:false"],cwd=root,check=True)
 content=run/"content";content.mkdir();home=run/"home";home.mkdir()
 (content/"appsettings.json").write_text(json.dumps({"Jwt":{"Issuer":"Decorex.Api","Audience":"Decorex.Frontend","ExpirationMinutes":60},"Cors":{"AllowedOrigins":[f"http://127.0.0.1:{ui}"]},"AllowedHosts":"localhost;127.0.0.1","Logging":{"LogLevel":{"Default":"Warning"}}}))
 env={k:v for k,v in os.environ.items() if k.upper() in ("PATH","SYSTEMROOT","WINDIR","TEMP","TMP","TMPDIR","LANG","LC_ALL","DOTNET_ROOT","DOTNET_ROOT_X64")}
 env.update(HOME=str(home),DOTNET_CLI_HOME=str(home),XDG_DATA_HOME=str(home/"data"),ASPNETCORE_CONTENTROOT=str(content),DOTNET_ENVIRONMENT="Development",ASPNETCORE_ENVIRONMENT="Development",ASPNETCORE_URLS=f"http://127.0.0.1:{api}",ConnectionStrings__DefaultConnection=f"Host=127.0.0.1;Port={pg};Database={db};Username=postgres;Password=postgres_dev_only",Bootstrap__AutoMigrate="true",DevSeed__Enabled="true",Jwt__SigningKey=secrets.token_hex(32),Providers__SePayWebhookSecret=secrets.token_hex(32),Providers__PaymentMode="LocalSimulation",Providers__ShippingMode="LocalSimulation",Providers__EmailMode="LocalSimulation",Providers__AiMode="LocalSimulation",SePayPolling__Enabled="false",CloudflareAi__Enabled="false",Swagger__Enabled="true")
 ap=start(["dotnet",str(root/"src/Decorex.Api/bin/Release/net10.0/Decorex.Api.dll")],env,api_log,content)
 wait(api,"/health/ready",ap)
 settings=req("/api/v1/store/settings")
 if settings.get("contactEmail")!="seller@decorex.local":raise RuntimeError("Development fixture marker missing; stop without mutation.")
 cat=req("/api/v1/catalog/products/sunflower-crochet-bouquet")
 if not any(v["sku"]=="SUN-03" for v in cat["variants"]):raise RuntimeError("Expected development product not found.")
 def login(email):return req("/api/v1/auth/login","POST",{"email":email,"password":"DevPassword@123","issueCookie":False})["accessToken"]
 customer,seller=login("customer1@decorex.local"),login("seller@decorex.local")
 addresses=req("/api/v1/addresses",token=customer)
 variant=next(v for v in cat["variants"] if v["sku"]=="SUN-03")
 order=req("/api/v1/orders","POST",{"addressId":addresses[0]["id"],"preferCodForRemainingBalance":True,"buyNowItem":{"variantId":variant["id"],"quantity":1}},customer)
 if order["status"]!="Confirmed":raise RuntimeError("Expected synthetic COD order.")
 ship=order["shipments"][0]["id"]
 req(f"/api/v1/shipments/{ship}/dispatch","POST",{"carrierMode":"Ghn"},seller)
 req(f"/api/v1/shipments/{ship}/delivered","POST",token=seller)
 order=req("/api/v1/orders/"+order["id"],token=customer)
 if order["status"] not in ("Delivered","Completed"):raise RuntimeError("Expected delivered simulated order")
 # Second pending order and unallocated simulation receipt for evidence-backed reconciliation.
 pending=req("/api/v1/orders","POST",{"addressId":addresses[0]["id"],"preferCodForRemainingBalance":False,"buyNowItem":{"variantId":variant["id"],"quantity":1}},customer)
 if pending["status"]!="PendingPayment":raise RuntimeError("Expected pending synthetic payment order")
 ref="QA-UNMATCHED-"+nonce
 req("/api/v1/webhooks/sepay","POST",{"id":"QA-"+nonce,"transferType":"in","transferAmount":25000,"content":ref,"gateway":"LocalSimulation","accountNumber":None},extra_headers={"Authorization":"Apikey "+env["Providers__SePayWebhookSecret"]})
 unmatched=req("/api/v1/payments/unmatched",token=seller)
 payment=next(x for x in unmatched if x["paymentReference"]==ref)
 if not payment["isSimulated"]:raise RuntimeError("Non-simulated fixture transaction forbidden")
 print("Isolated QA order fixture ready; simulations only, unique database:",db,flush=True)
 up=start([sys.executable,str(root/"frontend/noel-preview/scripts/serve-preview.py")],dict(env,DECOREX_API_PORT=str(api),DECOREX_UI_PORT=str(ui),DECOREX_SYNTHETIC_ORDER_QA="1"),ui_log,root)
 marker=wait(ui,"/__decorex_local_config.json",up)
 if marker.get("syntheticOrderQa") is not True:raise RuntimeError("QA marker missing")
 if args.manual:
  print(f"READY MANUAL, SIMULATION ONLY: http://127.0.0.1:{ui}/",flush=True)
  print("Customer: customer1@decorex.local / DevPassword@123; Seller: seller@decorex.local / DevPassword@123",flush=True)
  print(f"Delivered order: {order['orderNumber']}; pending order: {pending['orderNumber']}; unmatched receipt: {ref}",flush=True)
  print("Keep this terminal open; Ctrl+C stops only QA processes. Never use real addresses, keys, or money.",flush=True)
  while ap.poll() is None and up.poll() is None:time.sleep(.5)
  raise RuntimeError("QA child exited; see logs.")
 else:
  subprocess.run(["node",str(root/"frontend/noel-preview/scripts/test-order-review.mjs")],cwd=root,env=dict(os.environ,DECOREX_UI_PORT=str(ui),DECOREX_QA_ORDER_ID=order["id"],DECOREX_QA_PENDING_ORDER_ID=pending["id"],DECOREX_QA_PENDING_ORDER_NUMBER=pending["orderNumber"],DECOREX_QA_TRANSACTION_ID=payment["id"]),check=True)
  print("Order/Review synthetic browser QA passed",flush=True)
except KeyboardInterrupt:
 print("Manual order QA stopped; isolated database retained.",flush=True)
finally:
 for p in reversed(children):stop(p)
 api_log.close();ui_log.close()
 # Preserve unique synthetic DB and log for debugging. No production database is deleted or modified.
