import "server-only";
import { cookies } from "next/headers";
import { apiBaseUrl } from "@/lib/api/base-url";
import type { components } from "@/lib/api/schema";
import { sessionCookieName } from "./cookie";
import type { StoreSettingsAdmin, TrustBadgeRow } from "@/lib/admin/settings";
import type { AnalyticsReport, ChannelReport, NotFoundRow, SearchTermsReport } from "@/lib/admin/analytics";
import type { FeedView } from "@/lib/admin/feeds";
import type { MarketingTags } from "@/lib/analytics/tags";
import type { SiteVerification } from "@/lib/seo/verification";

export type CurrentUser = components["schemas"]["CurrentUser"];
export type ExternalLoginsView = components["schemas"]["ExternalLoginsView"];
export type TwoFactorStatus = components["schemas"]["TwoFactorStatus"];
export type Address = components["schemas"]["AddressView"];
export type StaffOverview = components["schemas"]["StaffOverview"];
export type StaffAuditEntry = components["schemas"]["StaffAuditView"];
export type MyStaffInvitation = components["schemas"]["MyStaffInvitation"];

/**
 * GET an account or admin endpoint for server rendering, as the signed-in user. Forwards only the session cookie.
 * Never cached: the answer is per user and must not leak between visitors. Null without a session, on any
 * error status, or when the API cannot be reached.
 */
async function getForUser<T>(path: `/api/v1/${"account" | "admin"}${string}`, fetchImpl: typeof fetch): Promise<T | null> {
  const session = (await cookies()).get(sessionCookieName);
  if (!session) return null;
  try {
    const response = await fetchImpl(`${apiBaseUrl()}${path}`, {
      headers: { Accept: "application/json", Cookie: `${sessionCookieName}=${session.value}` },
      cache: "no-store",
      signal: AbortSignal.timeout(5000),
    });
    return response.ok ? ((await response.json()) as T) : null;
  } catch {
    return null;
  }
}

/** The signed-in user, or null. */
export function getCurrentUser(fetchImpl: typeof fetch = fetch): Promise<CurrentUser | null> {
  return getForUser<CurrentUser>("/api/v1/account/me", fetchImpl);
}

/** Providers the shop offers and the ones linked to the signed-in account. */
export function getExternalLogins(fetchImpl: typeof fetch = fetch): Promise<ExternalLoginsView | null> {
  return getForUser<ExternalLoginsView>("/api/v1/account/external", fetchImpl);
}

/** Two-step sign-in status of the signed-in account. */
export function getTwoFactorStatus(fetchImpl: typeof fetch = fetch): Promise<TwoFactorStatus | null> {
  return getForUser<TwoFactorStatus>("/api/v1/account/2fa", fetchImpl);
}

/** The signed-in customer's address book (default first). */
export function getAddresses(fetchImpl: typeof fetch = fetch): Promise<Address[] | null> {
  return getForUser<Address[]>("/api/v1/account/addresses", fetchImpl);
}

/** Open staff invitations for the signed-in user (matched by their verified email or mobile number). */
export function getMyStaffInvitations(fetchImpl: typeof fetch = fetch): Promise<MyStaffInvitation[] | null> {
  return getForUser<MyStaffInvitation[]>("/api/v1/account/staff-invitations", fetchImpl);
}

/** Staff members and recent invitations (needs the staff.manage permission; null otherwise). */
export function getStaffOverview(fetchImpl: typeof fetch = fetch): Promise<StaffOverview | null> {
  return getForUser<StaffOverview>("/api/v1/admin/staff", fetchImpl);
}

/** The latest staff changes (needs the staff.manage permission; null otherwise). */
export function getStaffAudit(fetchImpl: typeof fetch = fetch): Promise<StaffAuditEntry[] | null> {
  return getForUser<StaffAuditEntry[]>("/api/v1/admin/staff/audit", fetchImpl);
}

export type CurrencyAdminOverview = components["schemas"]["CurrencyAdminOverview"];

/** Currencies, rates and language defaults (needs the settings.manage permission; null otherwise). */
export function getCurrencyAdmin(fetchImpl: typeof fetch = fetch): Promise<CurrencyAdminOverview | null> {
  return getForUser<CurrencyAdminOverview>("/api/v1/admin/currencies", fetchImpl);
}

export type BrandingAdmin = components["schemas"]["BrandingView"];

