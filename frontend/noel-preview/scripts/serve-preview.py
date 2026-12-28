from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from urllib.request import Request, ProxyHandler, HTTPRedirectHandler, build_opener
from urllib.error import HTTPError, URLError
from urllib.parse import urlsplit
from pathlib import Path
import json
import os

os.chdir(Path(__file__).resolve().parents[1] / "dist")
API_PORT = int(os.environ.get("DECOREX_API_PORT", "5099"))
UI_PORT = int(os.environ.get("DECOREX_UI_PORT", "3092"))
if API_PORT not in (5088, 5099, 15199) or UI_PORT not in (3091, 3092, 13092):
    raise SystemExit("Loopback preview port is not allowed")


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


opener = build_opener(ProxyHandler({}), NoRedirect())


class Preview(SimpleHTTPRequestHandler):
    def proxy(self):
        p = urlsplit(self.path)
        if not p.path.startswith('/api/v1/') or p.scheme or p.netloc:
            self.send_error(404)
            return
        try:
            n = int(self.headers.get('Content-Length', 0))
        except ValueError:
            self.send_error(400)
            return
        if n < 0 or n > 10 * 1024 * 1024:
            self.send_error(413)
            return
        data = self.rfile.read(n) if n else None
        headers = {k: self.headers[k] for k in ('Content-Type', 'Authorization', 'Accept', 'Cookie', 'X-CSRF-TOKEN') if k in self.headers}
        try:
            res = opener.open(Request(f'http://127.0.0.1:{API_PORT}' + self.path,
                                      data=data, headers=headers, method=self.command), timeout=30)
        except HTTPError as e:
            res = e
        except URLError:
            self.send_error(503, 'Local API unavailable')
            return
        with res:
            self.send_response(res.status)
            self.send_header('Content-Type', res.headers.get('Content-Type', 'application/json'))
            self.send_header('Cache-Control', 'no-store')
            for cookie in res.headers.get_all('Set-Cookie', []):
                self.send_header('Set-Cookie', cookie)
            self.end_headers()
            if self.command != 'HEAD':
                self.wfile.write(res.read())

    def do_GET(self):
        if self.path == '/__decorex_local_config.json':
            data = json.dumps({"mode": "local-preview", "uiPort": UI_PORT,
                               "apiBase": "/api/v1", "authMode": "cookie", "checkoutDisabled": True, "syntheticHandoff": os.environ.get("DECOREX_SYNTHETIC_HANDOFF") == "1", "syntheticOrderQa": os.environ.get("DECOREX_SYNTHETIC_ORDER_QA") == "1"}).encode('utf-8')
            self.send_response(200)
            self.send_header('Content-Type', 'application/json')
            self.send_header('Cache-Control', 'no-store')
            self.send_header('Content-Length', str(len(data)))
            self.end_headers()
            self.wfile.write(data)
            return
        if self.path.startswith('/api/v1/'):
            return self.proxy()
        return super().do_GET()

    def do_HEAD(self):
        if self.path.startswith('/api/v1/'):
            return self.proxy()
        return super().do_HEAD()

    def do_POST(self):
        self.proxy()

    def do_PUT(self):
        self.proxy()

    def do_PATCH(self):
        self.proxy()

    def do_DELETE(self):
        self.proxy()


ThreadingHTTPServer(('127.0.0.1', UI_PORT), Preview).serve_forever()
