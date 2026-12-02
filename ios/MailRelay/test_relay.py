from email import policy
from email.parser import BytesParser
import unittest
from unittest.mock import MagicMock, patch

from relay import MailHandler, fields, inbox, message_body


class RelayTests(unittest.TestCase):
    def test_html_excludes_active_content(self):
        message = BytesParser(policy=policy.default).parsebytes(
            b"Content-Type: text/html\r\n\r\n<p>Hello</p><script>ignore me</script>"
            b"<img src='https://example.test/tracker'><p>World</p>"
        )
        self.assertEqual(message_body(message), "Hello\nWorld")

    def test_headers_are_decoded_without_message_contents(self):
        info, _ = fields(
            (b"7 (UID 112 BODY[HEADER] {50}", b"Subject: =?utf-8?q?Caf=C3=A9?=\r\n\r\n"),
            "9",
        )
        self.assertEqual(info["id"], "9-112")
        self.assertEqual(info["subject"], "Café")
        self.assertNotIn("body", info)

    @patch("relay.imaplib.IMAP4")
    def test_certificate_checked_before_login(self, connect):
        config = {"bridge_tls": "starttls", "bridge_port": 1143, "bridge_fingerprint": "0" * 64}
        client = connect.return_value
        client.starttls.return_value = ("OK", [])
        client.sock.getpeercert.return_value = b"wrong certificate"
        with self.assertRaises(OSError):
            with inbox(config, "unused"):
                self.fail("Mismatched certificate was accepted")
        client.login.assert_not_called()

    def test_missing_token_does_not_read_inbox(self):
        handler = object.__new__(MailHandler)
        handler.server = MagicMock(token=b"Bearer valid")
        handler.headers = {}
        handler.read_mail = MagicMock()
        handler.reply = MagicMock()
        handler.do_GET()
        handler.read_mail.assert_not_called()
        self.assertEqual(handler.reply.call_args.args[0], 401)

    @patch("relay.imaplib.IMAP4")
    def test_inbox_uses_readonly_and_peek(self, connect):
        import hashlib
        import re

        handler = object.__new__(MailHandler)
        handler.server = MagicMock(bridge_password="dummy")
        handler.server.config = {
            "bridge_tls": "starttls", "bridge_port": 1143, "bridge_user": "dummy",
            "bridge_fingerprint": hashlib.sha256(b"test certificate").hexdigest(),
        }
        client = connect.return_value
        client.sock.getpeercert.return_value = b"test certificate"
        client.starttls.return_value = ("OK", [])
        client.login.return_value = ("OK", [])
        client.select.return_value = ("OK", [b"41"])
        client.response.return_value = ("UIDVALIDITY", [b"9"])
        client.fetch.return_value = ("OK", [(b"41 (UID 112", b"Subject: Test\r\n\r\n")])
        client.uid.return_value = ("OK", [(b"41 (UID 112", b"Subject: Test\r\n\r\nHello")])

        self.assertEqual(handler.read_mail(None)[1][0]["id"], "9-112")
        client.select.assert_called_with("INBOX", readonly=True)
        client.fetch.assert_called_once_with("2:41", "(UID BODY.PEEK[HEADER.FIELDS (FROM SUBJECT DATE)])")
        self.assertEqual(handler.read_mail(re.match(r"(\d+)-(\d+)", "9-112"))[1]["body"], "Hello")
        client.uid.assert_called_once_with("FETCH", "112", "(UID RFC822.SIZE BODY.PEEK[]<0.262144>)")
        self.assertEqual(handler.read_mail(re.match(r"(\d+)-(\d+)", "8-112"))[0], 404)
        self.assertEqual(client.uid.call_count, 1)


if __name__ == "__main__":
    unittest.main()
