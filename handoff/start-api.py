#!/usr/bin/env python3
"""Loopback-only, isolated synthetic handoff. Never use to start a real shop."""
import argparse,json,os,pathlib,secrets,socket,subprocess,sys
if not __debug__:raise RuntimeError("Do not use Python -O")
p=argparse.ArgumentParser();p.add_argument('--pg-port',type=int,choices=(55440,55441),default=55441);p.add_argument('--api-port',type=int,choices=(5099,15199),default=5099);p.add_argument('--ui-port',type=int,choices=(3092,13092),default=3092);a=p.parse_args()
root=pathlib.Path(__file__).resolve().parents[1]; runtime=root/'handoff'/'.runtime'; runtime.mkdir(mode=0o700,exist_ok=True)
marker=runtime/'local.json'; content=runtime/'content';content.mkdir(mode=0o700,exist_ok=True)
home=runtime/'home';home.mkdir(mode=0o700,exist_ok=True)
with socket.socket() as s:
 if s.connect_ex(('127.0.0.1',a.api_port))==0:raise SystemExit('API port already in use; not stopping existing process')
subprocess.run(['dotnet','build',str(root/'src/Decorex.Api'),'-c','Release','--nologo'],check=True)
state=subprocess.check_output(['dotnet','run','--project',str(root/'handoff/db-preflight'),'--',str(a.pg_port)],text=True).strip().splitlines()[-1]
if state not in ('ABSENT','EXISTS'):raise SystemExit('Unexpected PostgreSQL response')
if marker.exists():
 cfg=json.loads(marker.read_text());assert cfg['pgPort']==a.pg_port and cfg['apiPort']==a.api_port and cfg['uiPort']==a.ui_port
else:
 if state!='ABSENT':raise SystemExit('Database already exists and has no local marker. Refusing to modify it.')
 cfg={'pgPort':a.pg_port,'apiPort':a.api_port,'uiPort':a.ui_port,'jwtKey':secrets.token_hex(32),'webhookKey':secrets.token_hex(32)}
 fd=os.open(marker,os.O_WRONLY|os.O_CREAT|os.O_EXCL,0o600)
 with os.fdopen(fd,'w') as f:json.dump(cfg,f)
(content/'appsettings.json').write_text(json.dumps({'Jwt':{'Issuer':'Decorex.Api','Audience':'Decorex.Frontend','ExpirationMinutes':480},'Cors':{'AllowedOrigins':[f'http://127.0.0.1:{a.ui_port}',f'http://localhost:{a.ui_port}']},'AllowedHosts':'localhost;127.0.0.1','Logging':{'LogLevel':{'Default':'Warning'}}}))
# Pass only operating-system basics, not any inherited provider, appsettings or connection overrides.
env={k:v for k,v in os.environ.items() if k.upper() in ('PATH','SYSTEMROOT','WINDIR','TEMP','TMP','TMPDIR','LANG','LC_ALL','DOTNET_ROOT','DOTNET_ROOT_X64','USERPROFILE','LOCALAPPDATA','APPDATA')}
env.update(HOME=str(home),DOTNET_CLI_HOME=str(home),XDG_DATA_HOME=str(home/'data'),ASPNETCORE_CONTENTROOT=str(content),DOTNET_ENVIRONMENT='Development',ASPNETCORE_ENVIRONMENT='Development',ASPNETCORE_URLS=f'http://127.0.0.1:{a.api_port}',ConnectionStrings__DefaultConnection=f'Host=127.0.0.1;Port={a.pg_port};Database=decorex_noel_handoff;Username=postgres;Password=postgres_dev_only',Bootstrap__AutoMigrate='true',DevSeed__Enabled='false',BootstrapOwner__Email='owner-demo@example.invalid',BootstrapOwner__TemporaryPassword='NoelOwnerDemo!123',Jwt__SigningKey=cfg['jwtKey'],Providers__SePayWebhookSecret=cfg['webhookKey'],Providers__PaymentMode='LocalSimulation',Providers__ShippingMode='LocalSimulation',Providers__EmailMode='LocalSimulation',Providers__AiMode='LocalSimulation',SePayPolling__Enabled='false',CloudflareAi__Enabled='false',Swagger__Enabled='true')
print(f'Local demo API: http://127.0.0.1:{a.api_port} — keep this terminal open; Ctrl+C stops it.',flush=True)
try:subprocess.run(['dotnet',str(root/'src/Decorex.Api/bin/Release/net10.0/Decorex.Api.dll')],cwd=content,env=env,check=True)
except KeyboardInterrupt:pass
