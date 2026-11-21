"""Local-only static motion preview and optional loopback API bridge."""

import http.client
import os
import re
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlsplit

ROOT = Path(__file__).resolve().parent
API_PORT = int(os.environ.get("MOTION_API_PORT", 0))
PORT = int(os.environ.get("PORT", 4173))
POLICY = ("default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; "
          "connect-src 'self'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'")
ASSET = re.compile(r"/(?:index\.html|motion\.(?:css|js)|vendor/gsap-core-3\.13\.0\.js)")
READ_API = re.compile(r"/api/v1/reports/(?:mine|[0-9a-fA-F-]{36}/hybrid-matches)")


class Preview(SimpleHTTPRequestHandler):
    def __init__(self, *args, **kwargs):
        super().__init__(*args, directory=ROOT, **kwargs)

    def end_headers(self):
        self.send_header("Content-Security-Policy", POLICY)
        self.send_header("Referrer-Policy", "no-referrer")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Cache-Control", "no-store")
        super().end_headers()

    def send_head(self):
        url = urlsplit(self.path)
        if url.path != "/" and not ASSET.fullmatch(url.path):
            self.send_error(404)
            return None
        return super().send_head()

    def do_GET(self):
        if READ_API.fullmatch(self.path):
            self.proxy()
        else:
            super().do_GET()

    def do_POST(self):
        if self.path not in ("/api/v1/auth/token", "/api/v1/claims/"):
            self.send_error(404)
            return
        # For an actual browser POST, allow only the preview's own origin.
        if self.headers.get("Origin") not in (
            "http://" + self.headers.get("Host", ""), "https://" + self.headers.get("Host", "")
        ):
            self.send_error(403)
            return
        self.proxy()

    def proxy(self):
        if self.headers.get("Host") not in (f"127.0.0.1:{PORT}", f"localhost:{PORT}"):
            self.send_error(403)
            return
        if not API_PORT:
            self.send_error(503)
            return
        try:
            length = int(self.headers.get("Content-Length", "0"))
        except ValueError:
            self.send_error(400)
            return
        if length < 0 or length > 16_384:
            self.send_error(413)
            return
        body = self.rfile.read(length) if length else None
        headers = {"Accept": "application/json"}
        if body is not None:
            headers["Content-Type"] = "application/json"
        if self.headers.get("Authorization"):
            headers["Authorization"] = self.headers["Authorization"]
        upstream = http.client.HTTPConnection("127.0.0.1", API_PORT, timeout=8)
        try:
            upstream.request(self.command, self.path, body, headers)
            response = upstream.getresponse()
            payload = response.read(4 * 1024 * 1024 + 1)
            if len(payload) > 4 * 1024 * 1024 or 300 <= response.status < 400:
                self.send_error(502)
                return
            self.send_response(response.status)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(payload)))
            self.end_headers()
            if payload:
                self.wfile.write(payload)
        except (OSError, http.client.HTTPException):
            self.send_error(503)
        finally:
            upstream.close()


if __name__ == "__main__":
    ThreadingHTTPServer(("127.0.0.1", PORT), Preview).serve_forever()
