#!/usr/bin/env python3
"""One supervised local handoff process. No live providers or production DB."""
import argparse, json, os, signal, socket, subprocess, sys, time
from pathlib import Path
from urllib.error import URLError
from urllib.request import ProxyHandler, HTTPRedirectHandler, build_opener
root=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser(description=__doc__)
p.add_argument("--existing-postgres",action="store_true",help="Use documented localhost 55440 and alternate API/UI ports.")
p.add_argument("--qa-existing-postgres-55441",action="store_true",help="QA only: use the supplied isolated PostgreSQL 55441 with alternate API/UI ports.")
p.add_argument("--smoke",action="store_true",help="Run read-only browser smoke test and exit.")
p.add_argument("--verify-full",action="store_true",help="Run synthetic-only mutating browser suite and exit.")
p.add_argument("--export-contract",action="store_true",help="Rebuild OpenAPI and client contract from this isolated API.")
p.add_argument("--verify-recovery",action="store_true",help="Verify recovery and closure of one synthetic test-only account.")
p.add_argument("--verify-marketing",action="store_true",help="Verify isolated voucher and CMS management.")
p.add_argument("--verify-bulk",action="store_true",help="Run isolated negotiated quantity browser journey.")
p.add_argument("--verify-seller",action="store_true",help="Run isolated Seller administration browser verification and exit.")
a=p.parse_args()
if a.existing_postgres and a.qa_existing_postgres_55441:p.error("Choose one existing PostgreSQL option.")
pg,api,ui=(55440,15199,13092) if a.existing_postgres else ((55441,15199,13092) if a.qa_existing_postgres_55441 else (55441,5099,3092))
if (a.smoke or a.verify_full or a.verify_seller or a.verify_bulk or a.verify_marketing or a.verify_recovery) and not os.environ.get("DECOREX_CHROMIUM_PATH"):p.error("Set DECOREX_CHROMIUM_PATH to a local Chromium executable.")
class NoRedirect(HTTPRedirectHandler):
 def redirect_request(self,req,fp,code,msg,headers,newurl):return None
opener=build_opener(ProxyHandler({}),NoRedirect())
runtime=root/"handoff/.runtime";runtime.mkdir(mode=0o700,exist_ok=True)
children=[];logs=[]
def read(port,path):
 with opener.open(f"http://127.0.0.1:{port}{path}",timeout=8) as r:
  if r.status!=200:raise RuntimeError(f"{path}: HTTP {r.status}")
  return r.read()
def ensure_free(port):
 with socket.socket() as s:
  s.settimeout(1)
  if s.connect_ex(("127.0.0.1",port))==0:raise RuntimeError(f"Port {port} is in use; no existing service stopped.")
def launch(relative,options,logname):
 log=open(runtime/logname,"w",encoding="utf-8",errors="replace");logs.append(log)
 flags={"creationflags":subprocess.CREATE_NEW_PROCESS_GROUP} if os.name=="nt" else {"start_new_session":True}
 proc=subprocess.Popen([sys.executable,str(root/relative),*options],cwd=root,stdout=log,stderr=subprocess.STDOUT,**flags);children.append(proc);return proc
def ready(port,path,proc,seconds):
 end=time.monotonic()+seconds;error=None
 while time.monotonic()<end:
  if proc.poll() is not None:raise RuntimeError(f"Child exited {proc.returncode}; check supervised logs in handoff/.runtime.")
  try:read(port,path);return
  except (URLError,TimeoutError,OSError,RuntimeError) as e:error=type(e).__name__
  time.sleep(.5)
 raise RuntimeError(f"Timed out localhost:{port}{path} ({error}); check supervised logs.")
