# OnlineShop: shop admin guide

[فارسی](fa.md) · [Legal guide for the seller](legal.en.md) · [Customer guide](../user-guide/en.md) ·
[System administrator's guide](../sysadmin-guide/en.md)

This guide is for the people who run the shop day to day: products, orders, stock, accounts and settings. Installing
the server and its configuration file is in the [system administrator's guide](../sysadmin-guide/en.md).

## 1. Getting started

1. Sign in with the first admin account (the system administrator gives you the email and password):
   `https://<shop>/<language>/account/login`.
2. On your **Account** page: change the password and turn on **two-step sign-in** with an authenticator app. Store
   the recovery codes somewhere safe.
3. Open the **admin panel**: the link in the shop's header, or `https://<shop>/<language>/admin`. Its menu shows
   only the sections you may open.
4. A first setup, in this order: Store settings → Look → Currencies → Shipping and tax → Categories, Specs, Brands →
   Products → legal pages (Blog & pages) → a test order.

The panel works in every language the shop has; the language you choose also decides which translation of a text
you see first.

### Roles

| Role | May |
|---|---|
| Administrator | everything, including staff and store settings |
| Shop manager | products and catalogue, orders and customers, reviews, discounts, content, stock (view), statistics |
| Warehouse | stock, warehouses, purchases, stocktakes; view orders, mark them shipped or delivered, take returned parcels back |
| Accountant | accounting and reports; view orders and stock |

A one-person shop simply uses the Administrator. Roles cannot be edited; a person may have several.

## 2. Team

**Staff** (Administrator only): invite a colleague by email or mobile number and choose the role. The person signs in
(or signs up) with exactly that email or number, confirms it, and accepts the invitation on their Account page. You
can withdraw an invitation, change roles, or suspend a colleague (signed out at once). There is always at least one
active Administrator, and nobody can change their own role.

**Change log:** every change made in the panel: who, when, and each value before and after. Personal data and secrets
show only that they changed.

## 3. Shop settings

### Store settings

- **Shop and contact:** the name, contact email, phone and address shown in the footer, emails and SMS.
- **Order alerts:** the contact email gets an email for every new order, online payment, return request and payment
  that needs a person (on by default).
- **Time zone:** decides the shop's days (dashboard chart, report periods, accounting dates).
- **Sign-in and checkout:** switch off email or mobile sign-up, buying without an account, an external sign-in.
- **Payment gateways, SMS:** switch off a configured gateway or SMS. A gateway that was switched off still confirms and
  refunds the payments already started with it.
- **Cookies:** show the consent banner (required in the EU before statistics and marketing tags).
- **Trust seals:** e.g. eNamad and Samandehi: the check page and the seal image, both on the issuer's site.
- **Analytics and marketing tags:** Google Tag Manager, Google Analytics 4, Meta Pixel, Matomo ids. They load only after
  the visitor agrees (when the banner is on) and never in the admin panel.
- **Site verification:** the Google Search Console and Bing codes (a pasted meta tag is reduced to its code).

Turning a switch on is only possible when the server configuration provides that feature; keys and passwords are set
by the system administrator, never here.

### Look

Logo, banner, main colour, corners, font and the home page layout (Classic, Catalog or Showcase). Changes appear in the
shop at once.

### Currencies

Prices are stored in the **base currency** (set at installation). Other currencies are only for showing and paying:

- **Rate** for one unit of the base currency, **Round to** (e.g. 1000 rials or 0.05 euro), **Decimals** and an optional
  symbol (e.g. "Toman").
- **Update the rate automatically** (only when the server has a rate source) or enter it by hand. A currency without a
  rate is not shown.
- **Customers can choose it** and the **default currency of each language**.

A customer pays in the base currency or in a chosen currency that an active gateway accepts. The order keeps its
currency and the rate of that moment.

### Shipping and tax

- **Shipping methods:** cost, an extra per started kilogram (products need a weight), free from an order amount,
  delivery days, the countries it serves, and "Pickup at the shop" (no address). Without an active method customers
  cannot order.
- **Tax:** one rate for the whole shop; prices either include it or it is added. Shipping is taxed at the same rate.
- **Invoices and returns:** the seller's legal name, tax number and address printed on invoices, a line under every
  invoice, and the **return period** in days after delivery (0 = no returns; at least 14 in the EU).

Orders already placed keep the costs and rate they were placed with.

### Discount codes

A percentage or amount off the items, or free shipping; optionally a maximum discount, a minimum order, dates, a total
number of uses and "once per customer". Customers type the code at checkout, in any case.

## 4. Catalogue

### Categories, specs and brands

- **Categories** have three levels: category → sub-category → product group. A product belongs to one group. Each has
  a name and an address word (slug) per language. Only empty items can be deleted.
- **Specs** (such as "Screen size" or "Colour") have a kind: text, number (with a unit), yes/no or a choice list. Mark
  those customers may filter by and compare. A category's **spec template** lists the specs its products usually have.
  The kind of a spec in use cannot change.
- **Brands:** name, slug, description and logo. A brand with products cannot be deleted.

Changing a slug (of a category, sub-category, brand, landing page, post or page) keeps the old address working: it
leads to the new one with a permanent redirect (301), listed under **SEO → Redirects of old addresses**. Taking an old slug back
removes its redirect.

### Products

- **Basics:** name and description per language, SKU, price, "price before discount" (shows the discount), stock,
  product group, brand, published or draft.
- **Special offer:** a price before discount with an end time: at that moment the old price returns by itself, and the
  shop shows a countdown.
- **Images** (resized and converted automatically; the first is the main image), each with an alternative text per
  language for screen readers and image search, and up to three **videos** (MP4, 50 MB each; compress them first,
  e.g. 720p).
- **Specifications** from the group's template.
- **Variants:** up to three choice-list specs (e.g. colour and size), up to 100 combinations, each with its own SKU,
  stock and optional price.
- **For feeds and search engines:** barcode (GTIN), manufacturer part number (MPN), weight, and per language a search
  title, description and extra search words.

Every product has a fixed number in its address (`/p/1234/name`), so renaming it never breaks links.
**Translations** are written by hand; an empty language shows the main language's text and that page is not offered to
search engines in that language.

### Import and export

Download all products as Excel or CSV, edit, upload. Rows are matched by number or SKU; a row without a match creates
a product; only the columns in the file change (a file with `sku` and `price` only updates prices). **Check the file**
first: it reports every problem without saving; **Import** becomes available when there is none. A stock-only file has two columns, `sku` and `stock`. The page has a guide to every column.

### SEO

- **Redirects** send old addresses (a previous website, moved pages) to new ones, so links and rankings are kept.
- **Search synonyms:** words that mean the same ("phone, mobile, cell phone").
- **Search index:** rebuild it if search results look out of date.
- **Long page titles:** products whose title is cut in search results.

### Landing pages, blog and pages, reviews

- **Landing pages** show a filtered listing (e.g. one brand in one category) under its own address, title and text, and
  are indexed by search engines (plain filtered listings are not).
- **Blog & pages:** posts appear on the blog; pages get their own address (e.g. `/about`) and can be linked in the
  footer. A page can be marked as the **Terms**, **Privacy policy**, **Imprint** or **Returns policy**: these are
  always listed in the footer, and checkout links the terms and privacy policy. See the [legal guide](legal.en.md).
- **Reviews** appear only after approval; approved ones make up the product's rating.

## 5. Stock

Stock is the sum of movements, never typed over: every change is a **stock movement** (receipt, issue, adjustment,
transfer) that is never changed afterwards; a mistake is corrected with a new movement.

- **Warehouses:** the shop's stock is the sum over all active warehouses; stock set in the product editor or by
  import goes to the default warehouse.
- **Purchases** (with **suppliers**): record bought goods with the unit cost; posting brings them in and updates each
  item's average cost.
- **Stocktakes:** start one for a warehouse, count (also with a printed count sheet), then post the differences.
  Selling during the count is fine.
- **Reservations:** units held for unpaid orders so nobody else buys the last piece. They are released by themselves
  when the payment time runs out, or become a sale when paid; a stuck one can be released by hand.
- **Minimum stock and cost** per item: below the minimum it counts as low stock (dashboard).

## 6. Orders

| Status | Meaning | Next |
|---|---|---|
| Awaiting payment | placed, items reserved | Paid (gateway or by hand), Canceled (automatically when the payment time runs out) |
| Paid | money received, invoice issued, stock taken | Shipped (with carrier and tracking code), or Delivered for pickup |
| Shipped | on the way | Delivered |
| Delivered | done; the return period starts | returns |
| Canceled | canceled before payment, or after payment before shipping (the stock comes back) | |

- **Record a payment by hand** (bank transfer, cash) with a note; online payments mark the order themselves.
- The customer gets an email (and an SMS for "placed" and "shipped" when configured) at every step. The shop's
  contact email is told about new orders, online payments and return requests (**Store settings → Order alerts**).
- **Notes** are internal unless written as a message to the customer; a cancellation reason is shown to the customer.
- **Messages:** customers can write on their order and you answer there.
- **Invoice:** a printable page; use the browser's "Save as PDF". Numbers have no gaps; issued invoices never change.
- **Returns:** customers ask within the return period; you approve or reject, then mark the goods **received** (they go
  back into stock). **Refunds** are recorded on the order; with Stripe or PayPal the money goes back through the
  gateway, with other gateways you pay it back yourself and record it.
- **Credit notes:** every refund of an invoiced order gets a credit note (its own gapless numbers) naming the invoice it
  corrects, the returned items and the tax inside the amount. Open it from the refund on the order page and print it
  or save it as PDF; the customer sees the same document.

An unpaid order is canceled after the payment time set by the system administrator (15 minutes by default; shops that
confirm bank transfers by hand set it longer).

## 7. Customers and marketing

- **Customers:** find an account by name, email or mobile number (with or without the leading 0); see its orders and
  saved addresses; **suspend** it (it can no longer sign in, its orders stay) and let it in again. Staff accounts are
  on the Staff page.
- **Messages:** the contact form's inbox.
- **Newsletter:** subscribers confirm their address by email. The shop does not send newsletters: export the confirmed
  addresses (with each one's unsubscribe link) to your newsletter service.
- **Visit statistics:** the shop's own counter, without cookies: pages, visits, sales per day, **sales by channel**
  (where buyers came from: campaigns with utm links, search engines, social networks), **search phrases** (also
  those without results) and **pages not found** (add a redirect from there).
- **Product feeds** for Google Merchant Center, Meta, Torob and Emalls: copy each address into that service.
  Prices and stock in feeds are always the shop's.

Customers can download all their data and delete their account themselves; an erased customer's orders stay (they
are financial records) without the personal data.

### AI assistant

Your system administrator sets up the model on your own server. A round button in the shop then opens the **Shop
assistant**: it answers day and night, in the customer's language, about products, prices, stock, delivery, returns, your
content pages and, for a signed-in customer, their own orders. It only reads: it cannot change a cart, an order or anything else.

- **Contact the shop** in its window always leads to the contact form.
- **AI assistant** (Sales group; Administrator and Shop manager) shows the questions of the last 30 days. **Unanswered**
  lists what the assistant found nothing about, **Did not help** what customers marked so. A question that comes up often
  belongs on a content page or into the facts.
- **Greeting and facts** (Administrator), for each language: the greeting that opens the window, and facts that stand
  nowhere else in the shop (gift wrapping, repairs, opening hours). Every visitor may be told them, so write nothing internal.
- **It can be wrong.** Prices and stock under an answer come from the shop itself, but the sentences are written by a
  computer. The window says so. Read the questions now and then, above all in the first weeks.
- **Limits:** a guest and a customer may ask a limited number of questions a day (set by your system administrator).
- Conversations are deleted after 30 days; the figures of the report stay. Read the [legal guide](legal.en.md) before you
  switch it on.

### Image search

Also set up by your system administrator: a photo button in the search box lists the products that look like a customer's
photo. It compares with your product pictures, so clear pictures on a plain background are found best. New pictures count
after about a minute.

## 8. Accounting

Optional; the shop keeps its books in the base currency.

- **Chart of accounts:** a standard chart is created; add or rename accounts. Set **automatic entries from** a date:
  from then on sales (per invoice), refunds, payments without an invoice, purchases and stock differences are booked
  by themselves, and the stock on hand at that date becomes the opening inventory.
- **Journal:** entries are drafts until posted; posted entries never change, a mistake is undone by a reversing entry.
  A **closed period** prevents any posting on or before a date.
- **Cash and bank:** expenses, receipts, payments (suppliers, tax, the owner) and transfers between cash, bank and
  gateway accounts, each posted at once.
- **Trial balance** and **reports:** profit and loss, balance sheet, account ledger, sales, tax and inventory value;
  print, save as PDF or download as Excel. In Persian, months follow the Solar Hijri calendar.

Your accountant should check the chart, the tax accounts and the opening balances before relying on the reports.

## 9. Good practice

- Everyone with a staff role uses two-step sign-in; nobody shares an account.
- Test a new payment gateway, shipping method or discount with a small real order.
- Keep product weights, GTINs and translations filled in: shipping costs, feeds and search depend on them.
- Read the [legal guide](legal.en.md) before opening the shop.
