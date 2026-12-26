# CLAUDE.md

## Project overview

**OnlineShop**: a single-store online shop for small businesses. Cross-platform (Linux/Windows), mobile-first
PWA, fast and secure. Monorepo: **ASP.NET Core 10 Web API** on **PostgreSQL 18** (Clean Architecture: Domain /
Application / Infrastructure / Api) + **Next.js 16** storefront in `apps/web`. One Docker stack per shop; the same
images serve every shop.

**Plan and all recorded decisions: [docs/ROADMAP.md](docs/ROADMAP.md)** (Persian). Read it before starting, work on
one step at a time, mark the status there when a step is done. Done: phases 0, 2–11: 11a (page performance, Lighthouse CI), 11b (large catalogue), 11c (engine facets), 11d (SEO audit, real 404s) 11d2 (audit warnings: shipping/returns JSON-LD, page 404s), 11e (WCAG 2.2 AA, axe audit) and 11f (OWASP Top 10, ZAP
baseline); 12a (SQL Server), 12b (MySQL), 12c (backups, updates), 12d (guides); 12e (release 1.0) is ready, the tag is pending. v1.1 (open work: the roadmap section «نسخهٔ ۱.۱»): credit notes done. Phase 1 has a "remaining" list. SEO/marketing design: [docs/SEO-MARKETING.md](docs/SEO-MARKETING.md)
(acceptance checklist at its end). Security: [docs/SECURITY.md](docs/SECURITY.md) (OWASP Top 10 checklist; keep it current).

Key decisions (details in the roadmap):
- EF Core code-first, **one migrations project per provider** (PostgreSQL, SQL Server, MySQL; `snake_case`).
  Provider-specific SQL stays in that provider's migrations/config.
- Roles: one-person shop (`Admin` = everything) or staff roles `Manager`, `Warehouse`, `Accountant`. No multi-vendor.
- Single-tenant (no `tenant_id`). B2C physical goods only (no POS, digital, B2B).
- Currencies/gateways per deployment (Europe EUR/USD; Armenia AMD/EUR/USD; Iran IRR + ZarinPal/Sadad/Behpardakht;
  Stripe/PayPal elsewhere; no Paddle). Prices in a base currency, converted with admin rates + per-currency rounding;
  an order stores its currency and rate. Money always carries a currency.
- **No runtime dependency on external services**: self-host fonts, icons, scripts, images (no CDN, no Google Fonts,
  no `next/font/google`). Exceptions: opt-in marketing tags after cookie consent, and the background exchange-rate
  update (`ExchangeRates:Provider`, never during rendering). Iran: hosted in Iran, SMS OTP + email, no external logins.
- Search behind `IProductSearch`, chosen by `Search:Provider` (Postgres default; OpenSearch/Elasticsearch optional).
  PostgreSQL is the source of truth; displayed price/stock always come from it.
- SMS optional (works with SMS off). Tax: one rate per shop, PDF invoices, no e-invoicing in v1.
- Branding and layout templates are admin-editable without rebuild. Languages fa, en, hy, de, ar (RTL fa/ar), adding
  one must be cheap; content is translated manually only, untranslated fields fall back to the default language.
  Light + dark theme.

## Non-negotiable rules

1. **Every new class gets a unit test** (.NET `tests/` xUnit; web Vitest `*.test.ts(x)` next to the file). Never
   finish with failing or missing tests.
2. **SOLID / Clean Code**: thin endpoints, logic in Application services behind interfaces, presentation-only
   components, constructor injection, `TimeProvider` (never `DateTime.UtcNow`). Api → Infrastructure → Application → Domain.
3. **IDOR**: ids from URL/query/body are checked against the current user in the query itself
   (`x.Id == id && x.CustomerId == userId`) → 404 for others; staff may bypass. User id only from claims.
4. **No secrets in Git**: user-secrets, git-ignored `deploy/.env`/`.env*`, env vars in production; keys in Options sections.
5. **Prices and totals are computed on the server.** Payment success only via server-side verify/webhook with signatures.
6. **Copyright**: Digikala-*inspired* layout only; never their logo, name, colours, icons, images, texts or CSS.
7. Identity generics always use **`AppUser`**, never `IdentityUser`.
8. **Every public page is SEO-complete**: server-rendered (works without JS), title, description, canonical,
   hreflang, `lang`/`dir`, JSON-LD matching the visible price/stock, no layout shift. Filter/sort URLs canonicalize to
   the plain page; never change a public URL without a 301; non-production is always `noindex`.
9. No vulnerable packages: `dotnet list package --vulnerable --include-transitive`, `npm audit --omit=dev`; pin a
   patched version when a transitive one is vulnerable.
10. **Nothing shop-specific at build time**: store settings come from the API per request (`loadStore()`) or runtime
    env vars; never in `next.config.ts` or at module scope.

## Layout and commands

```
src/OnlineShop.{Domain,Application,Infrastructure,Api}, src/OnlineShop.Infrastructure.Migrations.{PostgreSql,SqlServer,MySql}
tests/OnlineShop.UnitTests (xUnit, SQLite in-memory, TestHost) and .IntegrationTests (real PostgreSQL or SQL Server, db per class)
apps/web (Next.js: src/app/[locale], src/proxy.ts, src/lib, openapi/OnlineShop.Api.json → src/lib/api/schema.d.ts)
deploy/ (Dockerfiles, docker-compose.yml, .env.example, nginx.conf, update.sh, restore.sh, backup/)
docs/ (ROADMAP.md, SEO-MARKETING.md, SECURITY.md, {user,admin,sysadmin}-guide/ in en + fa, images/ = README screenshots)
Directory.Build.props (net10.0, warnings = errors), Directory.Packages.props (central versions), dotnet-tools.json
```

```bash
dotnet tool restore && dotnet build OnlineShop.sln     # build also rewrites apps/web/openapi/*.json
dotnet test OnlineShop.sln [--filter "FullyQualifiedName~X"]
dotnet run --project src/OnlineShop.Api [--launch-profile "API + web"]   # :5087, migrates the dev DB
dotnet tool run dotnet-ef migrations add <Name> --project src/OnlineShop.Infrastructure.Migrations.PostgreSql --startup-project src/OnlineShop.Api
dotnet tool run dotnet-ef migrations has-pending-model-changes --project src/OnlineShop.Infrastructure.Migrations.PostgreSql --startup-project src/OnlineShop.Api
# SQL Server: the same two commands with ...Migrations.SqlServer, after (Git Bash; `--` arguments do not reach the app)
export Database__Provider=SqlServer ConnectionStrings__Default="Server=localhost;Database=onlineshop_design;Integrated Security=true;TrustServerCertificate=true"
# MySQL: ...Migrations.MySql with (database onlineshop_design created utf8mb4_bin first)
export Database__Provider=MySql ConnectionStrings__Default="Server=127.0.0.1;Port=3307;Database=onlineshop_design;User ID=root"
# apps/web (Node at C:\Program Files\nodejs; add to PATH in Git Bash)
npm run dev | test | lint | typecheck | build | gen:api
docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d --build
```

After a model change: a migration **for each provider** + `has-pending-model-changes` reports none for each. After an API contract change: build,
`npm run gen:api`, commit `openapi/*.json` and `schema.d.ts` (CI checks both). The `<summary>` of a type in the contract stays on one line: a break
inside it is written as `\r\n` on Windows and `\n` on Linux, and the check fails.

## Local environment (this machine)

- PostgreSQL 18 (`postgresql-x64-18`, :5432, `C:\Program Files\PostgreSQL\18\bin\psql.exe`). `onlineshop_dev` owned by
  the least-privilege login `onlineshop` (never `postgres`); `onlineshop_test` (CREATEDB) for `onlineshop_it_*` databases.
- Secrets (never print, never in tracked files): API user-secrets `ConnectionStrings:Default`,
  `Postgres:SuperuserPassword`, optional `Database:AdminEmail/AdminPassword`; integration tests
  `IntegrationTests:AdminConnection` (CI: `INTEGRATIONTESTS__ADMINCONNECTION`).
- The Claude app is MSIX: its `%APPDATA%` writes are virtualized, so `dotnet user-secrets set` from Claude never reaches
  Visual Studio. The user sets secrets in their own terminal.