def stop(proc):
 if proc.poll() is None:
  try:
   if os.name=="nt":proc.send_signal(signal.CTRL_BREAK_EVENT)
   else:os.killpg(proc.pid,signal.SIGTERM)
   proc.wait(timeout=8)
  except (ProcessLookupError,subprocess.TimeoutExpired,OSError):
   if proc.poll() is None:
    if os.name=="nt":subprocess.run(["taskkill","/PID",str(proc.pid),"/T","/F"],capture_output=True)
    else:
     try:os.killpg(proc.pid,signal.SIGKILL)
     except ProcessLookupError:pass
def count():return json.loads(read(api,"/api/v1/catalog/products?pageSize=1"))["totalCount"]
try:
 ensure_free(api);ensure_free(ui)
 if not a.existing_postgres and not a.qa_existing_postgres_55441:
  print("Starting isolated PostgreSQL 16; volume retained on stop.",flush=True)
  subprocess.run(["docker","compose","-f","handoff/compose.yml","up","-d","--wait"],cwd=root,check=True)
 print("Starting isolated API (build and migrations)...",flush=True)
 ap=launch("handoff/start-api.py",["--pg-port",str(pg),"--api-port",str(api),"--ui-port",str(ui)],"supervised-api.log")
 ready(api,"/health/ready",ap,180)
 print(f"Backend ready: http://127.0.0.1:{api}/health/ready",flush=True)
 if a.export_contract:
  spec=json.loads(read(api,"/swagger/v1/swagger.json"))
  (root/"openapi/openapi.v1.json").write_text(json.dumps(spec,ensure_ascii=False,indent=2)+"\n",encoding="utf-8")
  subprocess.run([sys.executable,str(root/"frontend/noel-preview/scripts/build-contract.py"),str(root/"openapi/openapi.v1.json")],cwd=root,check=True)
  subprocess.run([sys.executable,str(root/"frontend/noel-preview/scripts/build-preview.py")],cwd=root,check=True)

 if count()==0:
  print("Importing artificial test catalog...",flush=True)
  subprocess.run([sys.executable,str(root/"handoff/import-demo.py")],cwd=root,check=True)
 if count()!=256:raise RuntimeError("Unexpected published catalog count; no existing rows overwritten.")
 up=launch("frontend/noel-preview/scripts/start-ui.py",["--api-port",str(api),"--ui-port",str(ui),"--expect-catalog","256","--expect-occasions","11","--synthetic-handoff"],"supervised-ui.log")
 ready(ui,"/__decorex_local_config.json",up,45)
 print(f"READY: http://127.0.0.1:{ui}/ — keep this terminal open. Ctrl+C stops API/UI, not database.",flush=True)
 if a.smoke or a.verify_full or a.verify_seller or a.verify_bulk or a.verify_marketing or a.verify_recovery:
  tests=["test-handoff-ui.mjs","test-noel-hero-motion.mjs"]
  if a.verify_full:tests.extend(["test-address-book.mjs","test-account-security.mjs","test-case-media.mjs","test-seller-admin.mjs","test-bulk.mjs","test-marketing.mjs","test-recovery.mjs"])
  if a.verify_seller:tests=["test-seller-admin.mjs"]
  if a.verify_bulk:tests=["test-bulk.mjs"]
  if a.verify_marketing:tests=["test-marketing.mjs"]
  if a.verify_recovery:tests=["test-recovery.mjs"]
  env=dict(os.environ,DECOREX_UI_PORT=str(ui))
  for name in tests:
   print("TEST "+name,flush=True)
   subprocess.run(["node",str(root/"frontend/noel-preview/scripts"/name)],cwd=root,check=True,env=env)
  print("All selected browser tests passed.",flush=True)
 else:
  while ap.poll() is None and up.poll() is None:time.sleep(.5)
  raise RuntimeError("API or UI exited; check supervised logs.")
except KeyboardInterrupt:print("Stopping API/UI; isolated database retained.",flush=True)
except (RuntimeError,subprocess.CalledProcessError,FileNotFoundError) as e:print(str(e),file=sys.stderr);sys.exit(1)
finally:
 for child in reversed(children):stop(child)
 for log in logs:log.close()
