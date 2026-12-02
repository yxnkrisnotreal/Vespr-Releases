# Proton Mail on iPhone

Yxrvis reads the most recent 40 inbox messages through Proton Mail Bridge. Both devices need to be on the same private network. Leave Bridge and the relay running on the Mac while you use the inbox.

1. On the Mac, sign in to Proton Mail Bridge. Open **Settings → Advanced → Export TLS certificates**. Use the exported public PEM certificate for setup. Keep the exported private key private.
2. In Bridge, open **Mailbox details** for the account and note its IMAP username, password, port and connection mode.
3. From the iOS project directory on the Mac, run the setup command below with the Mac's private IPv4 address, Bridge's IMAP username and the path to the exported public certificate. Add `--bridge-port PORT` if the port differs from 1143 or `--bridge-tls ssl` if Bridge shows SSL.

   ```sh
   python3 MailRelay/setup.py 192.168.1.100 'BRIDGE_IMAP_USERNAME' '/path/to/bridge-certificate.pem'
   ```

4. Run the command printed by setup. Enter the Bridge IMAP password in the Mac terminal prompt. Keep that terminal running. The password is held in the relay's memory for this run.
5. On iPhone, open the envelope in Yxrvis and choose **Pair with Mac**. Enter the Mac address, relay certificate fingerprint and pairing token printed by setup. Allow Local Network access if iOS asks. Keep the pairing token private.
6. Open an email and use **Summarize** or **Ask** after downloading the local model in Yxrvis. The model reads an excerpt from the start of the selected message. The full text the relay can display is capped at 12,000 characters. Attachments and remote images are excluded.

The relay binds to the Mac's private address and uses TLS. Yxrvis checks the relay's certificate against the fingerprint entered during pairing. The relay verifies Bridge's certificate before using its password. The relay exposes only inbox listing and single-message retrieval. It opens the inbox in IMAP read-only mode and uses `BODY.PEEK` to preserve unread state. Email text and AI answers live in memory during use.

The setup files live in `~/Library/Application Support/Yxrvis Mail`. To disconnect the phone, use **Forget Mac**. Stop the relay in its terminal with Ctrl+C. If the Mac IP or certificate changes, stop the relay, move that setup folder to a private location, rerun setup, and pair again.