- `DemoUserSeeder` (`customer@`/`admin@shop.localhost`, password in `appsettings.Development.json`) runs only in
  Development **and** with a local `Store:PublicUrl`; keep both guards. `DemoCatalogSeeder` (~22 products, all five
  languages, EUR prices converted; photos in
  `apps/web/public/demo/{products,categories,brand}/{name}/{1200,600,300}.webp` = the sizes of uploads, sources in its `CREDITS.md`, web
  `isShopImage`; the banner is drawn by `scripts/demo-banner`, a path traced three.js scene) only when `DemoCatalog:Enabled` (dev, or
  `DEMO_CATALOG=true` demo deployments; never a real shop); runs once (`DEMO-*` SKUs; later starts only fill what demo products lack: brands, image alt texts, short `MetaTitles`;
  a shop without shipping methods gets the demo `ShippingMethods`); edit `DemoCatalogData`.
- No Docker locally (CI builds images). .NET SDK 11.0.100 builds the net10.0 projects; builds fail during VS installs.
- WinNAT may reserve port ranges (2984–3083 hit port 3000, 5041–5140 hit the API's 5087): check `netsh interface ipv4
  show excludedportrange protocol=tcp`; meanwhile run the API with `-- --urls http://localhost:5300` and the web with
  `API_INTERNAL_URL=http://localhost:5300` (or move the web port with `Store__PublicUrl` set to it).
- Browser pane: no service workers (test PWA in a real browser); while hidden, `<Suspense>` content stays unrevealed
  (use `curl`). `.claude/launch.json`: `api` (5087), `web` (3000).
- SQL Server 2019 Enterprise runs here (`MSSQLSERVER`, Windows authentication, no password). Integration tests on it:
  `INTEGRATIONTESTS__PROVIDER=SqlServer INTEGRATIONTESTS__ADMINCONNECTION="Server=localhost;Integrated Security=true;
  TrustServerCertificate=true"` (creates and drops `onlineshop_it_*`).
- MySQL 9.7.4 (zip) in `D:\Software\mysql`, not a service: start it on **127.0.0.1:3307** (`bin/mysqld.exe --no-defaults
  --basedir=… --datadir=D:/Software/mysql/data --port=3307 --bind-address=127.0.0.1 --mysqlx=OFF`), root without a password
  (local only). Port 3306 is the user's own **MariaDB 11.8** service: never touch it. Integration tests:
  `INTEGRATIONTESTS__PROVIDER=MySql INTEGRATIONTESTS__ADMINCONNECTION="Server=127.0.0.1;Port=3307;User ID=root"`.
- No OpenSearch/Elasticsearch installed. To test against them, run the official Windows zips (security off, 127.0.0.1,
  9200/9201 as in CI) with `-Djdk.net.unixdomain.tmpdir=` a folder **outside AppData**: MSIX virtualizes AppData, so
  AF_UNIX connects there fail ("Invalid argument") and the JVM cannot start.
- OWASP ZAP 2.17.1 + Temurin JRE 21 in `D:\Software\zap` (no Docker here); same JVM flag:
  `java -Djdk.net.unixdomain.tmpdir=D:/Software/zap/tmp -jar ZAP_2.17.1/zap-2.17.1.jar -cmd -silent -dir D:/Software/zap/home
  -autorun .github/zap/baseline.yaml` with `TARGET` and `ZAP_REPORTS` set, against a production build.

## Backend conventions

- `UseSnakeCaseNamingConvention()`; Identity tables `users`, `roles`, … Raw SQL fragments are snake_case and valid in
  PostgreSQL **and** SQLite (`is_deleted = false`).
- **SQL Server** (12a, `Database:Provider=SqlServer`): `SqlServerModel` adapts the model only on SQL Server (the PostgreSQL
  model never changes): every text column `Latin1_General_100_BIN2` (exact comparison like PostgreSQL; the usual
  collations ignore case and the Persian half-space), `= false/true` in index filters and checks → `= 0/1`, and unique
  filtered indexes get `col IS NOT NULL` for nullable columns (SQL Server treats NULLs as equal). Statements written
  by hand need a SQL Server form where the syntax differs (`VisitCounter`: MERGE … WITH (HOLDLOCK) instead of ON
  CONFLICT; branch on `db.Database.IsSqlServer()`). Search on SQL Server is `SimpleProductSearch` (no typo tolerance)
  unless an external engine is set. The provider is read through `IOptions<DatabaseOptions>` when the first context is
  made (a test host adds its configuration after registration). Integration tests: `IntegrationTests:Provider`
  (PostgreSql default, SqlServer, MySql); PostgreSQL-only assertions sit under `ApiFactory.OnPostgreSql`.
- **MySQL** (12b, `Database:Provider=MySql`, Oracle `MySql.EntityFrameworkCore`; Pomelo stops at EF Core 9): `MySqlModel`
  adapts the model only on MySQL: every text column `utf8mb4_bin`; MySQL has no filtered indexes, so a filtered unique
  index covers virtual generated columns `unique_key_{index}{n}` = `CASE WHEN filter THEN col END` (NULLs never collide;
  virtual because a stored one may not sit on a cascading FK column), other filters are dropped; a unique index over more
  than 768 characters (InnoDB's 3072-byte key) keeps long text as `SHA2(col, 256)` (only `push_subscriptions.endpoint`),
  a long non-unique index throws. Upserts: `INSERT … ON DUPLICATE KEY UPDATE` (`db.Database.IsMySql()`). Search as on
  SQL Server. Databases are created `CHARACTER SET utf8mb4 COLLATE utf8mb4_bin`. `DateOnly` goes through a DateTime
  converter (MySql.Data cannot read `date` as DateOnly). **`ExecuteDelete`/`ExecuteUpdate` must not filter through a
  navigation** (the provider then selects from the target table in a subquery: MySQL error 1093); filter by key with
  `ids.Contains(x.FkId)`. Locked-for-good accounts use `AppUser.LockedForGood`, never `DateTimeOffset.MaxValue` (rounds past
  year 9999 in datetime(6)). EF's migration lock is server-wide and the driver blocks a thread while waiting, so MySQL
  integration tests migrate in `ApiFactory`, one class at a time (`Database:MigrateOnStartup=false` there).
- `BaseEntity`: Guid v7 `Id`, `CreatedUtc`, `ModifiedUtc?`, `IsDeleted` (`AuditableEntityInterceptor`). `Remove()` =
  soft delete + global filter (`IgnoreQueryFilters()`); unique indexes `.HasFilter(NotDeletedFilter)`. Ids exist before
  saving, so **add new children to their DbSet explicitly** or EF treats them as existing rows (FK error).
- All `DateTime`s UTC (`timestamptz`); `decimal`s `numeric(18,2)` (costs `numeric(18,4)`, rates `numeric(28,12)`).
- Use cases depend on `IApplicationDbContext`; reads use `AsNoTracking()` + projection to records. Npgsql cannot
  project `ValueTuple`s (use records). SQLite has no APPLY: load nested per-row-translated collections with separate
  flat queries (`ProductQueries.GetAsync`) or the result-selector `SelectMany`. Raw reads use ADO.NET, not `SqlQuery<T>`.
- Errors: `Result<T>` + `AppError` (`ErrorKind`, stable `code` like `category.not_found`) → `ToHttpResult()` → RFC 9457
  with `code`. Every code needs a translation in every dictionary (a test scans Application). Groups: `account.*` →
  `account.errors`; `staff.*` → `admin.errors`; `catalog.*`, `import.*`, `seo.*`, `inventory.*` → `admin.catalogErrors`,
  `admin.importErrors`, `admin.seoErrors`, `admin.inventoryErrors`. Non-error strings must not look like codes.
- Endpoints: minimal APIs under `/api/v1` with `WithName` (operationId) + summary; admin under `/api/v1/admin/...`
  with a permission. `JsonStringEnumConverter` and `JsonNumberHandling.Strict` (keeps OpenAPI types clean).
- Options: bind + `ValidateDataAnnotations` + `ValidateOnStart`, read through `IOptions` at runtime (never
  `configuration.Get<T>()` while registering). Operator-overridable lists are comma-separated strings (lists merge by index).
- Logging with `[LoggerMessage]` (CA1848). Code style: file-scoped namespaces, primary constructors, `sealed`,
  `required`/`= default!`.
- Never "fix" the old names: Data Protection app name `OnlineShop` (would invalidate cookies), `onlineshop_*`
  databases, `onlineshop` login, `os_session`, `onlineshop-integration-tests` secrets id, image and npm names.
- Time-dependent tests replace `TimeProvider` with `FakeTimeProvider`, never sleep.
- `SlowQueryInterceptor` logs commands slower than `Database:SlowQueryMilliseconds` (default 500, 0 = off) with their SQL,
  never parameter values (time until the first row: a slow read of many rows shows as a gap before the next command).
- Large-catalogue measurement: `LargeCatalogTests` runs only with `IntegrationTests:LargeCatalogProducts` (e.g. 20000;
  `IntegrationTests:LargeCatalogDatabase` keeps the database between runs; `IntegrationTests:LargeCatalogEngine` =
  OpenSearch/Elasticsearch measures through that engine). Avoid per-row correlated subqueries over
  big result sets (translated names of specs/options/brands: load them once into dictionaries).

### Domain notes

- **Translations**: default language in the item's own columns, others in owned `*_translations` (keyed owner +
  locale); queries fall back to the own column; endpoints take `?locale=` → `StoreOptions.ContentLocale()`. Admin
  texts travel as `LocalizedText` per language (`LocalizedTexts`; empty name = not translated).
- **Specs** ("Attribute" is a reserved suffix): `ProductSpec` (kind Text/Number/Boolean/Option, flags) → `SpecOption`
  → `ProductSpecValue` (one typed column per kind). Text values are language-neutral; translatable words are options.
  Templates: owned `TemplateSpec` on `Category`/`SubCategory`. `SpecAdminService`: kind fixed and no delete while used.
- **Products**: stable `PublicNumber` (max incl. deleted + 1, never reused), slug per language (`Slugs.From`).
  `ProductVariant` (≤3 option specs, ≤100 variants, SKUs unique across products and variants). `Gtin`
  (`ProductCodes.NormalizeGtin`), `Mpn`, `WeightGrams`, per-language `MetaTitle/MetaDescription/Tags`. `Brand` (Restrict).
- **Currency**: `Store:Currency` (ISO 4217, default IRR) is the base; display currencies = rate per base unit,
  rounding step, decimals, symbol (IRT = toman). `ExchangeRateSyncWorker` + `IExchangeRateSource`.
- **Media**: only through `MediaService` — images by magic bytes, re-encoded to WebP 1200/600/300 (store the 1200 URL;
  category 600, logo 300; `MediaUrls.For` / web `imageVariant()`); videos as `{key}/video.mp4` checked by `Mp4Inspector`
  (Range served). Keys are never overwritten (immutable caching). Uploads: multipart `file`, `.DisableAntiforgery()`.
  Videos > 10 MB need `proxyClientMaxBodySize`, nginx `client_max_body_size` and `RequestSizeLimitAttribute`.
- **Import/export** (`Catalog/Transfer`, CSV + XLSX by MiniExcel): export with flat projections (owned translations
  explode an Include chain); import reuses the admin services in one transaction, a savepoint per row,
  `ChangeTracker.Clear()` after a failed row, rollback on any problem or `dryRun`; only present columns change.
- **Inventory**: **never write `Product.Stock`, `ProductVariant.Stock`, `Reserved` or `StockLevel` directly.**
  `StockLedger` is the only stock writer (immutable `StockMovement` with `UnitCost`, atomic `ExecuteUpdate` that keeps
  results ≥ 0, then syncs tracked copies); `SetTotalAsync` for "stock is N"; several postings inside
  `db.InTransactionAsync`. One active default `Warehouse`. References `auto:*`, `ST-{n}` (stocktake), `PR-{n}` (purchase).
  Acting user from `ICurrentUser`. Purchases move the weighted `AverageCost` (`stock_items`); low stock = total ≤
  `MinimumStock`. Stocktake differences = counted − stock at `CountedUtc`.
- **Reservations** (`StockReservationService`): available = Stock − Reserved (storefront `InStock`). Reserve all or
  nothing ("reserved + n where stock − reserved ≥ n"); commit/release/expiry first claim the row with a conditional
  UPDATE; commit sells via `StockLedger.TakeAsync`. Checkout reserves with reference `order:{number}`.
- Orders: `CustomerId` (null for guests) FKs to `users` without navigations (orders Restrict, carts cascade); `Number`
  unique from 1001; everything is a snapshot (items with SKU/variant label/price, method name, tax rate, contact and
  address: personal data, blanked on erasure); `OrderStatus` stored as text with a generated check constraint.
- **Checkout** (`Sales/CheckoutService`, `CheckoutEndpoints`, codes `checkout.*` → web `checkout.errors`, merged with
  `account.errors` for address codes): `GET /checkout`, `POST /checkout/quote` (refused discount reported, not failed),
  `POST /checkout/orders` (rate limit `checkout`; one transaction: number, `StockReservationService.ReserveAsync`,
  `DiscountCodeService.ClaimAsync`, order; refuses a total other than `ExpectedTotal`). Arithmetic only in
  `CheckoutPricing` (discount, shipping per started kg/free threshold, tax inside or added, rounded to the base
  currency's decimals). Admin: `ShippingMethodService` + `TaxSettingsService` (`/admin/shipping`, settings.manage,
  `shipping.*` → `admin.shippingErrors`), `DiscountCodeService` (`/admin/discounts`, discounts.manage, `discount.*` →
  `admin.discountErrors`). Web: `CheckoutForm` (amounts in the base currency, `baseCurrency()`), `lib/checkout/*`.
- **Order lifecycle** (`Sales/OrderLifecycleService`, `OrderQueries`, `OrderEndpoints`, codes `order.*` → web
  `orders.errors`): allowed changes only via `OrderTransitions` (Pending → Paid → Shipped → Completed; pickup Paid →
  Completed; Canceled only before payment); each claims the order with a conditional UPDATE, writes immutable
  `OrderEvent`s (internal = staff only; a cancel reason is public, other notes internal) and tells the customer via
  `OrderNotifier` (email in the order's locale; SMS for placed/shipped, Iranian providers only with configured
  templates). Paid commits the `order:{number}` reservation (re-reserves when it ran out). Reservation calls clear the
  change tracker: add events after them. `SalesMaintenanceWorker`: expired unpaid orders → Canceled every minute,
  abandoned guest carts hourly. Guest links signed by `IOrderLinks` (Data Protection, nothing stored):
  `/{locale}/order/{n}?key=` (noindex); customers `/account/orders`; staff `/admin/orders` (orders.view / orders.manage).
- **Invoices, returns, refunds**: Paid issues an `Invoice` (gapless `Number`, seller details copied from
  `SalesSettings`) in the same transaction; the invoice is a printable page (browser "Save as PDF", decided: no PDF
  library; `InvoiceDocument`, site chrome `print:hidden`). Paid orders can be canceled before shipping (`RestockAsync`:
  ledger `Return` movements). `ReturnService`: customer requests within `SalesSettings.ReturnDays` of `CompletedUtc`
  (quantities ≤ ordered − non-rejected returns), staff approve/reject/receive (receive restocks), `RefundAsync` records
  refunds (paid orders only, total ≤ order total). Addresses are joined with `joinParts` (never `formatList`: it adds "and").
  **Credit notes** (`CreditNote`, `credit_notes`, own gapless `Number`): `CreditNoteService.IssueMissingAsync` issues
  one per refund recorded at or after its order's invoice (amount, `TaxShare` = tax/total of the invoice, seller details
  of that moment); called after `RefundAsync` saves (a clash never loses the refund) and every minute by
  `SalesMaintenanceWorker`. Never edit one; a new correction is a new refund. Views `OrderQueries.GetCreditNoteAsync`
  (`RefundView.CreditNote`), pages `…/credit-notes/[credit]` (account, guest link, admin), `CreditNoteDocument`.
