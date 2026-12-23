#!/usr/bin/env python3
"""Serves KillerPDF for the web on this computer.

Usage: python3 serve.py [port]    (default: 8080)

Adds the two headers that browsers require before they allow threads, which Python's built-in server does not send."""
import http.server, os, sys

class Server(http.server.ThreadingHTTPServer):
    request_queue_size = 256   # the browser requests about a hundred files at once

class Handler(http.server.SimpleHTTPRequestHandler):
    protocol_version = 'HTTP/1.1'
    extensions_map = {**http.server.SimpleHTTPRequestHandler.extensions_map, '.wasm': 'application/wasm', '.js': 'text/javascript', '.mjs': 'text/javascript'}
    def end_headers(self):
        self.send_header('Cross-Origin-Opener-Policy', 'same-origin')
        self.send_header('Cross-Origin-Embedder-Policy', 'require-corp')
        self.send_header('Cache-Control', 'no-cache')
        super().end_headers()
    def log_message(self, *_): pass

if __name__ == '__main__':
    port = int(sys.argv[1]) if len(sys.argv) > 1 else 8080
    here = os.path.dirname(os.path.abspath(__file__))
    os.chdir(here if os.path.exists(os.path.join(here, 'index.html')) else os.path.join(here, 'wwwroot'))
    print(f'KillerPDF: http://localhost:{port}  (press Ctrl+C to stop)')
    try: Server(('127.0.0.1', port), Handler).serve_forever()
    except KeyboardInterrupt: pass
