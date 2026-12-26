# OnlineShop: system administrator's guide

[فارسی](fa.md) · [Shop admin guide](../admin-guide/en.md) · [Customer guide](../user-guide/en.md) ·
[Email delivery (SPF, DKIM, DMARC)](email.en.md) · [Technical reference: deploy/README.md](../../deploy/README.md)

This guide is for whoever installs and runs a shop: the server, the domain, the configuration, backups, updates and
monitoring. Running the shop itself (products, orders, staff) is in the [shop admin guide](../admin-guide/en.md).

## 1. What runs

One shop is one copy of a small stack:

| Part | What it does | Reachable from |
|---|---|---|
| `db` | PostgreSQL 18: all data, also the keys that sign sessions and links | inside the stack only |
| `api` | ASP.NET Core API: all rules, prices, payments, emails, background jobs | inside the stack only |
| `web` | Next.js storefront and admin panel; forwards `/api/*` to the API | `127.0.0.1:WEB_PORT` (default 3000) |
| `backup` | daily backup of the database and media, verified by a test restore | inside the stack only |
| `search` | optional OpenSearch (profile `search`) | inside the stack only |

Only the web port is published, and only on the loopback address. A reverse proxy on the host (nginx, Caddy, IIS)
terminates TLS and forwards to it. The same images serve every shop; everything shop-specific is in one env file.

**Requirements:** a 64-bit Linux server (or Windows, section 9) with 2 CPU cores, 4 GB RAM (8 GB with the bundled
OpenSearch) and disk for the database, the media and about two weeks of backups. Docker Engine 24+ with the
Compose plugin. A domain name whose DNS you control.

## 2. Install on Linux

```bash
# Docker Engine and the Compose plugin: https://docs.docker.com/engine/install/ (or your distribution's packages)
git clone <repository> /opt/onlineshop && cd /opt/onlineshop
cp deploy/.env.example deploy/.env && chmod 600 deploy/.env
nano deploy/.env                      # section 3
docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d      # pulls REGISTRY/IMAGE_TAG
# or build the images on this server instead of pulling them:
docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d --build
docker compose -f deploy/docker-compose.yml --env-file deploy/.env ps
```

On the first start the API creates the database tables, the roles and the first admin account (`ADMIN_EMAIL`,
`ADMIN_PASSWORD`). Sign in at `https://<your domain>/<language>/account/login`, then change the password and turn on
two-step sign-in (Account page). The admin panel is at `/<language>/admin`.

### Domain and TLS

1. Point the domain's `A`/`AAAA` records (and `www`, if you want it to redirect) at the server.
2. Get a certificate, e.g. with certbot: `certbot certonly --nginx -d shop.example.com -d www.shop.example.com`.
3. Use [deploy/nginx.conf](../../deploy/nginx.conf) as the site configuration: it redirects HTTP and `www` to one
   canonical `https://` host (search engines must see one address), allows uploads up to 52 MB and forwards to
   `127.0.0.1:3000`. Reload nginx.
4. Open only ports 80 and 443 in the firewall. SSH as you usually do.

`SITE_URL` must be exactly the canonical address (`https://shop.example.com`, no trailing slash): emails, sitemaps,
payment return addresses and the request-origin check (CSRF) all use it.

## 3. Configuration

Everything is in `deploy/.env`; [deploy/.env.example](../../deploy/.env.example) explains every value. The file holds
secrets: keep it readable by root only, never commit it, and keep a copy somewhere safe (it is **not** in the
backups). After a change: `docker compose ... up -d` (only the changed containers restart).