- **Order currency**: an order is in the base currency or an enabled one that an enabled gateway takes
  (`CheckoutService.CurrenciesAsync`, view `currencies` with their gateways). Priced in base first (discount rules,
  thresholds), then `CheckoutService.Converted`: unit prices via `CurrencyConversion.Convert` (must equal web
  `convertAmount`) × quantity, discount and shipping converted, tax recomputed with the currency's decimals. Quote and
  order take `currency` (quote falls back to base; placing refuses `checkout.currency_invalid`); the order stores
  `Currency` + `ExchangeRate` and converted amounts. Shipping options stay in base (the web converts them). Order
  views/emails write a shop symbol (`OrderQueries.SymbolsAsync`, `currencySymbol`). Web: `lib/checkout/currency.ts`.
- **Payments** (`Application/Payments`, `PaymentEndpoints`, codes `payment.*` → web `orders.errors`): each gateway is an
  `IPaymentGateway` (key, `IsEnabled` only when configured, `Supports(currency)`, `StartAsync` → `PaymentRedirect`
  GET or POST form, `VerifyAsync` = confirm/settle/capture on the server). `PaymentService`: start (order Pending and
  in time, ≤10 attempts, extends the `order:{n}` hold and `PaymentDueUtc` by `Payments:SessionMinutes`), return
  `GET|POST /api/v1/payments/{id}/return` (exempt from `OriginCheckMiddleware`; claims Started → Verifying, verifies
  only while the order is Pending, `MarkPaidByGatewayAsync`; Unknown → Started again; paid-but-refused → internal
  "refund it" note) → redirect `/{locale}/{order path}?payment=paid|failed|canceled|pending`. `Payment` rows are
  financial (Restrict; erasure blanks `CardMask`). `TestPaymentGateway` (`test`) only with `Payments:Test:Enabled` +
  `IsLocalDevelopment`; its bank page is `/api/v1/payments/{id}/test`. Web: `PayButton`, `PaymentNotice`,
  `lib/payments/{client,server}.ts`, payments list in `OrderDetails`. Gateways live in `Infrastructure/Payments`
  (typed `HttpClient`, options `Payments:{Gateway}`, registered scoped as `IPaymentGateway`): `ZarinPalGateway` (REST v4,
  IRR/IRT whole amounts, `Status=OK` + matching `Authority` before verify, 100/101 = paid, 5xx = Unknown; sandbox by
  `Payments:ZarinPal:Sandbox`), `MellatGateway` (SOAP pay → POST form, verify 0/43 → settle 0/45, reversal when
  settling fails; `form-action` in `lib/security/headers.ts` allows its page) and `SadadGateway` (TripleDES `SignData`,
  token, verify with amount/order check). Shared `IranianBanks`: rials (IRT × 10), 15-digit `OrderId(paymentId)`, Iran time.
  `StripeGateway`: Checkout Session with `capture_method=manual` (minor units, Idempotency-Key), verify always reads the
  stored session (client_reference_id, amount, currency) then captures; `StripeWebhook` (signature check) drives
  `POST /api/v1/payments/stripe/webhook` → `PaymentService.CompleteAsync`. `PayPalGateway`: Orders v2 intent CAPTURE
  (`custom_id` = attempt, `PayPal-Request-Id`, OAuth token cached in `PayPalAccessTokens`), captures only APPROVED,
  PENDING capture = Unknown; webhook `POST /api/v1/payments/paypal/webhook` checked with PayPal's
  verify-webhook-signature (raw event inserted unchanged). Refunds: `IPaymentGateway.CanRefund`/`RefundAsync` (default:
  not supported; Stripe, PayPal, test do), `RecordRefundRequest.PaymentId` → `ReturnService` asks the gateway first
  (≤ what is left of that payment, key `ReturnService.RefundKey`) and records `Refund.PaymentId/GatewayReference`
  only when it accepted; also for paid-but-refused payments without an invoice.
