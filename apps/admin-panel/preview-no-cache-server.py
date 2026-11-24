"""Local-only no-cache static server for Campus Journey UI development.

Use this only for local previews. This is deliberately NOT a production server:
it listens exclusively on loopback, disables browser caching, and exposes only
the chosen web frontend directory (apps/admin-panel).
"""

from __future__ import annotations

import argparse
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path


class NoCachePreviewHandler(SimpleHTTPRequestHandler):
    """Serve every asset afresh, even if the browser sends a conditional GET."""

    def send_head(self):
        # Old cached CSS or HTML can be incorrectly reused after checking out
        # different Git revisions. The local preview must always return bytes.
        if "If-Modified-Since" in self.headers:
            del self.headers["If-Modified-Since"]
        if "If-None-Match" in self.headers:
            del self.headers["If-None-Match"]
        return super().send_head()

    def end_headers(self):
        self.send_header("Cache-Control", "no-store, no-cache, must-revalidate, max-age=0")
        self.send_header("Pragma", "no-cache")
        self.send_header("Expires", "0")
        super().end_headers()


def main() -> None:
    parser = argparse.ArgumentParser(description="Local UI server; always serve fresh files")
    parser.add_argument("--port", type=int, default=5173)
    parser.add_argument(
        "--directory",
        type=Path,
        default=Path(__file__).resolve().parent,
        help="Web root. Defaults to apps/admin-panel.",
    )
    args = parser.parse_args()
    root = args.directory.resolve(strict=True)
    if not root.is_dir():
        parser.error("Static web root is not a directory")
    handler = partial(NoCachePreviewHandler, directory=str(root))

    # Binding to 127.0.0.1 is intentional. Never expose the preview publicly.
    with ThreadingHTTPServer(("127.0.0.1", args.port), handler) as server:
        print(
            "ONBELLEKSIZ ONIZLEME HAZIR: http://127.0.0.1:%d/user-portal/  (kok: %s)"
            % (server.server_port, root),
            flush=True,
        )
        print("Durdurmak icin Ctrl+C", flush=True)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass


if __name__ == "__main__":
    main()
