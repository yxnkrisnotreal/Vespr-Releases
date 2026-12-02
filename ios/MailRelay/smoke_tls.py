"""Run the actual Swift client against a synthetic inbox over pinned TLS on a Mac."""
import argparse
import hashlib
import secrets
import ssl
import subprocess
import tempfile
from pathlib import Path
from threading import Thread

from relay import MailHandler, TLSServer


class Fixture(MailHandler):
    def read_mail(self, match):
        item = {"id": "9-112", "subject": "Sample deadline", "from": "Demo", "date": ""}
        if match:
            assert match[0] == "/v1/inbox/9-112"
            return 200, dict(item, body="Please send the draft by Friday.", truncated=False)
        return 200, [item]


SWIFT_CHECK = """
import Foundation

struct ChatTurn { let role: String; let content: String }

@main
struct Smoke {
    static func main() async throws {
        let args = CommandLine.arguments
        let host = args[1], pin = args[2], token = args[3]
        let pairing = try MailPairing(host: host, fingerprint: pin, token: token)
        let client = MailConnection(pairing: pairing)
        let items = try await client.inbox()
        guard let item = items.first, items.count == 1, item.body == nil else {
            fatalError("Invalid inbox response")
        }
        let detail = try await client.message(item.id)
        precondition(detail.body == "Please send the draft by Friday.")
        let prompt = detail.prompt(for: "When is the draft due?")
        precondition(prompt[1].content.contains("Friday"))
        let wrongToken = pairing.token == String(repeating: "0", count: 64)
            ? String(repeating: "1", count: 64) : String(repeating: "0", count: 64)
        let invalidToken = try MailPairing(host: host, fingerprint: pin, token: wrongToken)
        do {
            _ = try await MailConnection(pairing: invalidToken).inbox()
            fatalError("Invalid token accepted")
        } catch is MailError {}
        let invalidPin = try MailPairing(host: host, fingerprint: wrongToken, token: token)
        do {
            _ = try await MailConnection(pairing: invalidPin).inbox()
            fatalError("Invalid pin accepted")
        } catch is URLError {}
        print("Pinned TLS inbox, message retrieval, AI prompt, and credential rejection passed.")
    }
}
"""


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("host")
    args = parser.parse_args()
    source = Path(__file__).resolve().parents[1] / "Yxrvis" / "MailConnection.swift"
    with tempfile.TemporaryDirectory(prefix="yxrvis-mail-test-") as folder:
        directory = Path(folder)
        config = directory / "test.cnf"
        config.write_text(
            f"[req]\ndistinguished_name=dn\nx509_extensions=extensions\nprompt=no\n"
            f"[dn]\nCN={args.host}\n[extensions]\nsubjectAltName=IP:{args.host}\n"
            "basicConstraints=critical,CA:FALSE\n"
            "keyUsage=critical,digitalSignature,keyEncipherment\nextendedKeyUsage=serverAuth\n"
        )
        cert, key = directory / "test.pem", directory / "test.key"
        subprocess.run([
            "/usr/bin/openssl", "req", "-new", "-x509", "-newkey", "rsa:2048",
            "-nodes", "-days", "1", "-keyout", str(key), "-out", str(cert), "-config", str(config),
        ], check=True, capture_output=True)
        pin = hashlib.sha256(ssl.PEM_cert_to_DER_cert(cert.read_text())).hexdigest()
        swift, binary = directory / "Smoke.swift", directory / "smoke"
        swift.write_text(SWIFT_CHECK)
        subprocess.run(["xcrun", "swiftc", str(source), str(swift), "-o", str(binary)], check=True)
        token = secrets.token_hex(32)
        with TLSServer((args.host, 8765), Fixture) as server:
            server.tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
            server.tls.minimum_version = ssl.TLSVersion.TLSv1_2
            server.tls.load_cert_chain(cert, key)
            server.token = ("Bearer " + token).encode()
            thread = Thread(target=server.serve_forever)
            thread.start()
            try:
                subprocess.run([str(binary), args.host, pin, token], check=True, timeout=45)
            finally:
                server.shutdown()
                thread.join()


if __name__ == "__main__":
    main()