- **Accounting** (`Application/Accounting/LedgerService`, `AccountingEndpoints` `/api/v1/admin/accounting/*`,
  accounting.view/manage, codes `accounting.*` → web `admin.accountingErrors`): `LedgerAccount` tree (only `IsPostable`
  takes lines, children under a header of the same `AccountType`, `IsContra` flips the side, `SystemRole` = the
  `AccountRoles` automatic entries use; `DefaultChart` seeded by `DataSeeder` in the default language). `JournalEntry`
  Draft → Posted (balanced, active postable accounts, after `AccountingSettings.LockedUntil`; gapless `Number`); posted
  entries never change, `ReverseAsync` books the opposite lines once. `PostAutomaticAsync(AutomaticEntry)` = roles,
  unique `SourceKey`, closed-period dates move to the first open day. Rules in `Ledger` (pure). Amounts in base
  currency (numeric(18,2)); lines keep `Currency/CurrencyAmount/ExchangeRate`. Web: admin group "accounting"
  (`/admin/accounting`, `/journal`, `/journal/[id]`, `/journal/new`, `/trial-balance`), `components/admin/accounting/*`,
  `lib/accounting/entry.ts`. Automatic entries: `AutomaticPostingService` (run every minute by `AccountingWorker`)
  books what has no entry yet from `AccountingSettings.AutomaticFrom` on, found by `JournalEntry.SourceType/SourceId`
  (`EntrySources`): sale per invoice (money to gateways/bank, sales and shipping net of tax, tax, discount, COGS from
  the order's Sale stock lines; foreign orders at the order's rate), refund, deposit (payment without invoice after
  `DepositDelay`), stock movements (Receipt PR- → payable, Return → COGS, others → inventory differences; never Sale/
  transfers), opening inventory once (`OpeningBooked`). Posting rules are pure (`SaleLines`, `StockLines`, `ToBase`).
  Cash and bank: `CashService` (`/admin/accounting/cash`, `cash_transactions`) books Expense/Payment/Receipt/Transfer
  (fee → payment_fees) at once via `LedgerService.PostSourceEntryAsync` (saved with the transaction; `SourceType`
  `cash`, staff entry); money accounts = `LedgerAccount.IsMoney` (cash/bank/gateways roles always). Rules pure in
  `CashRules`; voiding = reversing its entry. Web: `/admin/accounting/cash[/new?kind=]`, `CashForm`, `CashViews`,
  `lib/accounting/cash.ts`. Reports: `AccountingReportService` (posted lines only; profit and loss, balance
  sheet, account ledger, sales, tax, inventory value; months in the Persian calendar for fa, `ReportPeriods`),
  `ReportExport` + `IReportWorkbook` (MiniExcel, headers from `ReportTexts`) → `/reports/{kind}/xlsx`. Web:
  `/admin/accounting/reports[/kind]`, `ReportViews`, `lib/accounting/reports.ts`; print via `PrintButton` (AdminShell nav is `print:hidden`).
- **Web Push** (optional, off without `WebPush:PublicKey/PrivateKey`; keys from `dotnet run --project src/OnlineShop.Api
  -- generate-vapid-keys`): `PushSubscriptionService` (`push_subscriptions`, personal data, ≤20 per customer, one per
  endpoint, moves to the signed-in account), `IWebPushSender` = `WebPushSender` (RFC 8291 `aes128gcm` + RFC 8292 VAPID
  in plain .NET crypto, `WebPushCrypto`/`Vapid`; 404/410 → subscription deleted). `OrderNotifier` pushes the email's
  subject/body to signed-in customers. Codes `account.push_*`. Web: `PushNotifications` on `/account`,
  `lib/push/client.ts`, `push`/`notificationclick` in `public/sw.js` (same-origin URLs only).
- **Cart** (`Sales/CartService`, `CartEndpoints`, codes `cart.*` → web `cart.errors`): server-side for guests too
  (`CartOwner`: user id, else the HttpOnly `os_cart` token, stored only as SHA-256 `GuestTokenHash`); the first cart
  request after sign-in merges it (`MergeAsync`) and drops the cookie. Lines keyed by `ItemId` (variant id, else product
  id). Carts hold quantities only: price and available (Stock − Reserved) are read live, changed lines get a
  `CartLineProblem` and leave the subtotal. Every answer sets readable `os_cart_n` (the badge, `lib/cart/count.ts`; call
  `notifyCartChanged()` after a change). Web: `AddToCartButton` (in `VariantPicker` for variant products),
  `CartContents` (converted unit price × quantity), `getCart` (`lib/cart/server.ts`, forwards both cookies).
- **Search** (`Application/Search`): `search_documents` per product and language (normalized by `SearchText.Normalize`),
  rebuilt from `search_outbox`, which `SearchOutboxInterceptor` fills on catalog SaveChanges (never enqueue by hand;
  `ExecuteUpdate` changes are not seen). `SearchIndexWorker` processes it; tests call `IndexSearchAsync()`.
  `PostgresProductSearch` (generated weighted tsvector + GIN, trigram on title and keywords, raw SQL in the migrations;
  typos and "did you mean" go through the trigram indexes with `<%` and the session's `pg_trgm.word_similarity_threshold`:
  never a bare `word_similarity(…) > x` filter, it reads every document) and `SimpleProductSearch` (other databases and
  unit tests; `ContainingEvery` LIKE prefilter in the database, word-start check in memory); words offered back come from
  `SearchText.Words` (no punctuation). `ProductTextSearch`: code lookup → `ExactNumber`, synonyms,
  `KeyboardLayouts` (on the raw text), "did you mean"; `SearchTermLog`; `SearchSuggestionService`.
