"""Isolated HTTP tests for local no-cache static server."""
from __future__ import annotations

import importlib.util
import tempfile
import threading
import unittest
from functools import partial
from http.server import ThreadingHTTPServer
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import Request, urlopen


SERVER_PATH = Path(__file__).resolve().parents[1] / "preview-no-cache-server.py"
spec = importlib.util.spec_from_file_location("campus_no_cache_server", SERVER_PATH)
module = importlib.util.module_from_spec(spec)
assert spec.loader is not None
spec.loader.exec_module(module)


class NoCachePreviewTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        root = Path(self.temp.name)
        (root / "index.html").write_text("<html>fresh-preview</html>", encoding="utf-8")
        (root / "portal.css").write_text(".card{display:grid}", encoding="utf-8")
        handler = partial(module.NoCachePreviewHandler, directory=str(root))
        self.server = ThreadingHTTPServer(("127.0.0.1", 0), handler)
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()
        self.origin = "http://127.0.0.1:%d" % self.server.server_port

    def tearDown(self):
        self.server.shutdown()
        self.server.server_close()
        self.thread.join(timeout=5)
        self.temp.cleanup()

    def test_html_is_always_fresh(self):
        with urlopen(self.origin + "/index.html", timeout=5) as response:
            self.assertEqual(response.status, 200)
            self.assertEqual(response.headers.get("Cache-Control"),
                "no-store, no-cache, must-revalidate, max-age=0")
            self.assertIn(b"fresh-preview", response.read())

    def test_css_ignores_conditional_cached_request(self):
        request = Request(self.origin + "/portal.css", headers={
            "If-Modified-Since": "Thu, 01 Jan 2099 00:00:00 GMT"
        })
        with urlopen(request, timeout=5) as response:
            self.assertEqual(response.status, 200)
            self.assertEqual(response.headers.get("Pragma"), "no-cache")
            self.assertIn(b"display:grid", response.read())

    def test_missing_asset_is_not_cached(self):
        with self.assertRaises(HTTPError) as caught:
            urlopen(self.origin + "/absent.css", timeout=5)
        response = caught.exception
        self.assertEqual(response.code, 404)
        self.assertIn("no-store", response.headers.get("Cache-Control", ""))


if __name__ == "__main__":
    unittest.main()
