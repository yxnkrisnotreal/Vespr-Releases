"""Local, read-only HTTP over TLS adapter for Proton Mail Bridge."""
import argparse
import hashlib
import hmac
import imaplib
import ipaddress
import json
import re
import ssl
from contextlib import contextmanager
from email import policy
from email.parser import BytesParser
from getpass import getpass
from html.parser import HTMLParser
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path


def private_address(value):
    address = ipaddress.IPv4Address(value)
    return any(address in ipaddress.ip_network(block) for block in
               ("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16"))


class PlainHTML(HTMLParser):
    def __init__(self):
        super().__init__()
        self.skip = 0
        self.parts = []

    def handle_starttag(self, tag, attrs):
        if tag in ("script", "style", "head"):
            self.skip += 1
        if tag in ("br", "p", "div", "li", "tr") and not self.skip:
            self.parts.append("\n")

    def handle_endtag(self, tag):
        if tag in ("script", "style", "head") and self.skip:
            self.skip -= 1

    def handle_data(self, data):
        if not self.skip:
            self.parts.append(data)


def message_body(message):
    part = message.get_body(preferencelist=("plain", "html"))
    if part is None or part.is_attachment():
        return ""
    try:
        content = part.get_content(errors="replace")
    except LookupError:
        content = part.get_payload(decode=True).decode("utf-8", errors="replace")
    if part.get_content_type() == "text/html":
        parser = PlainHTML()
        parser.feed(content)
        content = "".join(parser.parts)
    return content.strip()


def require_ok(result):
    status, data = result
    if status != "OK":
        raise imaplib.IMAP4.error("Bridge rejected the request")
    return data


@contextmanager
def inbox(config, password):
    # Bridge has a locally generated certificate. Authenticate it by the
    # locally exported certificate's exact fingerprint before sending login.
    tls = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    tls.minimum_version = ssl.TLSVersion.TLSv1_2
    tls.check_hostname = False
    tls.verify_mode = ssl.CERT_NONE
    if config["bridge_tls"] == "ssl":
        client = imaplib.IMAP4_SSL("127.0.0.1", config["bridge_port"], ssl_context=tls, timeout=10)
    else:
        client = imaplib.IMAP4("127.0.0.1", config["bridge_port"], timeout=10)
    try:
        if config["bridge_tls"] == "starttls":
            require_ok(client.starttls(tls))
        fingerprint = hashlib.sha256(client.sock.getpeercert(binary_form=True)).hexdigest()
        if not hmac.compare_digest(fingerprint, config["bridge_fingerprint"]):
            raise ssl.SSLError("Bridge certificate changed")
        require_ok(client.login(config["bridge_user"], password))
        count = int(require_ok(client.select("INBOX", readonly=True))[0])
        _, validity = client.response("UIDVALIDITY")
        if not validity or not validity[0] or not validity[0].isdigit():
            raise imaplib.IMAP4.error("Bridge did not report mailbox validity")
        yield client, count, validity[0].decode("ascii")
    finally:
        client.shutdown()


def fields(row, validity):
    metadata, raw = row
    uid = re.search(rb"\bUID (\d+)", metadata)
    if uid is None:
        return None
    message = BytesParser(policy=policy.default).parsebytes(raw)
    info = {name: str(message.get(name, ""))[:500] for name in ("subject", "from", "date")}
    info["id"] = validity + "-" + uid[1].decode("ascii")
    return info, message


class MailHandler(BaseHTTPRequestHandler):
    def setup(self):
        self.request.settimeout(15)
        super().setup()

    def log_message(self, *_args):
        pass  # Mail identifiers and authorization headers stay out of logs.

    def reply(self, status, result):
        data = json.dumps(result).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Cache-Control", "no-store")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        authorization = self.headers.get("Authorization", "").encode()
        if not hmac.compare_digest(authorization, self.server.token):
            return self.reply(401, {"error": "Pairing token was rejected."})
        match = re.fullmatch(r"/v1/inbox/(\d{1,10})-(\d{1,10})", self.path)
        if self.path != "/v1/inbox" and not match:
            return self.reply(404, {"error": "Unknown mail request."})
        try:
            status, result = self.read_mail(match)
        except (imaplib.IMAP4.error, OSError, ValueError):
            status, result = 502, {"error": "The Mac could not read Proton Mail. Check that Bridge is running and signed in."}
        self.reply(status, result)

    def read_mail(self, match):
        with inbox(self.server.config, self.server.bridge_password) as (client, count, validity):
            if match:
                if match[1] != validity:
                    return 404, {"error": "The inbox changed. Refresh and select the message again."}
                rows = require_ok(client.uid("FETCH", match[2], "(UID RFC822.SIZE BODY.PEEK[]<0.262144>)"))
                for row in rows:
                    if isinstance(row, tuple) and (entry := fields(row, validity)):
                        info, message = entry
                        body = message_body(message)
                        size = re.search(rb"RFC822.SIZE (\d+)", row[0])
                        info.update(body=body[:12000], truncated=len(body) > 12000 or bool(size and int(size[1]) > len(row[1])))
                        return 200, info
                return 404, {"error": "This message is no longer in the inbox."}
            if count == 0:
                return 200, []
            rows = require_ok(client.fetch(f"{max(1, count - 39)}:{count}", "(UID BODY.PEEK[HEADER.FIELDS (FROM SUBJECT DATE)])"))
            messages = [
                entry[0] for row in rows
                if isinstance(row, tuple) and (entry := fields(row, validity))
            ]
            return 200, sorted(messages, key=lambda item: int(item["id"].split("-")[1]), reverse=True)


class TLSServer(HTTPServer):
    def get_request(self):
        socket, address = super().get_request()
        socket.settimeout(5)
        try:
            return self.tls.wrap_socket(socket, server_side=True), address
        except OSError:
            socket.close()
            raise


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("config", type=Path)
    args = parser.parse_args()
    config = json.loads(args.config.read_text())
    if not private_address(config["listen_address"]):
        parser.error("The relay must bind to a private IPv4 address")
    if config["bridge_tls"] not in ("ssl", "starttls"):
        parser.error("bridge_tls must be ssl or starttls")
    if not re.fullmatch(r"[0-9a-f]{64}", config["bridge_fingerprint"]):
        parser.error("bridge_fingerprint must be a lowercase SHA-256 fingerprint")
    if not re.fullmatch(r"[0-9a-f]{64}", config["token"]):
        parser.error("token must contain 64 lowercase hexadecimal characters")
    password = getpass("Proton Mail Bridge password: ")
    with inbox(config, password):
        pass
    tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    tls.minimum_version = ssl.TLSVersion.TLSv1_2
    tls.load_cert_chain(config["certificate"], config["private_key"])
    with TLSServer((config["listen_address"], config.get("port", 8765)), MailHandler) as server:
        server.tls = tls
        server.config = config
        server.token = ("Bearer " + config["token"]).encode()
        server.bridge_password = password
        print(f"Yxrvis Mail listening on https://{server.server_name}:{server.server_port}", flush=True)
        server.serve_forever()


if __name__ == "__main__":
    main()