/** The shop's look as saved (needs the settings.manage permission; null otherwise). */
export function getBrandingAdmin(fetchImpl: typeof fetch = fetch): Promise<BrandingAdmin | null> {
  return getForUser<BrandingAdmin>("/api/v1/admin/branding", fetchImpl);
}

/** The shop's settings for the admin (settings.manage). */
export function getStoreSettingsAdmin(fetchImpl: typeof fetch = fetch): Promise<StoreSettingsAdmin | null> {
  return getForUser<StoreSettingsAdmin>("/api/v1/admin/settings", fetchImpl);
}

/** The marketing tags for the settings page, or null when the API cannot answer. */
/** The product feeds with their addresses and switches, or null. */
export function getFeedsAdmin(fetchImpl: typeof fetch = fetch): Promise<FeedView[] | null> {
  return getForUser<FeedView[]>("/api/v1/admin/feeds", fetchImpl);
}

export function getMarketingTagsAdmin(fetchImpl: typeof fetch = fetch): Promise<MarketingTags | null> {
  return getForUser<MarketingTags>("/api/v1/admin/settings/tags", fetchImpl);
}

/** The Search Console and Bing verification codes, or null. */
export function getSiteVerificationAdmin(fetchImpl: typeof fetch = fetch): Promise<SiteVerification | null> {
  return getForUser<SiteVerification>("/api/v1/admin/settings/verification", fetchImpl);
}

/** The shop's visit statistics for a period (query from analyticsQuery), or null. */
export function getAnalytics(query: string, fetchImpl: typeof fetch = fetch): Promise<AnalyticsReport | null> {
  return getForUser<AnalyticsReport>(`/api/v1/admin/analytics${query}`, fetchImpl);
}

/** Orders and paid sales per channel and campaign (query from channelQuery), or null. */
export function getChannelReport(query: string, fetchImpl: typeof fetch = fetch): Promise<ChannelReport | null> {
  return getForUser<ChannelReport>(`/api/v1/admin/analytics/channels${query}`, fetchImpl);
}

/** The search phrases report (query from searchQuery), or null. */
export function getSearchTermsReport(query: string, fetchImpl: typeof fetch = fetch): Promise<SearchTermsReport | null> {
  return getForUser<SearchTermsReport>(`/api/v1/admin/analytics/search${query}`, fetchImpl);
}

/** The addresses that answered "not found", or null. */
export function getNotFound(fetchImpl: typeof fetch = fetch): Promise<NotFoundRow[] | null> {
  return getForUser<NotFoundRow[]>("/api/v1/admin/analytics/not-found", fetchImpl);
}

/** The trust seals for the settings page, or null when the API cannot answer. */
export function getTrustBadgesAdmin(fetchImpl: typeof fetch = fetch): Promise<TrustBadgeRow[] | null> {
  return getForUser<TrustBadgeRow[]>("/api/v1/admin/settings/badges", fetchImpl);
}

export type CatalogTree = components["schemas"]["CatalogTree"];
export type ProductPage = components["schemas"]["ProductPage"];
export type ProductEditView = components["schemas"]["ProductEditView"];
export type SpecChoice = components["schemas"]["SpecChoice"];

/** The category tree with texts in every shop language (needs catalog.manage; null otherwise). */
export function getCatalogTree(fetchImpl: typeof fetch = fetch): Promise<CatalogTree | null> {
  return getForUser<CatalogTree>("/api/v1/admin/catalog", fetchImpl);
}

/** One page of the admin product list. */
export function getAdminProducts(query: { search?: string; groupId?: string; page?: number; locale: string }, fetchImpl: typeof fetch = fetch): Promise<ProductPage | null> {
  const params = new URLSearchParams({ locale: query.locale, page: String(query.page ?? 1) });
  if (query.search) params.set("search", query.search);
  if (query.groupId) params.set("groupId", query.groupId);
  return getForUser<ProductPage>(`/api/v1/admin/products?${params.toString()}`, fetchImpl);
}

/** A product for the editor, or null (unknown number or no permission). */
export function getAdminProduct(number: number, fetchImpl: typeof fetch = fetch): Promise<ProductEditView | null> {
  return getForUser<ProductEditView>(`/api/v1/admin/products/${number}`, fetchImpl);
}

