# OnlineShop

A fast, secure, multilingual online shop for small businesses: an **ASP.NET Core 10 Web API on PostgreSQL** (or SQL Server or MySQL) and a
**Next.js 16 PWA** storefront with its admin panel, in one repository. One Docker stack per shop, on Linux or Windows;
the same images serve every shop.

![Home page](docs/images/home.webp)

| Product page | Category listing with filters |
|---|---|
| ![Product page](docs/images/product.webp) | ![Category listing](docs/images/category.webp) |
| **Search** | **Product comparison** |
| ![Search results](docs/images/search.webp) | ![Product comparison](docs/images/compare.webp) |
| **Cart** | **Checkout** |
| ![Cart](docs/images/cart.webp) | ![Checkout](docs/images/checkout.webp) |
| **AI shopping assistant** | **Image search** |
| ![AI shopping assistant](docs/images/assistant.webp) | ![Image search](docs/images/image-search.webp) |
| **Admin panel** | **Admin: products** |
| ![Admin panel](docs/images/admin.webp) | ![Admin products](docs/images/admin-product.webp) |
| **Admin: shipping and tax** | **Persian (RTL) on a phone, light and dark** |
| ![Admin shipping and tax](docs/images/admin-shipping.webp) | ![Persian home](docs/images/mobile-fa.webp) ![Persian product page, dark theme](docs/images/mobile-fa-dark.webp) |

*Screenshots of the local demo shop (demo catalog, English unless noted). Product photos: Unsplash
([sources](apps/web/public/demo/CREDITS.md)); the banner is our own three-dimensional scene ([source](scripts/demo-banner)).*

## Features

**Storefront**
- Five languages (Persian, English, Armenian, German, Arabic) with right-to-left layouts, light and dark themes,
  installable as a PWA, mobile-first.
- Server-rendered, SEO-complete pages: canonical and hreflang addresses, JSON-LD matching the visible price and stock,
  sitemaps, redirects, landing pages for much-searched combinations, a blog and content pages.
- Full-text search in PostgreSQL (synonyms, typo suggestions, keyboard-layout fixes), optionally OpenSearch or
  Elasticsearch; category and brand listings with faceted filters.
- Product variants (colour, size, …), specifications, comparison, reviews with moderation, wishlist, special offers
  with countdowns, display currencies with the shop's own rates.
- Cart for guests and customers (merged after sign-in), checkout with saved or new addresses, shipping methods,
  tax and discount codes. Prices and totals are always computed on the server.

**AI on the shop's own server** (optional, no outside AI service)
- **Shopping assistant:** answers questions about products, prices, stock, delivery, returns and the customer's own
  orders in five languages, streamed as it writes, with live product cards under the answer.
- **Image search:** take or choose a photo and see the products that look most like it.

**Accounts and security**
- Sign-in by email or mobile number (SMS codes, optional), external logins, two-factor authentication, address
  book, download or erase all personal data.
- HttpOnly session cookies through the storefront (no tokens in the browser), CSRF origin checks, rate limits,
  permission-based staff roles (Admin, Manager, Warehouse, Accountant).

**Admin panel**
- Products with images, videos and variants; categories, brands, specification templates; bulk import and export
  (Excel/CSV); SEO redirects and synonyms.
- Inventory: stock ledger per warehouse, purchases with average cost, stocktakes, reservations for unpaid orders.
- Shipping methods and tax, discount codes, currencies and rates, branding (logo, colours, layout), staff and
  invitations with an audit log.

**Orders, payments and accounting**
- Order lifecycle with emails, SMS and browser notifications, messages with the customer, printable invoices with
  gapless numbers, returns and refunds.
- Payment gateways: ZarinPal, Mellat and Sadad (Iran), Stripe and PayPal; payments are confirmed on the server only.
- Double-entry accounting: automatic entries for sales, refunds and stock, cash and bank, trial balance, profit and
  loss, balance sheet and tax reports (Excel export).

**Marketing**
- The shop's own visit and sales statistics without cookies, sales by channel, search phrases, pages not found;
  optional Google, Meta and Matomo tags after cookie consent; product feeds for Google, Meta, Torob and Emalls;
  newsletter sign-up, wishlist price and stock alerts.

**Operations**
- Daily verified backups, one-command updates with an automatic backup and rollback, health checks.
- Tested for performance (Lighthouse), accessibility (WCAG 2.2 AA) and security (OWASP Top 10, ZAP).

The full plan and every recorded decision are in [docs/ROADMAP.md](docs/ROADMAP.md) (Persian); releases and their
upgrade notes in [CHANGELOG.md](CHANGELOG.md).

## How the AI features work

Both run on the shop's own hardware with open models, work without any API key, and are off until the operator turns
them on.

**Shopping assistant** ([Application/Assistant](src/OnlineShop.Application/Assistant),
[OllamaAssistantAgent](src/OnlineShop.Infrastructure/Assistant/OllamaAssistantAgent.cs))

- **Agent with tools, not a text dump:** Microsoft Agent Framework over a local model (Ollama, Qwen3.5 4B by default) with
  seven read-only tools: search, product, comparison, shop information, content page, the customer's orders, and
  "offer a person".
