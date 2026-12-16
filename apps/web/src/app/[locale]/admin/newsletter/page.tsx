import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { ListFilterForm, SubscriberList } from "@/components/admin/MessagesAdmin";
import { buttonClass } from "@/components/ui/Button";
import { requirePermission } from "@/lib/admin/access";
import { languageNames } from "@/lib/admin/language-names";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getSubscribers } from "@/lib/account/session";
import { getDictionary } from "@/lib/i18n/dictionaries";
import { listSearch, newsletterStatuses, readListFilters } from "@/lib/messages/messages";
import { loadStore } from "@/lib/store/load";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/newsletter">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.messages.admin.newsletterTitle);
}

type Props = PageProps<"/[locale]/admin/newsletter">;

/** Newsletter addresses (customers.view) and the CSV of confirmed ones for an external mailing tool. */
async function Newsletter({ params, searchParams }: Props) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  const t = dict.messages.admin;
  const user = await requirePermission(locale, "customers.view", `/${locale}/admin/newsletter`);
  const { filters, page } = readListFilters(await searchParams, newsletterStatuses);
  const [list, store] = await Promise.all([getSubscribers(listSearch(filters, page)), loadStore()]);

  return (
    <AdminShell locale={locale} texts={dict.admin} current="newsletter" permissions={user.permissions}>
      <p className="text-sm text-muted">{t.newsletterIntro}</p>
      <div>
        {/* A plain download through the proxy: the session cookie goes with it. */}
        <a href="/api/v1/admin/newsletter/export.csv" download className={buttonClass("secondary")}>
          {t.newsletterExport}
        </a>
      </div>
      {list ? (
        <>
          <ListFilterForm statuses={newsletterStatuses} labels={t.newsletterStatuses} filters={filters} all={t.newsletterAll} search={t.newsletterSearch} show={t.inboxFilter} />
          <AdminCard title={t.newsletterTitle} id="subscribers">
            <SubscriberList
              locale={locale}
              texts={dict.messages}
              page={list}
              filters={filters}
              canManage={user.permissions.includes("customers.manage")}
              languageNames={languageNames(store.locales)}
            />
          </AdminCard>
        </>
      ) : (
        <FormAlert kind="error">{dict.messages.errors.generic}</FormAlert>
      )}
    </AdminShell>
  );
}

export default function NewsletterAdminPage(props: Props) {
  return (
    <Suspense fallback={<p role="status" className="p-6">…</p>}>
      <Newsletter {...props} />
    </Suspense>
  );
}
