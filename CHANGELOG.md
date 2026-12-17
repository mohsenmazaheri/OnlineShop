# Changelog

Versions follow [Semantic Versioning](https://semver.org/): a patch release only fixes, a minor release adds features
(database migrations apply by themselves), a major release needs the operator to act (read its upgrade notes).
How to make a release: [docs/RELEASING.md](docs/RELEASING.md).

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
