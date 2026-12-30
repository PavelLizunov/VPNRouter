"""The response must originate on the far side of the sing-box route."""
import http.server
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import ssl
import threading
import time

class Echo(http.server.BaseHTTPRequestHandler):
    def do_HEAD(self):
        time.sleep(.006)
        self.send_response(204)
        self.end_headers()

    def do_GET(self):
        if self.client_address[0] != '203.0.113.77':
            return self.send_error(403)
        if self.path == '/generate_204':
            time.sleep(.006)
            self.send_response(204)
            self.end_headers()
            return
        body = ('via-lab-' + self.path).encode()
        self.send_response(200)
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *args):
        pass


with tempfile.TemporaryDirectory() as temp:
    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    certs = Path.home() / 'loopback'
    ctx.load_cert_chain(certs / 'test.pem', certs / 'private.pem')
    tls = http.server.ThreadingHTTPServer(('203.0.113.77', 18182), Echo)
    tls.socket = ctx.wrap_socket(tls.socket, server_side=True)
    threading.Thread(target=tls.serve_forever, daemon=True).start()
    cfg = Path(temp) / 'peer.json'
    cfg.write_text(json.dumps({'log': {'level':'error'}, 'inbounds':[
        dict(type='shadowsocks', listen='192.168.121.2', listen_port=12443,
             method='aes-128-gcm', password='fixture-only')],
        'route': {'rules':[dict(port=443,domain=['www.gstatic.com'], action='route-options',
                                  override_address='203.0.113.77', override_port=18182),dict(port=80, domain=['www.gstatic.com'], action='route-options',
                                  override_address='203.0.113.77', override_port=18181)]},
        'outbounds':[dict(type='direct')]}))
    with subprocess.Popen([sys.argv[1], 'run', '-c', cfg]) as server:
        try:
            http.server.ThreadingHTTPServer(('203.0.113.77', 18181), Echo).serve_forever()
        finally:
            server.terminate()