/** The specs the product editor offers, named in the admin's language. */
export function getSpecChoices(locale: string, fetchImpl: typeof fetch = fetch): Promise<SpecChoice[] | null> {
  return getForUser<SpecChoice[]>(`/api/v1/admin/products/specs?locale=${encodeURIComponent(locale)}`, fetchImpl);
}

export type BrandList = components["schemas"]["BrandList"];
export type SpecList = components["schemas"]["SpecList"];

/** Every brand with its texts in every shop language (admin). */
export function getBrands(fetchImpl: typeof fetch = fetch): Promise<BrandList | null> {
  return getForUser<BrandList>("/api/v1/admin/brands", fetchImpl);
}

/** The spec library: every spec with its texts, options and usage (admin). */
export function getSpecLibrary(fetchImpl: typeof fetch = fetch): Promise<SpecList | null> {
  return getForUser<SpecList>("/api/v1/admin/specs", fetchImpl);
}

export type SynonymList = components["schemas"]["SynonymList"];
export type RedirectView = components["schemas"]["RedirectView"];

/** Every search synonym group (admin). */
export function getSynonyms(fetchImpl: typeof fetch = fetch): Promise<SynonymList | null> {
  return getForUser<SynonymList>("/api/v1/admin/seo/synonyms", fetchImpl);
}

/** Every redirect with its usage (admin). */
export function getRedirects(fetchImpl: typeof fetch = fetch): Promise<RedirectView[] | null> {
  return getForUser<RedirectView[]>("/api/v1/admin/seo/redirects", fetchImpl);
}

export type LongTitleReport = components["schemas"]["LongTitleReport"];

/** Product pages whose title search results would cut (admin, catalog.manage). */
export function getLongTitles(fetchImpl: typeof fetch = fetch): Promise<LongTitleReport | null> {
  return getForUser<LongTitleReport>("/api/v1/admin/seo/long-titles", fetchImpl);
}

export type WarehouseView = components["schemas"]["WarehouseView"];
export type StockPage = components["schemas"]["StockPage"];
export type MovementPage = components["schemas"]["MovementPage"];

/** The shop's warehouses, the default first (inventory.view). */
export function getWarehouses(fetchImpl: typeof fetch = fetch): Promise<WarehouseView[] | null> {
  return getForUser<WarehouseView[]>("/api/v1/admin/inventory/warehouses", fetchImpl);
}

/** One page of stock per item and warehouse (inventory.view). */
export function getStock(
  query: { search?: string; onlyOut?: boolean; onlyLow?: boolean; page?: number; locale: string },
  fetchImpl: typeof fetch = fetch,
): Promise<StockPage | null> {
  const params = new URLSearchParams({ locale: query.locale, page: String(query.page ?? 1) });
  if (query.search) params.set("search", query.search);
  if (query.onlyOut) params.set("onlyOut", "true");
  if (query.onlyLow) params.set("onlyLow", "true");
  return getForUser<StockPage>(`/api/v1/admin/inventory/stock?${params.toString()}`, fetchImpl);
}

/** One page of the stock ledger, newest first (inventory.view). */
export function getMovements(
  query: { sku?: string; warehouseId?: string; kind?: string; page?: number; locale: string },
  fetchImpl: typeof fetch = fetch,
): Promise<MovementPage | null> {
  const params = new URLSearchParams({ locale: query.locale, page: String(query.page ?? 1) });
  if (query.sku) params.set("sku", query.sku);
  if (query.warehouseId) params.set("warehouseId", query.warehouseId);
  if (query.kind) params.set("kind", query.kind);
  return getForUser<MovementPage>(`/api/v1/admin/inventory/movements?${params.toString()}`, fetchImpl);
}

export type StocktakeSummary = components["schemas"]["StocktakeSummary"];
export type StocktakeView = components["schemas"]["StocktakeView"];

/** Every stocktake, newest first (inventory.view). */
export function getStocktakes(fetchImpl: typeof fetch = fetch): Promise<StocktakeSummary[] | null> {
  return getForUser<StocktakeSummary[]>("/api/v1/admin/inventory/stocktakes", fetchImpl);
}

/** One stocktake with a page of its lines, or null (unknown number or no permission). */
export function getStocktake(
  number: number,
  query: { filter?: string; search?: string; page?: number; locale: string },
  fetchImpl: typeof fetch = fetch,
): Promise<StocktakeView | null> {
  const params = new URLSearchParams({ locale: query.locale, page: String(query.page ?? 1) });
  if (query.filter) params.set("filter", query.filter);
  if (query.search) params.set("search", query.search);
  return getForUser<StocktakeView>(`/api/v1/admin/inventory/stocktakes/${number}?${params.toString()}`, fetchImpl);
}

