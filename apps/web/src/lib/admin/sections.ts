import type { IconName } from "@/components/ui/Icon";

export type AdminSection = "home" | "orders" | "assistant" | "products" | "import" | "catalog" | "brands" | "specs" | "seo" | "landing" | "content" | "reviews" | "staff" | "currencies" | "branding" | "shipping" | "discounts" | "inventory" | "movements" | "purchases" | "reservations" | "stocktakes" | "suppliers" | "warehouses" | "accounting" | "journal" | "cash" | "trialBalance" | "reports" | "changes" | "settings" | "analytics" | "feeds" | "messages" | "newsletter" | "customers";
export type AdminGroup = "sales" | "catalog" | "inventory" | "accounting" | "store" | "team";

type SectionDefinition = {
  section: Exclude<AdminSection, "home">;
  /** Path below /{locale}/admin. */
  path: string;
  label: `nav${string}`;
  icon: IconName;
  group: AdminGroup;
  /** The permission needed to open it (the API checks it again). */
  permission: string;
};

/** Every admin section in menu order. Adding one here adds it to the panel menu, the start page and the shop header. */
export const adminSections: readonly SectionDefinition[] = [
  { section: "orders", path: "/orders", label: "navOrders", icon: "receipt", group: "sales", permission: "orders.view" },
  { section: "analytics", path: "/analytics", label: "navAnalytics", icon: "dashboard", group: "sales", permission: "reports.view" },
  { section: "customers", path: "/customers", label: "navCustomers", icon: "users", group: "sales", permission: "customers.view" },
  { section: "assistant", path: "/assistant", label: "navAssistant", icon: "bolt", group: "sales", permission: "customers.view" },
  { section: "messages", path: "/messages", label: "navMessages", icon: "headset", group: "sales", permission: "customers.view" },
  { section: "newsletter", path: "/newsletter", label: "navNewsletter", icon: "message", group: "sales", permission: "customers.view" },
  { section: "products", path: "/products", label: "navProducts", icon: "box", group: "catalog", permission: "catalog.manage" },
  { section: "catalog", path: "/catalog", label: "navCatalog", icon: "grid", group: "catalog", permission: "catalog.manage" },
  { section: "brands", path: "/brands", label: "navBrands", icon: "tag", group: "catalog", permission: "catalog.manage" },
  { section: "specs", path: "/specs", label: "navSpecs", icon: "list", group: "catalog", permission: "catalog.manage" },
  { section: "import", path: "/import", label: "navImport", icon: "upload", group: "catalog", permission: "catalog.manage" },
  { section: "seo", path: "/seo", label: "navSeo", icon: "search", group: "catalog", permission: "catalog.manage" },
  { section: "landing", path: "/landing", label: "navLanding", icon: "globe", group: "catalog", permission: "content.manage" },
  { section: "content", path: "/content", label: "navContent", icon: "list", group: "catalog", permission: "content.manage" },
  { section: "reviews", path: "/reviews", label: "navReviews", icon: "star", group: "catalog", permission: "reviews.moderate" },
  { section: "inventory", path: "/inventory", label: "navInventory", icon: "stock", group: "inventory", permission: "inventory.view" },
  { section: "movements", path: "/inventory/movements", label: "navMovements", icon: "history", group: "inventory", permission: "inventory.view" },
  { section: "purchases", path: "/purchases", label: "navPurchases", icon: "receipt", group: "inventory", permission: "inventory.view" },
  { section: "reservations", path: "/inventory/reservations", label: "navReservations", icon: "lock", group: "inventory", permission: "inventory.view" },
  { section: "stocktakes", path: "/stocktakes", label: "navStocktakes", icon: "clipboard", group: "inventory", permission: "inventory.view" },
  { section: "suppliers", path: "/suppliers", label: "navSuppliers", icon: "truck", group: "inventory", permission: "inventory.view" },
  { section: "warehouses", path: "/warehouses", label: "navWarehouses", icon: "warehouse", group: "inventory", permission: "inventory.view" },
  { section: "accounting", path: "/accounting", label: "navAccounting", icon: "list", group: "accounting", permission: "accounting.view" },
  { section: "journal", path: "/accounting/journal", label: "navJournal", icon: "receipt", group: "accounting", permission: "accounting.view" },
  { section: "cash", path: "/accounting/cash", label: "navCash", icon: "coin", group: "accounting", permission: "accounting.view" },
  { section: "trialBalance", path: "/accounting/trial-balance", label: "navTrialBalance", icon: "dashboard", group: "accounting", permission: "accounting.view" },
  { section: "reports", path: "/accounting/reports", label: "navReports", icon: "clipboard", group: "accounting", permission: "accounting.view" },
  { section: "settings", path: "/settings", label: "navSettings", icon: "sliders", group: "store", permission: "settings.manage" },
  { section: "branding", path: "/branding", label: "navBranding", icon: "palette", group: "store", permission: "settings.manage" },
  { section: "currencies", path: "/currencies", label: "navCurrencies", icon: "coin", group: "store", permission: "settings.manage" },
  { section: "feeds", path: "/feeds", label: "navFeeds", icon: "feed", group: "store", permission: "settings.manage" },
  { section: "shipping", path: "/shipping", label: "navShipping", icon: "truck", group: "sales", permission: "settings.manage" },
  { section: "discounts", path: "/discounts", label: "navDiscounts", icon: "tag", group: "sales", permission: "discounts.manage" },
  { section: "staff", path: "/staff", label: "navStaff", icon: "users", group: "team", permission: "staff.manage" },
  { section: "changes", path: "/audit", label: "navChangeLog", icon: "history", group: "team", permission: "staff.manage" },
];

export const adminGroups: readonly AdminGroup[] = ["sales", "catalog", "inventory", "accounting", "store", "team"];

/** The sections this user may open. */
export function visibleSections(permissions: readonly string[]): SectionDefinition[] {
  return adminSections.filter((s) => permissions.includes(s.permission));
}

/** The visible sections by group, empty groups left out, in menu order. */
export function sectionsByGroup(permissions: readonly string[]): { group: AdminGroup; sections: SectionDefinition[] }[] {
  const visible = visibleSections(permissions);
  return adminGroups.map((group) => ({ group, sections: visible.filter((s) => s.group === group) })).filter((g) => g.sections.length > 0);
}

/** Address of an admin page: `/{locale}/admin` plus the section path. */
export function adminHref(locale: string, path = ""): string {
  return `/${locale}/admin${path}`;
}

/** Whether a user can open the admin panel at all (any staff permission). */
export function isStaff(permissions: readonly string[] | undefined): boolean {
  return (permissions?.length ?? 0) > 0;
}