| Group | Values | Notes |
|---|---|---|
| Shop | `STORE_NAME`, `STORE_LOCALES`, `DEFAULT_LOCALE`, `SITE_URL`, `STORE_CURRENCY`, `PHONE_REGION`, `SHIPPING_COUNTRIES` | Never change the base currency once products have prices: prices are stored in it and are not converted. |
| Security | `RATE_LIMIT_PER_MINUTE`, `RATE_LIMIT_AUTH_PER_MINUTE` | API requests per minute from one visitor address (default 300), and for sign-in, sign-up and SMS codes (default 20; per address, or per account once signed in). Pages the web server renders are not counted. Raise them when many customers share one address (mobile networks, offices) and see "too many requests". |
| Orders | `ORDER_PAYMENT_MINUTES` | How long an unpaid order holds its items before it is canceled (default 15). Shops that confirm bank transfers by hand: up to 1440 (a day). |
| Indexing | `SEO_ALLOW_INDEXING` | `true` only on the real production shop; test copies stay `false` (noindex everywhere). |
| Accounts | `AUTH_EMAIL_SIGN_UP`, `AUTH_PHONE_SIGN_UP`, `GUEST_CHECKOUT`, `REQUIRE_STAFF_TWO_FACTOR` | `REQUIRE_STAFF_TWO_FACTOR=true` is recommended once every colleague has an authenticator app. |
| Email | `EMAIL_*`, `SMTP_*` | Required: account confirmation, password reset, order emails. See [email delivery](email.en.md). |
| SMS | `SMS_PROVIDER` and its keys | Optional. Without it, sign-in with a mobile number and SMS order messages are off. |
| Payments | `ZARINPAL_*`, `MELLAT_*`, `SADAD_*`, `STRIPE_*`, `PAYPAL_*` | Optional; a gateway appears only when its keys are set. Without one, staff record payments by hand. |
| External sign-in | `GOOGLE_*`, `FACEBOOK_*`, `MICROSOFT_*` | Optional; leave empty for a shop hosted in Iran. |
| Web Push | `WEBPUSH_*` | Optional; generate the keys once (comment in the file) and keep them. |
| Search | `SEARCH_*` | Optional; see [deploy/README.md](../../deploy/README.md#search-engine-optional). |
| Image search | `IMAGE_SEARCH`, `IMAGE_SEARCH_MODELS` | `true` offers the photo button in the search box once the model file is in `IMAGE_SEARCH_MODELS` (default `./models` beside the compose file). Below. |
| AI assistant | `ASSISTANT_PROVIDER`, `ASSISTANT_URL`, `ASSISTANT_MODEL`, `ASSISTANT_MAX_CONCURRENT`, `ASSISTANT_TIMEOUT_SECONDS`, `ASSISTANT_CUSTOMER_QUESTIONS`, `ASSISTANT_GUEST_QUESTIONS`, `ASSISTANT_SHOP_QUESTIONS`, `OLLAMA_IMAGE`, `OLLAMA_KEEP_ALIVE` | `ASSISTANT_PROVIDER=Ollama` switches the assistant on; the questions are limits a day. Below. |
| Backups | `BACKUP_TIME`, `BACKUP_KEEP_DAYS`, `BACKUP_DIR` | Section 5. |
| Web | `WEB_PORT`, `WEB_BIND`, `REVALIDATE_SECRET` | `REVALIDATE_SECRET`: a long random value. |
| Images | `REGISTRY`, `IMAGE_TAG`, `POSTGRES_IMAGE` | `IMAGE_TAG` pins the release (e.g. `1.0.0`); section 6. |

The shop staff can later turn **off** (never on) in the admin panel what the configuration offers: sign-up methods,
guest checkout, each gateway, each external sign-in, SMS. Keys and passwords never appear in the panel.

### Payment gateways

- **ZarinPal, Mellat, Sadad (Iran):** the bank or ZarinPal registers the shop's domain and server IP; the shop must
  be hosted in Iran. Prices in IRR or IRT. Try ZarinPal with `ZARINPAL_SANDBOX=true` first.
- **Stripe:** create a webhook endpoint at `https://<domain>/api/v1/payments/stripe/webhook` for the events
  `checkout.session.completed` and `checkout.session.expired`; put its signing secret in `STRIPE_WEBHOOK_SECRET`.
  Test with an `sk_test_…` key.
- **PayPal:** a REST app, and a webhook at `https://<domain>/api/v1/payments/paypal/webhook` for
  `CHECKOUT.ORDER.APPROVED` and `PAYMENT.CAPTURE.COMPLETED`; its id goes in `PAYPAL_WEBHOOK_ID`. Test with
  `PAYPAL_SANDBOX=true` and a sandbox app.

A payment counts only after the server has confirmed it with the gateway; the browser's return alone never marks
an order as paid.

### SMS

`SMS_PROVIDER=Kavenegar` or `SmsIr` (Iran) or `Twilio` (elsewhere). Kavenegar and SMS.ir send codes only through a
"verify" template that you create in their panel (see the comments in `.env.example`); order messages need their own
templates, or are left out.

### External sign-in

Register the redirect address `https://<domain>/api/v1/account/external/<google|facebook|microsoft>/oauth-callback` in
the provider's console and set the client id and secret. A provider without keys is never offered.

### Image search

Image search runs an open vision model (CLIP ViT-B/32, MIT licence) on the shop's own server; no outside service is
used, so it also works in Iran. The shop never downloads the model by itself: put the file in `deploy/models` once
(the commands and the SHA-256 checksum are in `deploy/models/README.md`), set `IMAGE_SEARCH=true` and restart the API
(`docker compose … up -d api`).

- **Memory and processor:** the file is about 89 MB; the API needs about 300–500 MB more once the first photo is
  searched. A photo takes a fraction of a second of processor time; at most two are worked on at once, and each visitor
  may send 10 a minute (`RateLimiting__ImageSearchPermitPerWindow`).
- **Product pictures** get their vectors in the background: a few hundred a minute after a restart, then new pictures
  within a minute. The API log says "Made the image search vectors of N product images". A new model file makes them
  all again.
- **Off or missing:** without the file the API log says "Image search is off: no vision model at …" and the
  photo button does not appear. Nothing else changes.

### AI assistant

The assistant answers customers from the shop's own data. An open model runs on your server through Ollama; no question leaves it, no
account or key is needed, and it also works in Iran. The parts are free software: the agent (Microsoft Agent Framework) and Ollama under the
MIT licence, the default model Qwen3.5 4B under Apache 2.0.

1. Set `ASSISTANT_PROVIDER=Ollama` in `deploy/.env`, and `COMPOSE_PROFILES=assistant` (with an NVIDIA card and the NVIDIA Container
   Toolkit: `assistant-gpu`), so that every start includes the model server.
2. Start it and download the model once (about 3.3 GB; with the card the service is called `ollama-gpu`):

```bash
docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d
docker compose -f deploy/docker-compose.yml --env-file deploy/.env exec ollama ollama pull qwen3.5:4b
```

3. The admin panel's **AI assistant** page says "Ready" when the model answers, or what is missing. Ask some questions in each language of the
   shop before customers do.

- **Hardware:** Plan about 5 GB of memory on top of the shop's own. Measured with the default model: with an NVIDIA RTX 3050 laptop card (4 GB of its memory used) an answer takes 2 to 5 seconds; without a card, on an 8-core Core i5 laptop, about 20 to 45 seconds (estimated from its reading and writing speed). A card is strongly recommended. Loading the model takes up to a minute after a start, then it stays in memory.
- **Languages:** tried in all five. Persian, English, German and Arabic read well; Armenian answers have the right facts, but clumsy sentences.
- **Several questions at once** wait for each other. `ASSISTANT_MAX_CONCURRENT=2` answers two at a time and needs more memory.
- **Limits a day:** 60 questions for a customer, 20 for a guest, 2000 for the whole shop; besides, 8 a minute and 200 a day for each account
  or address.
- **Privacy:** Ollama has no password: never publish its port. Conversations are deleted after 30 days.
- **Your reverse proxy** must not buffer the answers (`X-Accel-Buffering: no` is sent, which nginx follows).
- **A server without internet:** pull the model on another computer and copy its `models` folder into the `ollama` volume
  (`/root/.ollama/models`). The model is not part of the backups.
- **A demo shop** without a model answers from a small script with the shop's real products and prices.

## 4. Several shops on one server

Give each shop its own env file (e.g. `shops/a.env`) with its own `COMPOSE_PROJECT_NAME`, `WEB_PORT` and `BACKUP_DIR`,
and one nginx `server` block per domain. Start each with
`docker compose -f deploy/docker-compose.yml --env-file shops/a.env up -d`. All shops use the same images and are
updated together by `deploy/update.sh shops/a.env shops/b.env` (section 6).

## 5. Backups

The `backup` container makes a set every day at `BACKUP_TIME` (UTC), proves each one by restoring it into a scratch
database, and keeps `BACKUP_KEEP_DAYS` days (never fewer than the last three). A set is a folder in `BACKUP_DIR`
(default `deploy/backups/`) with the database, the uploaded media, a manifest and checksums. Details:
[deploy/README.md](../../deploy/README.md#backups).

What you must do yourself:

1. **Copy the sets off the server** every day: rsync, rclone or your provider's backup. Sets contain customers'
   personal data: encrypt the copies (e.g. `rclone crypt`, `restic`) and limit who can read them.
2. **Keep `deploy/.env`** (and the nginx configuration) somewhere safe: they are not in the sets.
3. **Watch the backup health** (section 7) and, a few times a year, practise a full restore on a spare server.

```bash
bash deploy/restore.sh --list                         # the sets, newest first
bash deploy/restore.sh 20261217-013000-scheduled      # asks for the name again, then restores
```

Moving to a new server: install as in section 2 with the old `.env`, copy a set into `BACKUP_DIR`, start the stack,
then run `deploy/restore.sh` with that set.

## 6. Updates

```bash
cd /opt/onlineshop && git pull                         # the scripts and compose file of the new version
# set IMAGE_TAG in deploy/.env to the new version, then:
bash deploy/update.sh                                  # or: bash deploy/update.sh --build (build here)
```

`update.sh` first makes a verified backup set `…-pre-update` (it also records the running images), then pulls or
builds the new images, restarts the stack (the API updates the database on start) and waits until the API reports
ready. If any step fails it stops and prints the exact `deploy/restore.sh` command that brings the shop back to the
state before the update, including the old images. With several shops it updates them one after the other and stops
at the first failure.

Update regularly: security fixes reach you only through updates. Each version and what it needs from you (a change in
`.env`, a manual step) is in [CHANGELOG.md](../../CHANGELOG.md): read it before raising `IMAGE_TAG`. A patch or minor
release (1.0.1, 1.1.0) never needs one.

## 7. Monitoring

| What | How | Healthy |
|---|---|---|
| Containers | `docker compose ... ps` | every container `running`; `web` and `backup` `healthy` |
| Shop reachable | an external uptime check on `https://<domain>/robots.txt` | HTTP 200 |
| API and database | `docker compose ... exec web wget -qO- http://api:8080/health/ready` | `Healthy` |
| Backups | the `backup` container's health | `unhealthy` = no good backup for 26 hours: `docker compose ... logs backup` |
| Errors | `docker compose ... logs --since 1h api` | no lines of level `ERR` or `FTL` |
| Sign-in attacks | `logs api` warnings "Sign-in failed", "Sign-in refused", "Second sign-in step failed", "burned after too many wrong attempts" | a few a day |
| Slow database | `logs api` warnings "Slow database command" (over 500 ms) | rare |
| Disk | `df -h`, `docker system df` | space for the database to double and for the backups |
| Certificate | certbot's timer renews it; your uptime check should warn 14 days before expiry | |

Logs go to Docker; each container keeps at most 5 files of 10 MB. To keep them longer, ship them to your log system
(journald or syslog log driver, Loki, …). Logs never contain passwords, card numbers or codes; sign-in events name the
user id only.

Useful commands:

```bash
docker compose -f deploy/docker-compose.yml --env-file deploy/.env logs -f api      # follow the API log
docker compose -f deploy/docker-compose.yml --env-file deploy/.env restart api web  # restart without data loss
docker compose -f deploy/docker-compose.yml --env-file deploy/.env exec db psql -U onlineshop onlineshop
```

## 8. Security checklist

- `SITE_URL` is `https://…`, `SEO_ALLOW_INDEXING=true` only on production, `AUTH_SECURE_COOKIES=true`.
- `deploy/.env` is mode 600; `POSTGRES_PASSWORD`, `ADMIN_PASSWORD` and `REVALIDATE_SECRET` are long random values;
  the first admin's password was changed after the first sign-in.
- Only 80/443 (and SSH) are open; `WEB_BIND` stays `127.0.0.1`; the database and search ports are never published.
- Staff use two-step sign-in (`REQUIRE_STAFF_TWO_FACTOR=true`).
- Backups are copied off the server, encrypted.
- The server's packages and the shop are updated regularly.

More: [docs/SECURITY.md](../SECURITY.md) (in Persian; the OWASP Top 10 checklist of the code).

## 9. Windows servers

The images are Linux images. On Windows:

- **Windows 10/11 or a server with Docker Desktop** (WSL 2 backend): everything above works the same, in PowerShell
  for `docker compose` and in Git Bash or WSL for `deploy/update.sh` and `deploy/restore.sh`. Use IIS (URL Rewrite +
  Application Request Routing) or nginx for Windows as the TLS reverse proxy to `127.0.0.1:3000`. Check Docker
  Desktop's licence terms for your company size.
- **Windows Server without Docker Desktop:** run a small Linux virtual machine (Hyper-V) with Docker, or install
  without Docker (section 10).

## 10. Without Docker (advanced)

The parts can run directly on a server: PostgreSQL 18, the ASP.NET Core 10 runtime and Node.js 26 LTS.

1. **Database:** create a login and an empty database owned by it (`CREATE ROLE onlineshop LOGIN PASSWORD '…';
   CREATE DATABASE onlineshop OWNER onlineshop;`). The API creates the tables and the `pg_trgm` extension itself.
2. **API:** `dotnet publish src/OnlineShop.Api -c Release -o /opt/onlineshop/api -p:OpenApiGenerateDocuments=false`.
   Run `dotnet OnlineShop.Api.dll` in that folder with the environment variables of the `api` service in
   [docker-compose.yml](../../deploy/docker-compose.yml) (same names, e.g. `Store__PublicUrl`), plus
   `ASPNETCORE_ENVIRONMENT=Production`, `ASPNETCORE_URLS=http://127.0.0.1:5000`,
   `ConnectionStrings__Default=Host=localhost;Database=onlineshop;Username=onlineshop;Password=…` and
   `Database__MigrateOnStartup=true`. Uploads go to `App_Data/media` in that folder (`Storage__LocalPath` moves them).
3. **Web:** in `apps/web`: `npm ci && npm run build`, then copy `.next/standalone/` to `/opt/onlineshop/web`,
   `.next/static/` to `/opt/onlineshop/web/.next/static/` and `public/` to `/opt/onlineshop/web/public/`. Run
   `node server.js` there with `NODE_ENV=production`, `PORT=3000`, `HOSTNAME=127.0.0.1`,
   `API_INTERNAL_URL=http://127.0.0.1:5000`, `SITE_URL`, `SEO_ALLOW_INDEXING` and `REVALIDATE_SECRET`.
4. **Services:** run both as services that restart on failure (systemd units on Linux; on Windows a service wrapper
   or Task Scheduler "at startup"), start the API first, and put the reverse proxy in front of port 3000.
5. **Backups:** the scripts in `deploy/backup/` run on the host too (POSIX sh, PostgreSQL 18 client tools, tar), e.g.
   from cron at 01:30:
   `PGHOST=localhost PGUSER=onlineshop PGDATABASE=onlineshop BACKUP_DIR=/var/backups/onlineshop
   MEDIA_DIR=/opt/onlineshop/api/App_Data/media sh /opt/onlineshop/src/deploy/backup/backup.sh scheduled`
   (the password in `~/.pgpass`). Restore with `restore.sh --replace <set>` after stopping both services.
6. **Updates:** back up, stop, replace both folders with the new build, start; the API updates the database on start.

## 11. SQL Server, MySQL and an external search engine

The API also runs on SQL Server 2019+ or MySQL 8.4+, and can use OpenSearch or Elasticsearch for search in a large
catalogue. Both are described in [deploy/README.md](../../deploy/README.md#sql-server-or-mysql-instead-of-postgresql-optional).
The `backup` service is for PostgreSQL only; back those databases up with their own tools, together with the media.

## 12. Hosting in Iran

- Host in Iran: Iranian gateways accept only Iranian servers, and international services may be blocked.
- Pull the images from a registry reachable from Iran (`REGISTRY`; the same for `POSTGRES_IMAGE`) or build them on
  the server.
  Use OpenSearch rather than Elasticsearch.
- Leave external sign-in and Web Push off (they depend on services outside the country). SMS: Kavenegar or SMS.ir.
- The shop loads no fonts, scripts or images from outside services, so pages work when international traffic is cut.

## 13. Troubleshooting

| Symptom | Look at |
|---|---|
| The API keeps restarting | `logs api`: usually a missing or invalid value; the message names the setting. |
| "Cross-site request rejected" (`security.origin_rejected`) when saving or signing in | `SITE_URL` differs from the address in the browser (scheme, `www`, port). |
| Signed out after every request | `AUTH_SECURE_COOKIES=true` on a plain-HTTP test instance: use HTTPS or set it `false` there. |
| No emails | `logs api` for SMTP errors; [email delivery](email.en.md). |
| Uploads fail with 413 | the proxy's body limit (`client_max_body_size 52m` in nginx). |
| Payments stay "pending" | the gateway's webhook address and secret (Stripe/PayPal); the server's IP registered with the bank (Iran). |
| `backup` unhealthy | `logs backup`; disk space; the database password. |
