#!/usr/bin/env python3
"""Production-mode configuration rehearsal on a UNIQUE empty local DB. No real provider calls, no deployment."""
import json, os, secrets, subprocess, pathlib, tempfile, socket, time, signal, urllib.request, urllib.error, ssl, threading, base64, hashlib
from http.server import ThreadingHTTPServer, SimpleHTTPRequestHandler
root=pathlib.Path(__file__).resolve().parents[1]
port=15209
ui_port=15210
host="qa-decorex.invalid"
db="decorex_prodqa_"+secrets.token_hex(6)
with socket.socket() as s:
 s.settimeout(1)
 if s.connect_ex(("127.0.0.1",port))==0:raise RuntimeError("QA port in use")
run=root/"handoff/.runtime"/db;run.mkdir(parents=True,mode=0o700)
for n in ["media","keys","home","content"]:(run/n).mkdir(mode=0o700)
# Temporary certificate protects only this disposable QA keyring, not a TLS certificate for the real website.
certpass=secrets.token_hex(16)
subprocess.run(["openssl","req","-x509","-newkey","rsa:2048","-nodes","-days","2","-subj","/CN=Decorex isolated QA","-keyout",str(run/"qa-key.pem"),"-out",str(run/"qa-cert.pem")],check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
subprocess.run(["openssl","pkcs12","-export","-inkey",str(run/"qa-key.pem"),"-in",str(run/"qa-cert.pem"),"-out",str(run/"qa.pfx"),"-passout","pass:"+certpass],check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
os.chmod(run/"qa-key.pem",0o600);os.chmod(run/"qa.pfx",0o600)
(root/"handoff/.runtime").chmod(0o700)
(run/"content/appsettings.json").write_text(json.dumps({"Jwt":{"Issuer":"Decorex.Api","Audience":"Decorex.Frontend","ExpirationMinutes":60},"Cors":{"AllowedOrigins":["https://"+host]},"AllowedHosts":host,"Logging":{"LogLevel":{"Default":"Warning"}}}))
env={k:v for k,v in os.environ.items() if k.upper() in ("PATH","SYSTEMROOT","WINDIR","TEMP","TMP","TMPDIR","LANG","LC_ALL","DOTNET_ROOT","DOTNET_ROOT_X64")}
password="QaOnly"+secrets.token_hex(10)+"A1!"
env.update(HOME=str(run/"home"),DOTNET_CLI_HOME=str(run/"home"),XDG_DATA_HOME=str(run/"home/data"),ASPNETCORE_CONTENTROOT=str(run/"content"),DOTNET_ENVIRONMENT="Production",ASPNETCORE_ENVIRONMENT="Production",ASPNETCORE_URLS=f"http://127.0.0.1:{port}",ConnectionStrings__DefaultConnection=f"Host=127.0.0.1;Port=55440;Database={db};Username=postgres;Password=postgres_dev_only",Bootstrap__AutoMigrate="true",DevSeed__Enabled="false",BootstrapOwner__Email="qa-owner@example.invalid",BootstrapOwner__TemporaryPassword=password,Jwt__SigningKey=secrets.token_hex(32),SignalR__DeploymentTopology="SingleInstance",Providers__SePayWebhookSecret=secrets.token_hex(32),Providers__PaymentMode="SePay",Providers__ShippingMode="Disabled",Providers__EmailMode="Smtp",Providers__AiMode="Disabled",LiveProviders__SePayBankAccountNumber="0000000000",LiveProviders__SePayBankCode="QA-only",LiveProviders__SePayIntegrationVerified="false",LiveProviders__SmtpHost="127.0.0.1",LiveProviders__SmtpPort="2526",LiveProviders__SmtpUsername="qa-synthetic@example.invalid",LiveProviders__SmtpPassword=secrets.token_hex(20),LiveProviders__SmtpFromAddress="qa-synthetic@example.invalid",LiveProviders__SmtpIntegrationVerified="true",SePayPolling__Enabled="false",CloudflareAi__Enabled="false",Swagger__Enabled="true",Storage__MediaRoot=str(run/"media"),DataProtection__KeyDirectory=str(run/"keys"),DataProtection__CertificatePath=str(run/"qa.pfx"),DataProtection__CertificatePassword=certpass)
# The SMTP evidence flag is synthetic ONLY to exercise startup. No mail call is made; endpoint points at absent loopback port.
subprocess.run(["dotnet","build","Decorex.slnx","-c","Release","--nologo","-m:1","-nr:false"],cwd=root,check=True)
log=open(run/"api.log","w")
class NoRedirect(urllib.request.HTTPRedirectHandler):
 def redirect_request(self,*a,**kw):return None
opener=urllib.request.build_opener(urllib.request.ProxyHandler({}),NoRedirect())
def req(path,method="GET",body=None,cookie=None,headers=None):
 h={"Host":host,"X-Forwarded-Proto":"https","Accept":"application/json"}
 if headers:h.update(headers)
 if cookie:h["Cookie"]=cookie
 if body is not None:h["Content-Type"]="application/json"
 try:r=opener.open(urllib.request.Request(f"http://127.0.0.1:{port}"+path,method=method,headers=h,data=None if body is None else json.dumps(body).encode()),timeout=5)
 except urllib.error.HTTPError as e:r=e
 with r:return r.status,r.headers,r.read()
proc=None
def start():
 return subprocess.Popen(["dotnet",str(root/"src/Decorex.Api/bin/Release/net10.0/Decorex.Api.dll")],cwd=run/"content",env=env,stdout=log,stderr=subprocess.STDOUT,start_new_session=True)
def stop(p):
 if p and p.poll() is None:
  os.killpg(p.pid,signal.SIGTERM)
  try:p.wait(timeout=8)
  except subprocess.TimeoutExpired:os.killpg(p.pid,signal.SIGKILL)
def wait(p):
 for _ in range(120):
  if p.poll() is not None:raise RuntimeError("Production QA exited; inspect QA logs")
  try:
   if req("/health/ready")[0]==200:return
  except OSError:pass
  time.sleep(.5)
 raise RuntimeError("Production QA readiness timed out")
try:
 proc=start();wait(proc)
 status,headers,data=req("/health/ready");assert status==200 and headers.get("Strict-Transport-Security"),"Missing HSTS"
 assert req("/health/ready",headers={"Host":"unexpected.invalid"})[0]==400,"Untrusted host accepted"
 assert req("/swagger/v1/swagger.json")[0]==404,"Swagger exposed in Production"
 status,_,data=req("/api/v1/catalog/products?pageSize=1");assert status==200 and json.loads(data)["totalCount"]==0,"Demo catalog leaked"
 status,_,data=req("/api/v1/policies/registration");assert status==200 and json.loads(data)==[],"Sample policies leaked"
 assert req("/api/v1/webhooks/sepay","POST",{})[0] in (400,401,403),"Unauthenticated webhook not blocked"
 status,headers,data=req("/api/v1/auth/login","POST",{"email":"qa-owner@example.invalid","password":password,"issueCookie":True});assert status==200,"Synthetic owner login failed"
 cookies=headers.get_all("Set-Cookie",[]);auth=next(x for x in cookies if x.startswith("decorex.auth="));assert "secure" in auth.lower() and "httponly" in auth.lower(),"Cookie flags missing"
 cookie=auth.split(";",1)[0]
 status,headers,data=req("/api/v1/auth/me",cookie=cookie);assert status==200 and "no-store" in headers.get("Cache-Control",""),"Session or no-store failed"
 assert req("/api/v1/auth/logout","POST",{},cookie=cookie)[0]==403,"Cookie mutation bypassed CSRF"
 assert any((run/"keys").glob("*.xml")),"Persistent keyring missing"
 # Session remains readable after restart with identical certificate, signing key and persistent keyring.
 stop(proc);proc=start();wait(proc)
 assert req("/api/v1/auth/me",cookie=cookie)[0]==200,"Persistent session failed after restart"
 print("Production configuration rehearsal passed: no demo seed, HSTS, exact host, Swagger denied, secure cookie, CSRF, keyring/session restart. No live provider operation.",flush=True)
 if os.environ.get("DECOREX_CHROMIUM_PATH"):
  # Test the stripped artifact on a loopback TLS proxy with a private pinned certificate.
  # No system trust changes, real domain traffic, provider calls, or user browser session.
  output=run/"ui";subprocess.run(["python3",str(root/"frontend/noel-preview/scripts/build-production.py"),"--hostname",host,"--output-dir",str(output)],check=True)
  csp=(output/"content-security-policy.txt").read_text().strip()
  class Preview(SimpleHTTPRequestHandler):
   def __init__(self,*a,**k):super().__init__(*a,directory=str(output),**k)
   def end_headers(self):
    self.send_header("Content-Security-Policy",csp);self.send_header("X-Content-Type-Options","nosniff");super().end_headers()
   def proxy(self):
    if not self.path.startswith("/api/v1/"):self.send_error(404);return
    size=int(self.headers.get("Content-Length","0"))
    if size>10*1024*1024:self.send_error(413);return
    h={k:self.headers[k] for k in ("Cookie","X-CSRF-TOKEN","Content-Type","Accept","Authorization") if k in self.headers}
    h.update({"Host":host,"X-Forwarded-Proto":"https"})
    try:r=opener.open(urllib.request.Request(f"http://127.0.0.1:{port}"+self.path,data=self.rfile.read(size) if size else None,headers=h,method=self.command),timeout=15)
    except urllib.error.HTTPError as e:r=e
    with r:
     self.send_response(r.status);self.send_header("Content-Type",r.headers.get("Content-Type","application/json"));self.send_header("Cache-Control","no-store")
     for c in r.headers.get_all("Set-Cookie",[]):self.send_header("Set-Cookie",c)
     self.end_headers();self.wfile.write(r.read())
   def do_GET(self):
    if self.path.startswith("/api/v1/"):return self.proxy()
    return super().do_GET()
   do_POST=do_PUT=do_PATCH=do_DELETE=proxy
  server=ThreadingHTTPServer(("127.0.0.1",ui_port),Preview)
  context=ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER);context.load_cert_chain(run/"qa-cert.pem",run/"qa-key.pem");server.socket=context.wrap_socket(server.socket,server_side=True)
  th=threading.Thread(target=server.serve_forever,daemon=True);th.start()
  pub=subprocess.check_output(["openssl","x509","-in",str(run/"qa-cert.pem"),"-pubkey","-noout"])
  der=subprocess.check_output(["openssl","pkey","-pubin","-outform","DER"],input=pub)
  pin=base64.b64encode(hashlib.sha256(der).digest()).decode()
  try:subprocess.run(["node",str(root/"frontend/noel-preview/scripts/test-production-artifact.mjs")],cwd=root,env=dict(os.environ,DECOREX_PROD_QA_PASSWORD=password,DECOREX_PROD_QA_PIN=pin),check=True)
  finally:server.shutdown();server.server_close()
finally:
 stop(proc);log.close()
