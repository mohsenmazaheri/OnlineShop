# Changelog

Versions follow [Semantic Versioning](https://semver.org/): a patch release only fixes, a minor release adds features
(database migrations apply by themselves), a major release needs the operator to act (read its upgrade notes).
How to make a release: [docs/RELEASING.md](docs/RELEASING.md).

## Unreleased

New, both off until the operator turns them on, both on the shop's own server (no outside AI service):

- **AI shopping assistant:** answers questions about products, prices, stock, delivery, returns and the customer's own
  orders in all five languages, only from the shop's data. An open-source model runs through Ollama (`ASSISTANT_PROVIDER`,
  compose profiles `assistant` and `assistant-gpu`, about 5 GB of memory). Admin page with the questions, a report and the
  shop's own facts. Conversations are deleted after 30 days. New tables `assistant_conversations`, `assistant_messages`,
  `assistant_days`, `assistant_texts`.
- **Image search:** a photo button in the search box lists the products that look like a photo. A vision model (CLIP
  ViT-B/32, about 89 MB) runs in the API; the photo is shrunk in the browser and never stored. Needs the model file
  (`deploy/models/README.md`) and `IMAGE_SEARCH=true`. New table `product_image_vectors`.
- **Demo shop:** photos instead of drawings for every product and category (Unsplash, sources in
  `apps/web/public/demo/CREDITS.md`) and a three-dimensional banner. A running demo shop changes over once at its next start; real
  shops are not touched.
- **Fixed:** the cart no longer shows a product's deleted picture.
- **Fixed:** the remove button of products, specifications, brands and other lists no longer says "Remove from staff".
- The migrations for every database apply by themselves.

Fixes from the QA review ([docs/QA-REPORT.md](docs/QA-REPORT.md), Persian):

- **Rate limit:** pages rendered by the web server no longer share one API limit (busy shops showed "shop unavailable").
  Limits are per visitor address and can now be set in `.env`: `RATE_LIMIT_PER_MINUTE` (default 300) and
  `RATE_LIMIT_AUTH_PER_MINUTE` (default 20).
- **Order alerts:** the shop's contact email is told about new orders, online payments, return requests and payments
  that need a person (Store settings → Order alerts, on by default).
- **Customers** page in the admin panel: search, orders, addresses, suspend and reactivate.
- **Automatic 301 redirects** when the slug of a category, sub-category, brand, landing page, post or page changes.
- **Warehouse** staff can mark orders shipped or delivered and receive returned parcels (new permission
  `orders.fulfil`).
- Numbers inside translated texts use the language's digits (Persian, Arabic); refund amounts are formatted as money.
- **Sign-up no longer tells whether an email has an account:** every sign-up answers "check your inbox"; a new
  address gets a confirmation link, a taken one a password link for its owner. Signing in with an email needs a
  confirmed email (the right password before that sends the link again); a password reset confirms the email.
- **Account rate limit:** signed-in customers are counted per account, visitors per address; default 20 a minute
  (`RATE_LIMIT_AUTH_PER_MINUTE`, was 10).
- A request with a missing or malformed field now answers 400 instead of 500 (some forms with a field left out failed
  with a server error).
- Switching language on a product, category or post page goes straight to that language's address.
- Search, cart, sign-in and sign-up pages have a description; the blog list has structured data (`Blog`).
- Demo shops: product images have alternative texts, long product names have short search titles, and a demo shop
  without shipping methods gets three (standard, express, pick-up) in every language.

New:

- **Credit notes:** every refund of an invoiced order gets a printable credit note with its own gapless numbers, the
  invoice it corrects, the returned items and the tax inside the amount paid back. Customers, guests (through the order
  link) and staff open it from the refund on the order page.

Upgrade notes: database migrations add the order alerts setting and the credit notes table (applied on start). Refunds
recorded before the upgrade get their credit notes, numbered from 1 in the order they were recorded, within a minute
of the start. Customers who signed up with an
email and never confirmed it get the confirmation link again at their next sign-in (or confirm by resetting the
password); staff, phone and external-login accounts are not affected.

## 1.0.0 — 2026-12-17

The first release: a complete single-store online shop for small businesses.

**Storefront**
- Five languages (Persian, English, Armenian, German, Arabic) with right-to-left layouts, light and dark themes, an
  installable PWA, mobile first.
- Server-rendered, SEO-complete pages with JSON-LD, sitemaps, redirects, landing pages, blog and content pages, real
  404 responses; Lighthouse mobile ≥ 90, WCAG 2.2 AA.
- Search in PostgreSQL with synonyms, typo suggestions and keyboard-layout fixes, or OpenSearch/Elasticsearch for large
  catalogues; faceted listings, comparison, reviews, wishlist with price and stock alerts, special offers.
- Guest and customer carts, checkout with shipping methods, tax and discount codes, display and payment currencies.

**Accounts and security**
- Sign-in by email or mobile number (SMS codes), Google/Facebook/Microsoft, two-step sign-in, data export and erasure.
- Staff roles (Administrator, Shop manager, Warehouse, Accountant), invitations, change log.
- OWASP Top 10 checklist and a ZAP baseline scan in CI.

**Sales and back office**
- Order lifecycle with emails, SMS and browser notifications, customer messages, gapless invoices, returns and refunds.
- Payment gateways: ZarinPal, Mellat, Sadad, Stripe, PayPal (payments confirmed on the server only).
- Inventory ledger with warehouses, purchases at average cost, stocktakes and reservations.
- Double-entry accounting with automatic entries, cash and bank, trial balance and reports.
- Own visit statistics without cookies, sales by channel, marketing tags after consent, product feeds (Google, Meta,
  Torob, Emalls), newsletter sign-up.

**Operations**
- One Docker stack per shop, images on GitHub Container Registry; PostgreSQL 18, or SQL Server 2019+ / MySQL 8.4+.
- Daily verified backups, `deploy/update.sh` (backup first, rollback command on failure), `deploy/restore.sh`.
- Guides for customers, shop staff and system administrators in English and Persian (`docs/*-guide`).

**Upgrade notes for installations from before 1.0** (built from the repository):
- Images are now `ghcr.io/mohsenmazaheri/onlineshop-api` and `onlineshop-web`: set `REGISTRY=ghcr.io/mohsenmazaheri`
  and `IMAGE_TAG=1.0.0` in `deploy/.env` (or keep building with `deploy/update.sh --build`). `latest` now means the
  newest release; the main branch is published as `main`.
- The web port listens on 127.0.0.1 only (`WEB_BIND`); a reverse proxy on another machine needs `WEB_BIND=0.0.0.0`
  and a firewall rule.
- New optional settings: `ORDER_PAYMENT_MINUTES` (how long an unpaid order is held, default 15) and `POSTGRES_IMAGE`.