- **Safe by construction:** the model never sees a customer id and cannot pass one. Ownership is a condition inside the
  query, taken from the session, so a prompt injection can at worst produce a wrong sentence, never another customer's data.
- **No made-up prices:** the answer is streamed sentence by sentence, and a sentence with an amount that no tool returned is
  dropped. The product cards are read from the database again.
- **Testable without a model:** the model sits behind `IAssistantAgent`; a scripted agent drives the same tools in the tests
  and in the demo shop. A separate question set in five languages measures a real model.
- **Limits:** questions a day for a guest, a customer and the whole shop, one question at a time per conversation, time and
  length limits, conversations deleted after 30 days.

**Image search** ([ClipImageEmbedder](src/OnlineShop.Infrastructure/Search/ClipImageEmbedder.cs),
[ImageSearch](src/OnlineShop.Application/Search/ImageSearch.cs))

- CLIP ViT-B/32 (ONNX, 8-bit, about 89 MB) runs inside the API with ONNX Runtime; no Python service.
- A background worker makes the vectors of new product images; they are stored in the database and compared in memory, so the
  feature behaves the same on PostgreSQL, SQL Server and MySQL without a vector extension.
- The browser shrinks the photo before the upload; the server compares it and forgets it.

## Guides

| For | English | فارسی |
|---|---|---|
| Customers | [Shopping guide](docs/user-guide/en.md) | [راهنمای خرید](docs/user-guide/fa.md) |
| Shop staff | [Shop admin guide](docs/admin-guide/en.md) · [Legal guide](docs/admin-guide/legal.en.md) | [راهنمای مدیر فروشگاه](docs/admin-guide/fa.md) · [راهنمای قانونی](docs/admin-guide/legal.fa.md) |
| Server administrators | [System administrator's guide](docs/sysadmin-guide/en.md) · [Email delivery](docs/sysadmin-guide/email.en.md) | [راهنمای مدیر سیستم](docs/sysadmin-guide/fa.md) · [ارسال ایمیل](docs/sysadmin-guide/email.fa.md) |

## Architecture

```
src/       .NET Clean Architecture: Domain, Application, Infrastructure, Infrastructure.Migrations.{PostgreSql,SqlServer,MySql}, Api
apps/web/  Next.js storefront and admin panel (PWA)
tests/     .NET unit (xUnit, SQLite) and integration tests (real PostgreSQL, SQL Server or MySQL)
deploy/    Dockerfiles, docker-compose, nginx example, backup, update and restore scripts
docs/      guides, roadmap, SEO/marketing design, security checklist, screenshots
```

- **Backend:** minimal APIs under `/api/v1`, business rules in Application services, EF Core code-first with one
  migrations project per database (PostgreSQL, SQL Server and MySQL).
- **Frontend:** Next.js App Router with server rendering and cache components; it talks to the API through its own
  proxy, so the session cookie never reaches JavaScript.
- **No runtime dependency on outside services:** fonts, icons and scripts are self-hosted (needed for shops hosted
  in Iran and for GDPR).

More: [docs/SEO-MARKETING.md](docs/SEO-MARKETING.md) · deploying a shop: [deploy/README.md](deploy/README.md) ·
working on the code (also for AI assistants): [CLAUDE.md](CLAUDE.md)

## Development quick start

Requirements: .NET SDK 10, Node.js 26 LTS, PostgreSQL 18.

```bash
dotnet tool restore
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Database=onlineshop_dev;Username=...;Password=..." --project src/OnlineShop.Api
dotnet run --project src/OnlineShop.Api          # http://localhost:5087, migrates the dev database
cd apps/web && npm install && npm run dev        # http://localhost:3000
```

**One F5 for both:** in Visual Studio open `OnlineShop.sln` and pick the **"API + web"** launch profile of
`OnlineShop.Api` (the first profile). It starts the API, runs `npm run dev` in `apps/web` (unless the storefront is
already running), opens the browser on the storefront and stops Next.js when debugging stops. The same from a
terminal: `dotnet run --project src/OnlineShop.Api --launch-profile "API + web"`. Run `npm install` in `apps/web`
once first. The `http` profile starts the API alone. If the connection string is missing, startup stops with the
exact user-secrets file it looked for.

**Demo data (local only):** in Development the API fills a demo catalog (about 22 products in all five languages) and
creates two accounts with confirmed emails: `customer@shop.localhost` (customer) and `admin@shop.localhost` (Admin).
The shared test password is in `src/OnlineShop.Api/appsettings.Development.json` (`DemoUsers`). The accounts are never
created in any other environment or with a non-local public URL. Emails in Development are not sent: they are saved
as `.eml` files in `src/OnlineShop.Api/App_Data/mail/` (SMS codes in `App_Data/sms/`).

**Tests:** `dotnet test` (integration tests need `IntegrationTests:AdminConnection`, see CLAUDE.md) and `npm test`
in `apps/web`. About 2,400 automated tests: 1,290 .NET unit
tests, 137 integration tests against a real database, and 1,001 web tests.

## Copyright

All rights reserved. The source is published for reading; no licence to use, copy or distribute it is granted.
