#!/usr/bin/env python3
"""Serves a Web build on this computer with the headers a real host has to send.

    python3 Tools/serve.py Builds/Release 8124
"""
import sys
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer

TYPES = {".wasm": "application/wasm", ".js": "text/javascript", ".data": "application/octet-stream"}
ENCODINGS = {".br": "br", ".gz": "gzip"}


class Handler(SimpleHTTPRequestHandler):
    def _encoding(self):
        path = self.path.split("?")[0]
        return next((e for e in ENCODINGS if path.endswith(e)), None)

    def guess_type(self, path):
        for ending in ENCODINGS:
            path = path.removesuffix(ending)
        return next((t for e, t in TYPES.items() if path.endswith(e)), super().guess_type(path))

    def end_headers(self):
        encoding = self._encoding()
        if encoding:
            self.send_header("Content-Encoding", ENCODINGS[encoding])
        # Files in Build are named after their contents. The page itself must always be checked for a new version.
        lasting = self.path.startswith("/Build/")
        self.send_header("Cache-Control", "public, max-age=31536000, immutable" if lasting else "no-cache")
        self.send_header("X-Content-Type-Options", "nosniff")
        super().end_headers()


if __name__ == "__main__":
    folder = sys.argv[1] if len(sys.argv) > 1 else "Builds/Release"
    port = int(sys.argv[2]) if len(sys.argv) > 2 else 8124
    print(f"http://127.0.0.1:{port}")
    ThreadingHTTPServer(("127.0.0.1", port), partial(Handler, directory=folder)).serve_forever()
