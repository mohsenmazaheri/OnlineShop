# Email delivery: SMTP, SPF, DKIM and DMARC

[فارسی](email.fa.md) · [System administrator's guide](en.md)

The shop sends its own emails: account confirmation, password reset, order confirmation and changes, messages from
staff, newsletter confirmation and wishlist alerts. If they land in spam or never arrive, customers cannot confirm
their accounts or reset passwords. This page shows how to make them arrive.

## 1. How the shop sends

The API hands every email to **one SMTP server** (`SMTP_HOST`, `SMTP_PORT`, `SMTP_USER`, `SMTP_PASSWORD`) with TLS
(STARTTLS on 587 or TLS on 465). The sender is `EMAIL_FROM_ADDRESS` with the shop's name as the display name. The
shop **does not sign** messages itself: SPF and DKIM are set up at the domain and at the SMTP service.

Use a sending service or the mailbox provider of your domain:

- a transactional email service (for example Amazon SES, Brevo, Mailgun, Postmark; in Iran a local provider), or
- your domain's mail provider (Google Workspace, Microsoft 365, your host's mail server), or
- your own mail server, if you already run one well (with DKIM signing, e.g. OpenDKIM, and a clean IP address).

Do **not** send directly from the shop's server without such a service: most mailboxes refuse or spam-file mail
from an unknown server IP.

## 2. The sender address

Use an address on the shop's own domain, e.g. `no-reply@shop.example.com` or `shop@example.com`, never a free mailbox
(`…@gmail.com`): those fail the checks below. A subdomain just for shop mail (e.g. `mail.example.com`) keeps its
reputation apart from your staff's mail.

## 3. DNS records

All three are TXT records (DKIM sometimes CNAME) at your domain's DNS provider. Your sending service shows the exact
values; the examples below only show their shape.

### SPF: which servers may send for the domain

One TXT record on the sender's domain (only one SPF record per name):

```
example.com.   TXT   "v=spf1 include:<your service's SPF domain> -all"
```

If the domain already has an SPF record (e.g. for staff mail), **add** the service's `include:` to it instead of
creating a second one. Stay under 10 DNS lookups in total.

### DKIM: a signature that proves the mail is from you

The sending service signs every message with a private key and gives you a public key (or CNAME records) to publish:

```
<selector>._domainkey.example.com.   TXT   "v=DKIM1; k=rsa; p=MIIBIjANBgkq…"
```

Turn DKIM signing on in the service after the record is visible. Use 2048-bit keys.

### DMARC: what receivers should do when checks fail

```
_dmarc.example.com.   TXT   "v=DMARC1; p=none; rua=mailto:dmarc@example.com"
```

Start with `p=none` and read the reports for two to four weeks. When only your services appear and they pass, move to
`p=quarantine` and later `p=reject`. Gmail and Yahoo require a DMARC record from bulk senders, and SPF or DKIM must
align with the sender's domain.

## 4. Configure the shop

```ini
EMAIL_DELIVERY=Smtp
EMAIL_FROM_ADDRESS=no-reply@shop.example.com
SMTP_HOST=smtp.your-service.example
SMTP_PORT=587
SMTP_USER=…
SMTP_PASSWORD=…
```

Then `docker compose ... up -d api`. Set the shop's contact email (admin panel, Store settings) to a mailbox someone
reads: customers reply there, not to `no-reply@`.

## 5. Test

1. Create an account on the shop with an address at Gmail or Outlook and open the confirmation email.
2. In Gmail: "Show original" must say `SPF: PASS`, `DKIM: PASS` and `DMARC: PASS` with your domain.
3. A test service (e.g. mail-tester.com) scores the message and lists what is missing.
4. If nothing arrives: `docker compose ... logs api | grep -i smtp` shows the SMTP server's answer.

## 6. Good to know

- **Reverse DNS (PTR):** only for your own mail server: its IP must resolve to a name that resolves back to it.
- **Wishlist alerts** carry a one-click unsubscribe header (`List-Unsubscribe`), which Gmail and Yahoo require. At
  most one alert email per customer every 20 hours.
- **Newsletters are not sent by the shop.** The admin panel exports the confirmed subscribers with their unsubscribe
  links for your newsletter service, which needs its own SPF/DKIM setup.
- **Iran:** some foreign sending services do not accept Iranian customers or servers; use an Iranian provider or your
  host's mail server, with the same SPF, DKIM and DMARC records.
