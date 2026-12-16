import Link from "next/link";
import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminShell } from "@/components/admin/AdminShell";
import { AnalyticsTabs } from "@/components/admin/AnalyticsTabs";
import { SearchTermsView } from "@/components/admin/MarketingReports";
import { requirePermission } from "@/lib/admin/access";
import { adminHref } from "@/lib/admin/sections";
import { searchQuery } from "@/lib/admin/analytics";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getSearchTermsReport } from "@/lib/account/session";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";
import { nativeLanguageName } from "@/lib/i18n/display-names";
import { loadStore } from "@/lib/store/load";

type Props = PageProps<"/[locale]/admin/analytics/search">;

export async function generateMetadata({ params }: Props) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.searchTitle);
}

/** What customers search for (reports.view), for one language or all. */
async function Search({ locale, texts, searchParams }: { locale: Locale; texts: Dictionary["admin"]; searchParams: Props["searchParams"] }) {
  const user = await requirePermission(locale, "reports.view", `/${locale}/admin/analytics/search`);
  const store = await loadStore();
  const query = searchQuery((await searchParams).language, store.locales);
  const current = query ? query.slice("?locale=".length) : null;
  const report = await getSearchTermsReport(query);
  const base = adminHref(locale, "/analytics/search");
  const choices = [{ code: null as string | null, label: texts.searchAll }, ...store.locales.map((l) => ({ code: l as string | null, label: nativeLanguageName(l) }))];

  return (
    <AdminShell locale={locale} texts={texts} current="analytics" permissions={user.permissions}>
      <AnalyticsTabs locale={locale} texts={texts} current="search" />
      <p className="text-sm text-muted">{texts.searchIntro}</p>
      {store.locales.length > 1 && (
        <nav aria-label={texts.searchLanguage} className="flex flex-wrap gap-3 text-sm">
          {choices.map((c) => (
            <Link key={c.code ?? "all"} href={c.code ? `${base}?language=${c.code}` : base} aria-current={c.code === current ? "page" : undefined}
              className="text-muted hover:text-primary aria-[current=page]:font-bold aria-[current=page]:text-foreground">
              {c.label}
            </Link>
          ))}
        </nav>
      )}
      {report ? <SearchTermsView locale={locale} texts={texts} report={report} /> : <FormAlert kind="error">{texts.analyticsFailed}</FormAlert>}
    </AdminShell>
  );
}

export default async function SearchTermsPage({ params, searchParams }: Props) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <Suspense fallback={<p role="status" className="p-6">{dict.account.working}</p>}>
      <Search locale={locale} texts={dict.admin} searchParams={searchParams} />
    </Suspense>
  );
}
