"""Create a private Yxrvis relay configuration and show the iPhone pairing fields."""
import argparse
import hashlib
import ipaddress
import json
import os
import secrets
import ssl
import subprocess
from pathlib import Path

from relay import private_address


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mac_ip", type=ipaddress.IPv4Address)
    parser.add_argument("bridge_user")
    parser.add_argument("bridge_certificate", type=Path)
    parser.add_argument("--bridge-port", type=int, default=1143)
    parser.add_argument("--bridge-tls", choices=("ssl", "starttls"), default="starttls")
    args = parser.parse_args()
    if not private_address(args.mac_ip):
        parser.error("Use your Mac's private Wi-Fi or Ethernet IPv4 address")
    fingerprint = hashlib.sha256(
        ssl.PEM_cert_to_DER_cert(args.bridge_certificate.read_text())
    ).hexdigest()
    os.umask(0o077)
    directory = Path.home() / "Library/Application Support/Yxrvis Mail"
    directory.mkdir(mode=0o700)
    certificate, key = directory / "relay.pem", directory / "relay.key"
    mac_ip = str(args.mac_ip)
    request_config = directory / "certificate.cnf"
    request_config.write_text(
        f"[req]\ndistinguished_name=dn\nx509_extensions=extensions\nprompt=no\n"
        f"[dn]\nCN={mac_ip}\n[extensions]\nsubjectAltName=IP:{mac_ip}\n"
        "basicConstraints=critical,CA:FALSE\n"
        "keyUsage=critical,digitalSignature,keyEncipherment\nextendedKeyUsage=serverAuth\n"
    )
    subprocess.run([
        "/usr/bin/openssl", "req", "-new", "-x509", "-newkey", "rsa:2048",
        "-nodes", "-sha256", "-days", "365", "-keyout", str(key),
        "-out", str(certificate), "-config", str(request_config),
    ], check=True)
    token = secrets.token_hex(32)
    config_path = directory / "relay.json"
    config_path.write_text(json.dumps({
        "listen_address": mac_ip, "bridge_user": args.bridge_user,
        "bridge_fingerprint": fingerprint, "bridge_port": args.bridge_port,
        "bridge_tls": args.bridge_tls, "token": token,
        "certificate": str(certificate), "private_key": str(key),
    }, indent=2))
    pin = hashlib.sha256(ssl.PEM_cert_to_DER_cert(certificate.read_text())).hexdigest()
    print(f"Mac address: {mac_ip}\nCertificate fingerprint: {pin}\nPairing token: {token}")
    print(f'Run: python3 MailRelay/relay.py "{config_path}"')


if __name__ == "__main__":
    main()
