"""Docker イメージの認証 helper をネットワーク内の TLS stub で検証する。"""

import http.client
import json
import subprocess
import tempfile
import time
import unittest
from contextlib import ExitStack
from pathlib import Path
from uuid import uuid4


FIREBASE_HOST = "proxy-fixture.firebaseapp.com"
STUB = """
const https = require('node:https');
const fs = require('node:fs');
https.createServer({
    key: fs.readFileSync('/fixture/key.pem'),
    cert: fs.readFileSync('/fixture/cert.pem'),
}, (request, response) => {
    const chunks = [];
    request.on('data', chunk => chunks.push(chunk));
    request.on('end', () => {
        response.setHeader('Cache-Control', 'public, max-age=3600');
        response.setHeader('Expires', 'Thu, 01 Jan 2099 00:00:00 GMT');
        response.setHeader('Content-Type', 'application/json');
        if (request.url.startsWith('/__/auth/missing')) response.statusCode = 404;
        if (request.url.startsWith('/__/auth/provider-redirect')) {
            response.statusCode = 302;
            response.setHeader('Location', 'https://provider.example.invalid/login');
        }
        response.end(JSON.stringify({
            uri: request.url,
            method: request.method,
            host: request.headers.host,
            sni: request.socket.servername,
            authorization: request.headers.authorization ?? null,
            proxyAuthorization: request.headers['proxy-authorization'] ?? null,
            contentType: request.headers['content-type'] ?? null,
            body: Buffer.concat(chunks).toString(),
        }));
    });
}).listen(443);
"""


def docker(*args):
    return subprocess.check_output(("docker", *args), text=True).strip()


class FirebaseProxyTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        resources = ExitStack()
        cls.addClassCleanup(resources.close)
        fixture = Path(resources.enter_context(tempfile.TemporaryDirectory()))
        (fixture / "stub.cjs").write_text(STUB, encoding="utf-8")
        subprocess.run(
            ("openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
             "-subj", f"/CN={FIREBASE_HOST}", "-addext", f"subjectAltName=DNS:{FIREBASE_HOST}",
             "-keyout", str(fixture / "key.pem"), "-out", str(fixture / "cert.pem")),
            check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
        )
        network = docker("network", "create", f"firebase-proxy-{uuid4().hex[:12]}")
        resources.callback(docker, "network", "rm", network)

        stub = docker("create", "--network", network, "--network-alias", FIREBASE_HOST,
                      "node:24-alpine", "node", "/fixture/stub.cjs")
        resources.callback(docker, "rm", "-f", stub)
        docker("cp", str(fixture), f"{stub}:/fixture")
        docker("start", stub)
        docker("exec", stub, "sh", "-c",
               "for n in $(seq 1 50); do nc -z 127.0.0.1 443 && exit 0; sleep 0.1; done; exit 1")

        def run_ui(image, *, trust_fixture=False):
            container = docker("create", "--network", network, "-p", "127.0.0.1::80", image)
            resources.callback(docker, "rm", "-f", container)
            if trust_fixture:
                docker("cp", str(fixture / "cert.pem"), f"{container}:/etc/ssl/certs/ca-certificates.crt")
            docker("start", container)
            port = int(docker("port", container, "80/tcp").rsplit(":", 1)[1])
            for _ in range(50):
                try:
                    if cls.request(port, "GET", "/login")[0] == 200:
                        return container, port
                except (OSError, http.client.HTTPException):
                    time.sleep(0.1)
            raise RuntimeError("nginx が起動しませんでした。")

        cls.staging, cls.staging_port = run_ui("movieregistry-ui:firebase-fixture", trust_fixture=True)
        _, cls.untrusted_port = run_ui("movieregistry-ui:firebase-fixture")

    @staticmethod
    def request(port, method, uri, body=None, **headers):
        client = http.client.HTTPConnection("127.0.0.1", port, timeout=5)
        try:
            client.request(method, uri, body, headers)
            response = client.getresponse()
            return response.status, dict(response.getheaders()), response.read()
        finally:
            client.close()

    def test_helper_gets_and_post_are_forwarded(self):
        for method, uri, body in [
            ("GET", "/__/auth/handler?fixture=a%2Bb&fixture=c", None),
            ("GET", "/__/auth/iframe?fixture=check", None),
            ("GET", "/__/auth/experiments.js", None),
            ("GET", "/__/firebase/init.json?fixture=check", None),
            ("POST", "/__/auth/handler?fixture=callback", "fixture=a%2Bb&fixture=c"),
        ]:
            with self.subTest(method=method, uri=uri):
                status, headers, response = self.request(
                    self.staging_port, method, uri, body,
                    Host="ui.staging.example.invalid",
                    Authorization="Bearer fixture-only",
                    **{"Proxy-Authorization": "fixture-only", "Content-Type": "application/x-www-form-urlencoded"},
                )
                self.assertEqual(status, 200)
                self.assertEqual(headers["Cache-Control"], "no-store")
                self.assertNotIn("Expires", headers)
                self.assertNotIn("Location", headers)
                self.assertEqual(json.loads(response), {
                    "uri": uri, "method": method, "host": FIREBASE_HOST, "sni": FIREBASE_HOST,
                    "authorization": None, "proxyAuthorization": None,
                    "contentType": "application/x-www-form-urlencoded", "body": body or "",
                })
        logs = subprocess.check_output(("docker", "logs", self.staging), stderr=subprocess.STDOUT, text=True)
        self.assertNotIn("fixture=callback", logs)

    def test_upstream_response_and_failures_do_not_use_spa(self):
        status, headers, body = self.request(self.staging_port, "GET", "/__/auth/missing")
        self.assertEqual((status, headers["Cache-Control"]), (404, "no-store"))
        self.assertEqual(json.loads(body)["uri"], "/__/auth/missing")
        status, headers, _ = self.request(self.staging_port, "GET", "/__/auth/provider-redirect")
        self.assertEqual((status, headers["Location"]), (302, "https://provider.example.invalid/login"))
        for port, method, path, expected in [
            (self.staging_port, "PUT", "/__/auth/handler", 405),
            (self.staging_port, "GET", "/__/auth", 404),
            (self.staging_port, "GET", "/__/firebase/other.json", 404),
            (self.untrusted_port, "GET", "/__/auth/handler", 502),
        ]:
            with self.subTest(method=method, path=path, expected=expected):
                self.assertEqual(self.request(port, method, path)[0], expected)
        status, _, body = self.request(self.staging_port, "GET", "/login")
        self.assertEqual(status, 200)
        self.assertIn(b'id="root"', body)


if __name__ == "__main__":
    unittest.main()