export type SupplierView = components["schemas"]["SupplierView"];
export type ReceiptSummary = components["schemas"]["ReceiptSummary"];
export type ReceiptView = components["schemas"]["ReceiptView"];

/** Every supplier, active first (inventory.view). */
export function getSuppliers(fetchImpl: typeof fetch = fetch): Promise<SupplierView[] | null> {
  return getForUser<SupplierView[]>("/api/v1/admin/inventory/suppliers", fetchImpl);
}

/** Purchase receipts, newest first (inventory.view). */
export function getPurchases(fetchImpl: typeof fetch = fetch): Promise<ReceiptSummary[] | null> {
  return getForUser<ReceiptSummary[]>("/api/v1/admin/inventory/purchases", fetchImpl);
}

/** One purchase receipt with its lines, or null. */
export function getPurchase(number: number, locale: string, fetchImpl: typeof fetch = fetch): Promise<ReceiptView | null> {
  return getForUser<ReceiptView>(`/api/v1/admin/inventory/purchases/${number}?locale=${encodeURIComponent(locale)}`, fetchImpl);
}

export type ActiveReservation = components["schemas"]["ActiveReservationView"];

/** Units held for unpaid checkouts, the oldest first (inventory.view). */
export function getReservations(locale: string, fetchImpl: typeof fetch = fetch): Promise<ActiveReservation[] | null> {
  return getForUser<ActiveReservation[]>(`/api/v1/admin/inventory/reservations?locale=${encodeURIComponent(locale)}`, fetchImpl);
}

export type SearchIndexStatus = components["schemas"]["SearchIndexStatus"];

/** How many search documents exist and how many catalog changes wait (catalog.manage). */
export function getSearchIndexStatus(fetchImpl: typeof fetch = fetch): Promise<SearchIndexStatus | null> {
  return getForUser<SearchIndexStatus>("/api/v1/admin/seo/search-index", fetchImpl);
}

export type CompareList = components["schemas"]["CompareListView"];

/** The signed-in customer's comparison list (product numbers), for the comparison page opened without ?ids. */
export function getCompareList(fetchImpl: typeof fetch = fetch): Promise<CompareList | null> {
  return getForUser<CompareList>("/api/v1/account/compare", fetchImpl);
}

export type WishlistCard = components["schemas"]["ProductCard"];

/** The signed-in customer's wishlist as product cards (most recently added first), or null without a session. */
export function getWishlist(locale: string, fetchImpl: typeof fetch = fetch): Promise<WishlistCard[] | null> {
  return getForUser<WishlistCard[]>(`/api/v1/account/wishlist?locale=${encodeURIComponent(locale)}`, fetchImpl);
}

export type ReviewAdminList = components["schemas"]["ReviewAdminList"];
export type ReviewStatusName = components["schemas"]["ReviewStatus"];

/** Reviews for moderation (reviews.moderate): one status (all when null), a page of them. */
export function getReviewsForModeration(status: ReviewStatusName | null, page: number, fetchImpl: typeof fetch = fetch): Promise<ReviewAdminList | null> {
  const query = new URLSearchParams({ page: String(page) });
  if (status) query.set("status", status);
  return getForUser<ReviewAdminList>(`/api/v1/admin/reviews?${query}`, fetchImpl);
}

export type LandingPageList = components["schemas"]["LandingPageList"];

/** Every landing page with its texts (content.manage), or null without the permission. */
export function getLandingPages(fetchImpl: typeof fetch = fetch): Promise<LandingPageList | null> {
  return getForUser<LandingPageList>("/api/v1/admin/landing-pages", fetchImpl);
}

export type ContentList = components["schemas"]["ContentList"];

/** Every blog post and content page (content.manage), or null without the permission. */
export function getContentList(fetchImpl: typeof fetch = fetch): Promise<ContentList | null> {
  return getForUser<ContentList>("/api/v1/admin/content", fetchImpl);
}

export type ShippingMethodAdmin = components["schemas"]["ShippingMethodAdminView"];
export type TaxSettings = components["schemas"]["TaxView"];

