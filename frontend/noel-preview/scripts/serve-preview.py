from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from urllib.request import Request, urlopen
from urllib.error import HTTPError, URLError
from urllib.parse import urlsplit
from pathlib import Path
import os
os.chdir(Path(__file__).resolve().parents[1] / "dist")
class Preview(SimpleHTTPRequestHandler):
    def proxy(self):
        p=urlsplit(self.path)
        if not p.path.startswith('/api/v1/') or p.scheme or p.netloc:
            self.send_error(404); return
        n=int(self.headers.get('Content-Length',0))
        if n>10*1024*1024: self.send_error(413); return
        data=self.rfile.read(n) if n else None
        headers={k:self.headers[k] for k in ('Content-Type','Authorization','Accept') if k in self.headers}
        try: res=urlopen(Request('http://127.0.0.1:5088'+self.path, data=data, headers=headers, method=self.command),timeout=30)
        except HTTPError as e: res=e
        except URLError: self.send_error(503,'Local API unavailable');return
        self.send_response(res.status)
        self.send_header('Content-Type',res.headers.get('Content-Type','application/json'))
        self.send_header('Cache-Control','no-store')
        self.end_headers()
        self.wfile.write(res.read())
    def do_GET(self):
        if self.path.startswith('/api/v1/'): return self.proxy()
        return super().do_GET()
    def do_POST(self): self.proxy()
    def do_PUT(self): self.proxy()
    def do_PATCH(self): self.proxy()
    def do_DELETE(self): self.proxy()
ThreadingHTTPServer(('127.0.0.1',3091),Preview).serve_forever()
