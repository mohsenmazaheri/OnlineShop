import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { ContactInbox, ListFilterForm } from "@/components/admin/MessagesAdmin";
import { requirePermission } from "@/lib/admin/access";
import { format } from "@/lib/account/digits";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getContactMessages } from "@/lib/account/session";
import { getDictionary } from "@/lib/i18n/dictionaries";
import { formatNumber } from "@/lib/i18n/format-money";
import { contactStatuses, listSearch, readListFilters } from "@/lib/messages/messages";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/messages">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.messages.admin.inboxTitle);
}

type Props = PageProps<"/[locale]/admin/messages">;

/** Contact form messages (customers.view), with status filter, search and paging. */
async function Inbox({ params, searchParams }: Props) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  const t = dict.messages.admin;
  const user = await requirePermission(locale, "customers.view", `/${locale}/admin/messages`);
  const { filters, page } = readListFilters(await searchParams, contactStatuses);
  const list = await getContactMessages(listSearch(filters, page));

  return (
    <AdminShell locale={locale} texts={dict.admin} current="messages" permissions={user.permissions}>
      <p className="text-sm text-muted">{t.inboxIntro}</p>
      {list ? (
        <>
          <ListFilterForm statuses={contactStatuses} labels={t.statuses} filters={filters} all={t.inboxAll} search={t.inboxSearch} show={t.inboxFilter} />
          <AdminCard title={list.newCount > 0 ? `${t.inboxTitle} · ${format(t.inboxNew, { count: formatNumber(list.newCount, locale) })}` : t.inboxTitle} id="inbox">
            <ContactInbox locale={locale} texts={dict.messages} page={list} filters={filters} />
          </AdminCard>
        </>
      ) : (
        <FormAlert kind="error">{dict.messages.errors.generic}</FormAlert>
      )}
    </AdminShell>
  );
}

export default function MessagesPage(props: Props) {
  return (
    <Suspense fallback={<p role="status" className="p-6">…</p>}>
      <Inbox {...props} />
    </Suspense>
  );
}