/** The shipping methods and the tax setting (settings.manage), or null without the permission. */
export async function getShippingAdmin(fetchImpl: typeof fetch = fetch): Promise<{ methods: ShippingMethodAdmin[]; tax: TaxSettings } | null> {
  const [methods, tax] = await Promise.all([
    getForUser<ShippingMethodAdmin[]>("/api/v1/admin/shipping", fetchImpl),
    getForUser<TaxSettings>("/api/v1/admin/shipping/tax", fetchImpl),
  ]);
  return methods && tax ? { methods, tax } : null;
}

export type DiscountCodeAdmin = components["schemas"]["DiscountCodeView"];

/** Every discount code, the newest first (discounts.manage), or null without the permission. */
export function getDiscountCodes(fetchImpl: typeof fetch = fetch): Promise<DiscountCodeAdmin[] | null> {
  return getForUser<DiscountCodeAdmin[]>("/api/v1/admin/discounts", fetchImpl);
}

export type OrderView = components["schemas"]["OrderView"];
export type OrderPage = components["schemas"]["OrderPage"];
export type OrderStatus = components["schemas"]["OrderStatus"];

/** The signed-in customer's orders (newest first), or null without a session. */
export function getMyOrders(page = 1, fetchImpl: typeof fetch = fetch): Promise<OrderPage | null> {
  return getForUser<OrderPage>(`/api/v1/account/orders?page=${page}`, fetchImpl);
}

/** One of the customer's own orders (another customer's number is null, like a missing one). */
export function getMyOrder(number: number, fetchImpl: typeof fetch = fetch): Promise<OrderView | null> {
  return getForUser<OrderView>(`/api/v1/account/orders/${number}`, fetchImpl);
}

/** The staff order list (orders.view), or null without the permission. */
export function getAdminOrders(query: { status?: OrderStatus | null; q?: string | null; page?: number }, fetchImpl: typeof fetch = fetch): Promise<OrderPage | null> {
  const params = new URLSearchParams();
  if (query.status) params.set("status", query.status);
  if (query.q) params.set("q", query.q);
  if (query.page && query.page > 1) params.set("page", String(query.page));
  const search = params.toString();
  return getForUser<OrderPage>(`/api/v1/admin/orders${search ? `?${search}` : ""}`, fetchImpl);
}

/** One order with its full history for staff (orders.view), or null. */
export function getAdminOrder(number: number, fetchImpl: typeof fetch = fetch): Promise<OrderView | null> {
  return getForUser<OrderView>(`/api/v1/admin/orders/${number}`, fetchImpl);
}

export type InvoiceView = components["schemas"]["InvoiceView"];
export type SalesSettings = components["schemas"]["SalesSettingsView"];

/** The invoice of one of the customer's paid orders, or null (unpaid, not theirs, no session). */
export function getMyInvoice(number: number, fetchImpl: typeof fetch = fetch): Promise<InvoiceView | null> {
  return getForUser<InvoiceView>(`/api/v1/account/orders/${number}/invoice`, fetchImpl);
}

/** The invoice of a paid order for staff (orders.view), or null. */
export function getAdminInvoice(number: number, fetchImpl: typeof fetch = fetch): Promise<InvoiceView | null> {
  return getForUser<InvoiceView>(`/api/v1/admin/orders/${number}/invoice`, fetchImpl);
}

export type CreditNoteView = components["schemas"]["CreditNoteView"];

/** A credit note of one of the customer's orders, or null (no such credit note on it, not theirs, no session). */
export function getMyCreditNote(number: number, credit: number, fetchImpl: typeof fetch = fetch): Promise<CreditNoteView | null> {
  return getForUser<CreditNoteView>(`/api/v1/account/orders/${number}/credit-notes/${credit}`, fetchImpl);
}

/** A credit note of an order for staff (orders.view), or null. */
export function getAdminCreditNote(number: number, credit: number, fetchImpl: typeof fetch = fetch): Promise<CreditNoteView | null> {
  return getForUser<CreditNoteView>(`/api/v1/admin/orders/${number}/credit-notes/${credit}`, fetchImpl);
}

/** The seller's invoice details and the return period (settings.manage), or null. */
export function getSalesSettings(fetchImpl: typeof fetch = fetch): Promise<SalesSettings | null> {
  return getForUser<SalesSettings>("/api/v1/admin/shipping/sales", fetchImpl);
}