- **Optional features** (`Application/Features`): a `Feature` value (key = camelCase name). **Ask only
  `IStoreFeatures.IsOn(Feature.X)`** = the operator's configuration, or a showcase (local development, demo catalogue).
  `/store.features` lists what is on → web `featureOn(store, key)` (`lib/store/features.ts`). Off = the endpoints answer 404.
- **Image search** (`ImageSearch:Enabled` **and** the model file `ImageSearch:ModelPath`): CLIP ViT-B/32 image encoder (ONNX,
  8-bit) run by `ClipImageEmbedder` (`Microsoft.ML.OnnxRuntime`) behind `IImageEmbedder`; `ModelId` = start of the file's
  SHA-256 (a new file remakes every vector); `IsAvailable` only looks whether the file is there (every `/store` asks). The
  shop never downloads it (`deploy/models/README.md`). Vectors in `product_image_vectors`, made by `ImageVectorService` from
  `ImageVectorWorker` (every minute, no outbox). `POST /catalog/image-search` (multipart `file`): vectors compared in memory on
  every database (`ImageVectorIndex`), best image per product; the photo is never stored or logged; codes `image_search.*` →
  web `header.imageErrors`. Web: `ImageSearch` in `SearchSuggest`, `lib/search/photo.ts` shrinks the photo in the browser.
  Real-model test only with `IMAGESEARCH_TEST_MODEL`; other tests use `FakeImageEmbedder`.