export type LedgerAccount = components["schemas"]["AccountView"];
export type JournalPage = components["schemas"]["EntryPage"];
export type JournalEntryView = components["schemas"]["EntryView"];
export type TrialBalanceView = components["schemas"]["TrialBalance"];
export type AccountingSettings = components["schemas"]["AccountingSettingsView"];
export type CashPage = components["schemas"]["CashPage"];
export type ProfitAndLossReport = components["schemas"]["ProfitAndLoss"];
export type BalanceSheetReport = components["schemas"]["BalanceSheet"];
export type AccountLedgerReport = components["schemas"]["AccountLedger"];
export type SalesReport = components["schemas"]["SalesReport"];
export type TaxReport = components["schemas"]["TaxReport"];
export type InventoryValueReport = components["schemas"]["InventoryValueReport"];
export type StatementLine = components["schemas"]["StatementLine"];
export type DashboardView = components["schemas"]["DashboardView"];
export type AuditPage = components["schemas"]["AuditPage"];

/** Each report's answer. */
export type ReportData = {
  "profit-loss": ProfitAndLossReport;
  "balance-sheet": BalanceSheetReport;
  ledger: AccountLedgerReport;
  sales: SalesReport;
  tax: TaxReport;
  inventory: InventoryValueReport;
};
export type CashSummary = components["schemas"]["CashSummary"];

/** The chart of accounts with balances up to a date (accounting.view), or null. */
export function getLedgerAccounts(asOf?: string, fetchImpl: typeof fetch = fetch): Promise<LedgerAccount[] | null> {
  return getForUser<LedgerAccount[]>(`/api/v1/admin/accounting/accounts${asOf ? `?asOf=${encodeURIComponent(asOf)}` : ""}`, fetchImpl);
}

/** One page of the journal (accounting.view), or null. */
export function getJournal(
  query: { from?: string; to?: string; accountId?: string; q?: string; status?: string; page?: number },
  fetchImpl: typeof fetch = fetch,
): Promise<JournalPage | null> {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) if (value !== undefined && value !== "") params.set(key, String(value));
  const search = params.toString();
  return getForUser<JournalPage>(`/api/v1/admin/accounting/entries${search ? `?${search}` : ""}`, fetchImpl);
}

/** One journal entry with its lines (accounting.view), or null. */
export function getJournalEntry(id: string, fetchImpl: typeof fetch = fetch): Promise<JournalEntryView | null> {
  return getForUser<JournalEntryView>(`/api/v1/admin/accounting/entries/${encodeURIComponent(id)}`, fetchImpl);
}

/** The trial balance up to a date (accounting.view), or null. */
export function getTrialBalance(asOf?: string, fetchImpl: typeof fetch = fetch): Promise<TrialBalanceView | null> {
  return getForUser<TrialBalanceView>(`/api/v1/admin/accounting/trial-balance${asOf ? `?asOf=${encodeURIComponent(asOf)}` : ""}`, fetchImpl);
}

/** One page of cash and bank transactions (accounting.view), or null. */
export function getCashTransactions(
  query: { from?: string; to?: string; kind?: string; accountId?: string; q?: string; page?: number },
  fetchImpl: typeof fetch = fetch,
): Promise<CashPage | null> {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) if (value !== undefined && value !== "") params.set(key, String(value));
  const search = params.toString();
  return getForUser<CashPage>(`/api/v1/admin/accounting/cash${search ? `?${search}` : ""}`, fetchImpl);
}

/** An accounting report (accounting.view) for the search built by reportSearch(), or null (also for a refused period). */
export function getReport<K extends keyof ReportData>(kind: K, search: string, fetchImpl: typeof fetch = fetch): Promise<ReportData[K] | null> {
  return getForUser<ReportData[K]>(`/api/v1/admin/accounting/reports/${kind}${search ? `?${search}` : ""}`, fetchImpl);
}

/** A page of the back-office change log (staff.manage) for the search built by auditSearch(), or null. */
export function getAuditLog(search: string, fetchImpl: typeof fetch = fetch): Promise<AuditPage | null> {
  return getForUser<AuditPage>(`/api/v1/admin/audit${search ? `?${search}` : ""}`, fetchImpl);
}

/** The admin start page's figures (each part only with its permission), or null. */
export function getDashboard(fetchImpl: typeof fetch = fetch): Promise<DashboardView | null> {
  return getForUser<DashboardView>("/api/v1/admin/dashboard", fetchImpl);
}

/** The closed period and the books' currency (accounting.view), or null. */
export function getAccountingSettings(fetchImpl: typeof fetch = fetch): Promise<AccountingSettings | null> {
  return getForUser<AccountingSettings>("/api/v1/admin/accounting/settings", fetchImpl);
}

export type ContactPage = components["schemas"]["ContactPage"];
export type CustomerListPage = components["schemas"]["CustomerListPage"];
export type CustomerDetails = components["schemas"]["CustomerDetails"];

/** A page of customer accounts (customers.view) for the search built by listSearch(), or null. */
export function getCustomers(search: string, fetchImpl: typeof fetch = fetch): Promise<CustomerListPage | null> {
  return getForUser<CustomerListPage>(`/api/v1/admin/customers${search ? `?${search}` : ""}`, fetchImpl);
}

/** One customer with their newest orders and addresses (customers.view), or null. */
export function getCustomer(id: string, fetchImpl: typeof fetch = fetch): Promise<CustomerDetails | null> {
  return getForUser<CustomerDetails>(`/api/v1/admin/customers/${encodeURIComponent(id)}`, fetchImpl);
}
export type ContactDetail = components["schemas"]["ContactDetail"];
export type SubscriberPage = components["schemas"]["SubscriberPage"];
export type AccountNewsletterView = components["schemas"]["AccountNewsletterView"];
export type WishlistAlertView = components["schemas"]["WishlistAlertView"];

/** A page of contact form messages (customers.view) for the search built by inboxSearch(), or null. */
export function getContactMessages(search: string, fetchImpl: typeof fetch = fetch): Promise<ContactPage | null> {
  return getForUser<ContactPage>(`/api/v1/admin/messages${search ? `?${search}` : ""}`, fetchImpl);
}

/** One contact message with its answers (customers.view), or null. */
export function getContactMessage(id: string, fetchImpl: typeof fetch = fetch): Promise<ContactDetail | null> {
  return getForUser<ContactDetail>(`/api/v1/admin/messages/${encodeURIComponent(id)}`, fetchImpl);
}

/** A page of newsletter addresses (customers.view) for the search built by inboxSearch(), or null. */
export function getSubscribers(search: string, fetchImpl: typeof fetch = fetch): Promise<SubscriberPage | null> {
  return getForUser<SubscriberPage>(`/api/v1/admin/newsletter${search ? `?${search}` : ""}`, fetchImpl);
}

/** Whether the signed-in customer's email is on the newsletter, or null. */
export function getMyNewsletter(fetchImpl: typeof fetch = fetch): Promise<AccountNewsletterView | null> {
  return getForUser<AccountNewsletterView>("/api/v1/account/newsletter", fetchImpl);
}

/** Whether the signed-in customer's wishlist alerts are on, or null. */
export function getMyAlerts(fetchImpl: typeof fetch = fetch): Promise<WishlistAlertView | null> {
  return getForUser<WishlistAlertView>("/api/v1/account/alerts", fetchImpl);
}

/** Whether the assistant is ready, its last 30 days in numbers and the shop's texts for it (customers.view). */
export function getAssistantOverview(fetchImpl: typeof fetch = fetch): Promise<components["schemas"]["AssistantOverview"] | null> {
  return getForUser<components["schemas"]["AssistantOverview"]>("/api/v1/admin/assistant", fetchImpl);
}

/** One page of what customers asked the assistant, newest first (customers.view). */
export function getAssistantQuestions(filter: NonNullable<components["schemas"]["AssistantFilter"]>, page: number, fetchImpl: typeof fetch = fetch): Promise<components["schemas"]["AssistantQuestionPage"] | null> {
  return getForUser<components["schemas"]["AssistantQuestionPage"]>(`/api/v1/admin/assistant/questions?filter=${filter}&page=${page}`, fetchImpl);
}

/** One conversation with the assistant (customers.view); null when it is gone. */
export function getAssistantConversation(id: string, locale: string, fetchImpl: typeof fetch = fetch): Promise<components["schemas"]["AssistantConversationView"] | null> {
  return getForUser<components["schemas"]["AssistantConversationView"]>(`/api/v1/admin/assistant/conversations/${encodeURIComponent(id)}?locale=${locale}`, fetchImpl);
}