- **AI assistant** (`Application/Assistant`, `AssistantEndpoints`, codes `assistant.*` → web `assistant.errors`; on with
  `Assistant:Provider=Ollama`): an open model on the shop's own server, **no outside AI service**. `IAssistantAgent` =
  `OllamaAssistantAgent` (Microsoft Agent Framework + OllamaSharp) or `ScriptedAssistantAgent` (tests, showcases without a
  model; the tools it asks are real). **The model reaches the shop only through `AssistantToolbox`/`AssistantDesk` (one
  question's tools), which only read**; the customer's id comes from the session, never through the model; never add a writing
  tool. `AssistantAnswer` streams whole sentences without HTML, links or amounts no tool gave (`AssistantMoney`); product cards
  under an answer are read live. **Only `AssistantService` writes** `assistant_conversations`/`assistant_messages` (personal data:
  export + erasure, deleted after 30 days by `AssistantMaintenanceWorker`); `assistant_days` = figures without names. Owner =
  session, else the HttpOnly `os_assistant` (SHA-256 stored), claimed at sign-in. `POST /assistant/messages` streams server-sent
  events. A change of `AssistantInstructions` or a tool needs `AssistantQualityTests` against a real model
  (`INTEGRATIONTESTS__ASSISTANTURL`; never in CI). Web: `components/assistant/*`, `lib/assistant/assistant.ts`,
  `/admin/assistant` (customers.view; texts settings.manage). Compose profiles `assistant`, `assistant-gpu`.
- **External engine** (`Search:Provider` OpenSearch/Elasticsearch, `Search:Engine`): one REST client
  (`HttpSearchEngine`, bodies in `SearchEngineRequests`), alias `{prefix}-{locale}` → index `{alias}-{17-digit stamp}`.
  `IProductSearch` is then `EngineProductSearch` (engine while `SearchEngineHealth.CanServe`, else the
  `IDatabaseProductSearch`). `SearchIndexService` queues rebuilt products in `search_engine_outbox` (Guid.Empty = full
  rebuild into new indexes + alias switch); `SearchEngineSyncService` sends them; the worker sets ready/behind/down.
  Documents carry `ListingFacts` (category/sub/group/brand ids, price, discount, available, created, number, rating,
  options, yes, specs, nested spec numbers); `SearchEngineRequests.MappingVersion` is in the mapping's `_meta`: **bump
  it when fields change** (an older index is rebuilt). Writes past the change tracker that change listing facts (stock
  ledger, reservations, sale expiry, ratings) call `SearchEngineRefresh` (engine outbox; nothing without an engine).
  Engine integration tests run only with `IntegrationTests:OpenSearchUrl`/`ElasticsearchUrl` (CI service containers).
- **Browse** (`IProductBrowse`, `GET /catalog/browse`): `ProductBrowseService` resolves the address to `ListingFilter`s
  (ids; unknown brands/options match nothing, a spec filter the scope lacks is dropped and counted again) and gets
  `ListingCounts` (total, page ids, presence, disjunctive facet counts) from `IListingEngine` = `EngineListing` (engine
  aggregations while it can serve, pages within 10,000; post_filter + one `f{i}` aggregation per selected filter) or
  else `MemoryListing` (small rows in memory, each filter tested once per row, `FilterMisses`; ~0.2 s for 20,000).
  **Both must answer identically** (`EngineListingScenario` compares them on both engines); labels and cards always come
  from the database. A text search narrows the scope first (relevance: every match back, ordered by score here).
  `BrowseQueryParser` keys `c s b q brand group min max stock sale o.{spec} n.{spec}=min-max y.{spec} sort page`.
- **Compare** (`Catalog/Compare`): `ProductComparisonService` (≤4 numbers, `IsComparable` specs by group, variant
  options as texts, `CompareValue.None` for missing, `Best` from `ProductSpec.Better` Higher/Lower on numbers) and
  `CompareListService` (`compare_items`, personal data). `GET /api/v1/account/compare` answers guests 200
  `signedIn:false` (the browser asks; no 401 noise). Web: `lib/compare/{list,store,format}.ts` (guest list in
  localStorage `os_compare`, merged into the account after sign-in), `CompareButton` (link without JS), `CompareBar`
  (layout), page `/{locale}/compare?ids=&diff=1` (noindex, uncached prices).
- **Reviews** (`Catalog/Reviews/ReviewService`, `reviews.moderate`): one per customer and product (unique filtered
  index; rewriting → Pending), confirmed email/phone only, no links (`HasLink`), ≤5 an hour + `reviews` rate-limit
  policy; only Approved shows and counts. **Never write `Product.RatingAverage/RatingCount` directly**:
  `ReviewService.UpdateRatingAsync(db, productId)` after every change (also on account erasure). Codes `review.*` →
  web `reviews.errors`. Web: `ProductReviews` (SSR, `?reviews=N`), `ReviewComposer` (asks the API only when opened),
  JSON-LD `aggregateRating` + `review` from the visible ones, `/admin/reviews`; cache tag `reviews` (refreshable).
- **Wishlist** (`Customers/WishlistService`, `wishlist_items`, personal data): `WishlistButton` on the product page
  (`GET /account/wishlist/ids` answers guests 200 `signedIn:false`), page `/{locale}/account/wishlist`.
- **Sitemaps**: `/sitemap.xml` is an index route (`app/sitemap.xml/route.ts`) of `/sitemaps/sitemap/{id}.xml`
  (`app/sitemaps/sitemap.ts`, `generateSitemaps`; `/sitemaps/` is unlocalized in `routing.ts`), data from
  `SitemapService` (translated languages only, product images/videos). Add a new kind of public page there. Products
  are paged (`ProductsPerPage` = 20,000 addresses / languages; ids `products`, `products-2` … `products-50`; the index
  asks `GET /catalog/sitemap` how many, and which kinds are `empty`: those stay out of the index).
- **Landing pages** (`LandingPage`, `LandingPageService`, content.manage): `/{locale}/l/{slug}` lists a fixed browse
  query (`LandingQuery.Normalize` turns a pasted listing address into it; prices in base currency) and is indexed.
- **Special offers**: `Product.SaleEndsUtc` (only with `CompareAtPrice`); `SaleExpiryService`/`SaleExpiryWorker`
  restore the old price after the end. Web fetchers holding offer times cache with `cacheForOffers`/`saleAwareLife`
  so no page shows an ended offer; `Countdown` renders only a label on the server (the clock is browser time).
- **Blog & content pages** (`Domain/Content/ContentPage`, `ContentService`, content.manage, codes `content.*` →
  `admin.contentErrors`): posts at `/{locale}/blog/{slug}`, pages at `/{locale}/{slug}` (`app/[locale]/[page]`); a
  new top-level route must be added to `ContentService.ReservedSlugs`. Bodies use the safe marks of
  `lib/content/markdown.tsx` (never HTML). Cache tag `content` (refreshable); footer pages via `getFooterPages`.
- **Legal pages and trust** (10d): a content page may have a `LegalPage` role (Terms, Privacy, Imprint, Returns; one page
  per role, `content.legal_taken`); `FooterAsync` always lists them first with `legal`, the footer shows them in its bottom
  row (`lib/content/legal.ts`, `legalHref`), checkout links terms/privacy. Cookie banner: store setting `CookieConsent`
  → `/store.cookieConsent`; choice in readable `os_consent` (`all`/`necessary`), `components/consent/CookieBanner`;
  **optional tags (10e) run only when `optionalAllowed(required, choice)`** (`lib/consent/consent.ts`, event
  `os-consent-change`). Trust seals: `trust_badges` via `TrustBadgeService` (`/admin/settings/badges`), https on the
  issuers' hosts only (`TrustBadgeRules.Hosts` = web `trustBadgeHosts`, also the only external hosts in CSP `img-src`).
- **Analytics** (10e): own counter without cookies: `StoreAnalytics` posts each page to `/analytics/views` →
  `PageViewService` → `visit_counts` (shop day, page/referrer, views, visits; no personal data; upsert via
  `IVisitCounter` INSERT … ON CONFLICT, valid in PostgreSQL and SQLite); report `AnalyticsReportService`
  (`/admin/analytics`, reports.view). Marketing tags (`MarketingTags`: GTM, GA4 without GTM, Meta Pixel, Matomo;
  `/admin/settings/tags`, `/store.tags`) load in the browser only when `optionalAllowed` (Consent Mode v2 default
  denied where consent is required, `lib/analytics/loader.ts`); the proxy adds only their hosts to the CSP
  (`tagSources`); never in `/admin` (`tagsAllowedOn`: no tag hosts in its CSP, full reload when entering it). Shop events: `trackEvent` (`lib/analytics/events.ts`, GA4 e-commerce in `dataLayer`, forwarded to
  gtag/fbq/_paq); fire new ones there, never call a vendor directly.
- **Campaigns and 404s** (10f): the landing page's utm_*/gclid/fbclid and referring host go to localStorage `os_source`
  (first + last non-direct touch, 90 days) only when `optionalAllowed` (`lib/analytics/attribution.ts`); checkout sends
  `attribution`, `Attribution` cleans and classifies it (`TrafficChannel`, never refuses an order) into `orders.first_*`/
  `last_*` (Unknown = nothing kept). `NotFoundBeacon` on `[locale]/not-found.tsx` → `/analytics/not-found` →
  `NotFoundLog` (`not_found_hits`, paths stored like redirects, cap 5000, pruned after 90 days by
  `SalesMaintenanceWorker`). Reports `MarketingReportService` (channels, search terms from `search_term_stats`) and the
  404 list: tabs under `/admin/analytics` (`AnalyticsTabs`); the SEO page pre-fills a redirect from `?from=`.
- **Product feeds** (10g, `Application/Feeds`): each feed is an `IProductFeed` (key, `FeedMarket`, `FeedKind` File/Api);
  `ProductFeedService` answers 404 when off (`IStoreSettings.FeedOn`, `store_settings.disabled_feeds`), unknown or the
  wrong kind. Items from `IFeedCatalog` (published in the locale, one item per variant: id = SKU, group = product id,
  link `?sku=` which `VariantPicker` opens after hydration; price/available = Stock − Reserved converted with
  `CurrencyConversion.Convert`; cached 5 min in `FeedItemCache`; ≤ 50,000 products; translate names once, never per row). Google/Meta: `GET /api/v1/feeds/{key}/{locale}/
  {currency}.xml` (`ShoppingFeedXml`, IRT written as IRR × 10). Torob API v3: `POST /api/v1/feeds/torob`, only with a
  valid `X-Torob-Token` (Ed25519 JWT, aud = shop host; `ITorobTokens` = `TorobTokens` in Infrastructure, BouncyCastle,
  key `Feeds:Torob:PublicKey`). Emalls: `POST /api/v1/feeds/emalls` like its WordPress plugin (token only required to
  be present, never checked with Emalls). Iranian feeds need IRT or IRR (`FeedMarkets.Toman`). Admin `/admin/feeds`
  (`FeedAdminService`, settings.manage). robots.txt allows `/api/v1/media/` and `/api/v1/feeds/` (`crawlableApiPaths`).
- **Customer messages** (10h, `Application/Messaging`, codes `newsletter.*`/`contact.*` → web `messages.errors`): signed
  links via `ISignedTokens` (Data Protection, purpose per use, optional expiry; purposes must not look like codes).
  Newsletter double opt-in (`NewsletterService`, `newsletter_subscribers`; same answer for new/known addresses; the shop
  never mails it: `/admin/newsletter` exports confirmed addresses as CSV with unsubscribe links). Wishlist alerts
  (`WishlistAlertService` + `WishlistAlertWorker`: `WishlistItem.SeenPrice/SeenInStock`, sell-outs noted every run,
  ≤1 email per 20 h, `List-Unsubscribe` one-click). Contact form `/{locale}/contact` (`ContactService`, honeypot
  `website`, inbox `/admin/messages`, customers.view / customers.manage; no auto-receipt). Order messages are public
  `OrderEvent`s `CustomerMessage`/`StaffMessage` (`OrderMessageService`), shown by `OrderDetails` `conversation`, never in
  the history. Confirm/unsubscribe pages act only on a button press (mail scanners open links). Web: `components/messages/*`,
  `lib/messages/messages.ts`, `PreferenceSwitch` on `/account` and the wishlist.
- Redirects (`RedirectService`): decoded paths, no trailing slash, never `/`, `/api`, `/_next`, one hop, no loops.
  **A service that changes a public slug calls `SlugRedirectService.TrackAsync(before, after)` before saving**
  (addresses per locale from `PublicAddresses`, untranslated locales use the default slug; done for categories/subs,
  brands, published landing pages, public posts/pages): 301 per changed address, chains stay one hop, a live address
  drops its redirect.
- **Shop alerts** (`Sales/ShopAlerts`): emails `StoreSettings.ContactEmail` (default locale, Reply-To the customer) on
  Placed, Paid (gateway), ReturnRequested and system "needs attention" notes, while `IStoreSettings.Values.OrderAlerts`.
  A new event the owner must act on goes through `ShopAlerts.SendAsync`.
- **Customers admin** (`Customers/CustomerAdminService`, `ICustomerDirectory` = `CustomerDirectory` over Identity,
  `/api/v1/admin/customers`, customers.view / customers.manage, codes `customer.*` → `admin.customerErrors`): accounts
  without a staff role and not erased; suspension through `IStaffIdentity.SetSuspendedAsync`. Web `/admin/customers[/id]`.

## Accounts and authorization

- Accounts by **email or phone** (each unique; filtered unique indexes); `UserName` is random. Phones E.164 via
  `IPhoneNumberNormalizer` (`Store:PhoneRegion`). Phone sign-in = sign-up (verified, password-less); password sign-up
  is email only. Only salted code hashes are stored. **Sign-up never reveals a taken email**: `/register` always answers
  202 (new address → confirmation link; taken → `EmailTemplate.AccountExists` with a reset link to the owner), and an
  email password sign-in needs `EmailConfirmed` (`SignInStatus.EmailNotConfirmed` → same `invalid_credentials` + the
  link again). A password reset confirms the email. Integration tests sign up with `factory.SignUpAsync(client, …)`.
- Session cookie `os_session` (HttpOnly, Lax, Secure unless `Auth:SecureCookies=false`) from the API through the web
  proxy. The API answers 401/403, never redirects. CSRF: `OriginCheckMiddleware` (Origin must equal `Store:PublicUrl`).
  `PublicOriginMiddleware` makes the API see the public scheme/host (integration tests use an `http://` public URL).
- Endpoints require **permissions** (`Permissions.Policy(...)`), mapped from roles in `RolePermissions` (Admin = all).
  `orders.fulfil` (Warehouse, Manager) = ship, complete, receive returns; money, cancel and approvals stay orders.manage.
- Global rate limit per client address (`RateLimitPartitions.GlobalKey`): a private address without `X-Forwarded-For`/
  `X-Original-For` (the web server rendering) is not limited. The `auth` policy counts a signed-in user by account,
  others by address (`AuthKey`; `UseRateLimiter` after `UseAuthentication`). Compose: `RATE_LIMIT_PER_MINUTE` (300),
  `RATE_LIMIT_AUTH_PER_MINUTE` (20).
  User id only via `User.GetUserId()`.
- Validation: FluentValidation + `.Validate<T>()` → 400 `errors: { field: [codes] }`. A missing body field arrives as null:
  every `Must` is null-safe (`ValidatorRobustnessTests` runs each validator on an all-null request). Unbindable
  requests answer 400 in every environment (`ThrowOnBadRequest = false`, `BadRequestExceptionHandler`). No account enumeration
  (same answer for wrong identifier/password; forgot-password always 202). `auth` rate-limit policy; 429 via
  `ErrorKind.TooManyRequests`.
- Security events (11f): failed sign-ins, lockouts, failed second steps, recovery-code sign-ins and burned SMS codes are
  logged at Warning by `SecurityEvents` (`Application/Accounts`, event ids 4001–4006, user id only, never the email/phone).
  **A new sign-in path logs its failures through `SecurityEvents`** (Identity logs them only at Debug).
- Email `IEmailSender` (`Smtp`, or `Pickup` .eml in dev); links always `Store:PublicUrl/{locale}/…`. SMS `ISmsSender`
  (Kavenegar, SmsIr, Twilio, Pickup, None default), gated by `ISmsCapability.IsEnabled`; keep `HttpClient` logging at
  Warning (Kavenegar's key is in the URL).
- External logins: auto-link only when the provider verified the email (only Google's `email_verified`); the last
  sign-in method cannot be unlinked; providers without credentials are never offered. Callback
  `/api/v1/account/external/{provider}/oauth-callback`.
- 2FA (TOTP + 10 recovery codes + remember-device): every sign-in path honours it (`SignInWithSecondStepAsync`); 403
  `account.two_factor_required`, then `/2fa/verify` or `/recovery`. `Security:RequireStaffTwoFactor` requires `amr=mfa`.
  QR is generated in the browser. `SignInClaims.PreserveOnRefresh` keeps `auth_time`/`amr`/provider across the
  security-stamp refresh; use `SignInClaims.AuthTime(user)` for "signed in recently".
- **Store settings** (`store_settings`, `StoreSettingsService`, `/admin/settings`, settings.manage, codes `settings.*` →
  `admin.settingsErrors`): the configuration is the ceiling; the admin can only turn off what it offers (email/phone
  sign-up, guest checkout, each external login, each gateway, SMS) and set name, contact, IANA time zone. Read the
  effective values from the singleton `IStoreSettings` (`Name`, `EmailSignUp`, `GuestCheckout`, `GatewayOn`, …), never
  `StoreOptions.Name`/`GuestCheckout` or `AuthOptions.*SignUp` directly; offer gateways via `PaymentService.Offered`
  (a gateway turned off still verifies/refunds). Shop days via `StoreTime` (`Today`, `DateOf`, `StartUtc`), never
  `DateOnly.FromDateTime(utc)`. Loaded after seeding, refreshed by `StoreSettingsWorker` and on save. `/store` adds
  `contact` + `timeZone` (footer contact links) and `verification` (Search Console / Bing codes, `SiteVerificationRules`:
  a pasted meta tag is reduced to its code; the layout writes `google-site-verification` and `msvalidate.01`).
- **Audit log** (`audit_entries`): `AuditLogInterceptor` (registered after `AuditableEntityInterceptor`) records every
  Added/Modified/soft-deleted row (owned translations under their owner) when `IAuditActor.StaffUserId` is set =
  signed-in request under `/api/v1/admin` (`HttpAuditActor`). Values of personal types (its `Personal` list) and
  secret-like properties are stored as "•••"; a new entity type with personal data must be added there. Read via
  `AuditLogService` (`GET /admin/audit`, staff.manage); web `/admin/audit`, `ChangeLog`, `lib/admin/audit.ts`.
- Account deletion **erases**: personal rows hard-deleted (`ExecuteDeleteAsync`), the `users` row stays without data
  (`ErasedUtc`). **Any new table with personal data must be cleared in `PersonalDataService.DeleteAsync` and exported
  in `ExportAsync`.**
- Staff (`StaffService`): invitations need a matching **verified** email/phone; never act on yourself; always one
  active Admin; audit every change; suspension renews the stamp and locks out.
- Redirects back into the storefront: `ReturnPaths.Sanitize` (API) / `safeReturnPath()` (web).

## Frontend conventions (Next.js 16 — read node_modules/next/dist/docs before using unfamiliar APIs)

- Cache Components + Partial Prefetching. Fetchers: `"use cache"` + `cacheTag` + `cacheLife`; invalidate with
  `revalidateTag(tag, "max")` via `POST /api/revalidate`; admin saves call `refreshStorefront(locale, tags)`.
- Store/runtime data only inside `<Suspense>` after `await connection()` (`loadStore()`), so the build needs no API.
  Dynamic route params (`[number]`) are read inside Suspense too. A page without per-request content renders
  `<Suspense><RequestTimeMarker /></Suspense>` (else "uncached data in generateMetadata()").
- `src/proxy.ts` (was middleware): API forwarding, redirects table, locale redirects, product slug 301s, security
  headers, noindex, sign-in redirects for `/account/*` and `/admin`. Static CSP (`'unsafe-inline'` scripts, rest `'self'`).
- Server-only modules import `"server-only"`; server components call the API with `apiGet`; browser code only posts
  JSON to `/api/v1/*` (`postJson`) or fetches public endpoints such as suggestions.
- UI strings in `src/lib/i18n/dictionaries/<locale>.json`, same keys as `fa.json` (tested). Fill placeholders with
  `fillText(template, values, locale)` (`lib/i18n/fill.ts`: numbers in the locale's digits), never
  `.replace("{n}", String(n))`; amounts always through `formatMoney`.
- Design system: CSS tokens in `globals.css` (light, `[data-theme=dark]`, no-JS fallback); token classes
  (`bg-surface`, `text-muted`, `bg-accent`, `bg-inverse`, `tint-0…7`) and `src/components/ui/` (`Button`, `Card`,
  `Badge`, `Skeleton`, `Icon` = our own inline SVGs). No raw palette colours, icon fonts or CDNs.
- Admin: sections listed once in `src/lib/admin/sections.ts` (texts in every dictionary); pages under
  `app/[locale]/admin/` in `AdminShell`, calling `requirePermission()`/`requireStaff()` inside Suspense.
  Dashboard on `/admin`: `DashboardService` (`GET /admin/dashboard`, each part null without its permission; sales =
  invoiced totals in base currency, shop days), `components/admin/Dashboard.tsx` (server SVG chart), `lib/admin/dashboard.ts`.
- Product URLs `/{locale}/p/{number}/{slug}`; canonical + hreflang only for translated languages (`productAlternates`),
  JSON-LD from the same response as the visible price. Listings `/c/{cat}[/{sub}]`, `/b/{brand}`, `/search`
  (`lib/catalog/browse.ts`, `listing-page.ts`): facet links `rel=nofollow`, ranges as GET forms, filtered/sorted →
  `noindex,follow`, canonical = plain list (page ≥ 2 keeps `?page`). Streamed pages cannot change HTTP status.
- **Real 404s** (11d): `proxy.ts` decides before the page streams (`lib/seo/missing.ts`): `pathCheck` sorts the path (app
  routes `appRoutes`, lookups `c b l blog` + one-segment content pages through `GET /catalog/path-status` =
  `PublicPathService`, products through the slug lookup); unknown → rewrite to `/{locale}/missing` (`notFound()` before
  streaming = HTTP 404 + noindex). **A new folder under `app/[locale]` must be added to `appRoutes` or `lookupRoutes`**
  (a test compares them) and its top-level slug to `ContentService.ReservedSlugs`; a new kind of looked-up address goes
  into `PublicPathService`. A c/b/l listing's `?page=` ≥ 2 goes along (`listingPage`): the API runs the plain listing and
  answers missing past its last page (filters only narrow). API unknown/down → the page renders (never a false 404).
  Lookups send the visitor's `X-Forwarded-For` (`lookupHeaders`) so the API rate limit counts the visitor. Next 16 serves
  `notFound()` as an empty shell the browser fills (`[locale]/not-found.tsx`, locale via `next/root-params`).
- Money: `formatMoney`; display currency via `loadDisplayCurrency(locale)` (cookie `os_currency`) and
  `convertAmount`/`displayMoney` — never store or send converted prices (convert typed prices back to base).
- Theme: `<head>` script sets `data-theme` before paint; never read the theme on the server. Fonts via
  `next/font/local` from npm packages (Vazirmatn first, Inter, Noto Sans Armenian). Formatting with `Intl`
  (`formatDate`, `formatList`; Persian calendar/digits for fa).
- Home page follows the design canvas "طراحی صفحه اول فروشگاه"; rails show API products only (never hard-coded).
- Tests: Vitest (`environment: node`; `// @vitest-environment jsdom` for components) + Testing Library.
- Performance (11a, Lighthouse mobile ≥ 90): CSS is inlined (`experimental.inlineCss`); the layout keeps page content
  at least a screen tall (`min-h-[calc(100svh-6rem)]`) so the streamed footer never shifts in view; `scrollbar-gutter:
  stable`; only the LCP image gets `priority`; Vazirmatn is the Non-Latin build. "Current" states use `bg-primary/10`
  with `text-foreground` + `ring-primary`, never `text-primary` on a primary tint (contrast 4.4 < 4.5 with any brand
  colour). An accessible name must contain the visible text. CI job `lighthouse` (`apps/web/lighthouserc.json`) skips
  `is-crawlable` (non-production noindex) and `meta-description` (Next streams dynamic metadata into the body for
  browsers and Googlebot; html-limited bots get it in `<head>`).
- **SEO audit** (11d): rules in `lib/seo/audit/checks.ts` (pure, unit-tested); `site-audit.test.ts` crawls a running shop
  only with `SEO_AUDIT_URL` (every sitemap page, noindex pages, unknown addresses → 404, JSON-LD vs API price in the
  locale's display currency, Google/Meta feeds), errors fail, warnings are printed. Needs the web with `SITE_URL` = that
  address + `SEO_ALLOW_INDEXING=true` and the API with `RateLimiting__PermitPerWindow` raised (one client address):
  `SEO_AUDIT_URL=http://localhost:3000 npx vitest run src/lib/seo/audit/site-audit.test.ts --silent=false` against a
  production build. Runs in the CI `lighthouse` job. Home JSON-LD: `OnlineStore` + `WebSite`/`SearchAction`
  (`lib/seo/site.ts`); product: `Product`/`ProductGroup` + `BreadcrumbList` (`productCrumbs`, also the visible trail).
  Meta feed: an item without brand/GTIN/MPN gets the shop name as brand (`ShoppingDialect.BrandRequired`).
  Offers carry `shippingDetails` + `hasMerchantReturnPolicy` from `GET /catalog/offer-terms` (`OfferTermsService`: active
  non-pickup methods for the shop's shipping countries, `SalesSettings.ReturnDays`; web `lib/seo/offer-terms.ts`, cost per
  item = `CheckoutPricing.ShippingCost` rule, converted like the price; cache tag `store`, cleared by the shipping page).
  `/admin/seo` lists long product titles (`TitleReportService`, > 60 characters with the shop name, indexed languages).
- **Accessibility** (11e, WCAG 2.2 AA): `lib/a11y/site-a11y.test.ts` runs axe (`@axe-core/playwright`, `playwright-core` with
  the installed Chrome, `A11Y_BROWSER`) on every kind of storefront page, the account pages and every admin section
  (signed in as the demo admin) in light, dark and a phone view, plus opened states (header menus, search suggestions,
  cart/checkout with an item) and keyboard checks (skip link first, visible focus, no trap); only with `A11Y_AUDIT_URL`
  (`A11Y_DETAILS=1` lists every element), in the CI `lighthouse` job. Pages lists in `lib/a11y/audit.ts` (admin = every
  `adminSections` entry). Rules: `SkipLink` → layout `#main`; a wide table goes in `TableScroll` (named focusable
  region); `<dl>` holds only dt/dd groups (a note is another `<dd>`); a link that repeats the one beside it (card image)
  is `tabIndex={-1} aria-hidden`; targets ≥ 24px; heading levels never skip (`sr-only` headings where needed); tabs
  follow the WAI-ARIA pattern (one Tab stop, arrows in reading order: `LoginTabs`). `.tint` text contrast is tested
  from `globals.css` (`lib/a11y/contrast.ts`).
- **Security scan** (11f): OWASP ZAP baseline (`.github/zap/baseline.yaml`, Automation Framework; image
  `ghcr.io/zaproxy/zaproxy:2.17.1` in the CI `lighthouse` job): spider + passive scan, any alert of Low risk or above fails
  unless its `alertFilter` entry (placed before the spider) gives the reason. Forms handled by browser code say
  `method="post"` (never typed values in the address; `lib/security/forms.test.ts`); `/_next/*` skips the proxy, so
  `next.config.ts` adds `nosniff` there. Decisions and the OWASP checklist: [docs/SECURITY.md](docs/SECURITY.md).

## Deployment scripts (12c)

- `deploy/backup/*.sh` run in the compose `backup` service (`postgres:18-alpine`, so **POSIX sh + busybox**: no bash-isms,
  `date -d @epoch`, archives through stdin/stdout because GNU tar on Windows reads `C:` as a host, psql values through
  `sql_value` which drops CR). `backup.sh` writes a hidden `.{name}.partial`, verifies it (`verify.sh` = restore drill into
  `<db>_verify`), then renames it; names `YYYYMMDD-HHMMSS-label` sort as time. `restore.sh --replace` only.
- `deploy/update.sh` / `deploy/restore.sh` (bash, `lib.sh`) drive `docker compose`; every failing step after the backup
  calls `failed` (never `func || exit`: that turns `set -e` off inside the function). Help = the opening comment.
- Tests (`tests/OnlineShop.IntegrationTests/Deploy`) run only with `IntegrationTests:DeployScripts=true`:
  `BackupScriptTests` (real migrated database; needs pg_dump 18 on the PATH) and `UpdateScriptTests` (a stand-in
  `docker` that logs its arguments). On Windows set `IntegrationTests:Bash` to Git's `usr/bin/bash.exe` (System32's
  `bash.exe` is WSL) and put `C:\Program Files\PostgreSQL\18\bin` first on the PATH. CI job `deploy-scripts`:
  ShellCheck (`-x -S warning`; `# shellcheck source=` hints), `compose config`, and the scripts in the real image.

## Guides (12d)

- `docs/user-guide`, `docs/admin-guide` (+ `legal.*`), `docs/sysadmin-guide` (+ `email.*`), each `en.md` + `fa.md` (Persian
  wrapped in `<div dir="rtl">`). **A change users, staff or operators notice updates both languages** (a new `.env` value:
  `.env.example`, the sysadmin table; a new admin section: the admin guide). Name buttons and pages as the dictionaries
  do (Persian UI says «رمز عبور», «آدرس»). Relative links and `#anchors` must resolve.

## Releases (12e)

- Version in `Directory.Build.props` (`<Version>`) and `apps/web/package.json` (`npm version X --no-git-tag-version`), equal
  to the tag `vX` (CI refuses otherwise). Tags publish `ghcr.io/<owner>/onlineshop-{api,web}` as `X`, `major.minor` and
  `latest`; `main` pushes publish `main`. Every release gets a `CHANGELOG.md` section with upgrade notes. Steps:
  [docs/RELEASING.md](docs/RELEASING.md). The user tags and pushes releases; never move a published tag.
- CI job `compose` runs the real stack (local registry, `docker compose up`, sign-in, backup, `update.sh`, `restore.sh`).
  A change to the compose file, `.env` handling or the deploy scripts must keep it green.

## Commits

Messages start with a Solar Hijri date, e.g. `1405-08-17 Fix soft delete and audit fields`.

## graphify

The knowledge graph lives in graphify-out/.
- When graphify-out/graph.json exists, run `graphify query "<question>"` before the first grep/search/source read for a
  codebase question (and put this rule in every code-exploring subagent prompt); then read only located lines. Use
  `graphify path "<A>" "<B>"` and `graphify explain "<concept>"`. Use graphify-out/wiki/index.md for broad navigation
  if it exists; GRAPH_REPORT.md only for broad architecture review.
- After modifying code, run `graphify update .` (AST-only, free).
- A large graph.json diff in a PR is expected; do not flag it.
