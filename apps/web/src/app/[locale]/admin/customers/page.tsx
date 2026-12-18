import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { CustomerList, CustomerSearchForm } from "@/components/admin/CustomersAdmin";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getCustomers } from "@/lib/account/session";
import { getDictionary } from "@/lib/i18n/dictionaries";
import { fillText } from "@/lib/i18n/fill";
import { listSearch, readListFilters } from "@/lib/messages/messages";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/customers">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.navCustomers);
}

type Props = PageProps<"/[locale]/admin/customers">;

/** Customer accounts (customers.view): search by name, email or mobile, newest first, paged. */
async function Customers({ params, searchParams }: Props) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  const t = dict.admin;
  const user = await requirePermission(locale, "customers.view", `/${locale}/admin/customers`);
  const { filters, page } = readListFilters(await searchParams, []);
  const list = await getCustomers(listSearch(filters, page));

  return (
    <AdminShell locale={locale} texts={t} current="customers" permissions={user.permissions}>
      <p className="text-sm text-muted">{t.customersIntro}</p>
      <CustomerSearchForm texts={t} q={filters.q} />
      {list ? (
        <AdminCard title={`${t.navCustomers} · ${fillText("{count}", { count: list.total }, locale)}`} id="customers">
          <CustomerList locale={locale} texts={t} paging={dict.messages.admin} page={list} filters={filters} />
        </AdminCard>
      ) : (
        <FormAlert kind="error">{dict.account.errors.generic}</FormAlert>
      )}
    </AdminShell>
  );
}

export default function CustomersPage(props: Props) {
  return (
    <Suspense fallback={<p role="status" className="p-6">…</p>}>
      <Customers {...props} />
    </Suspense>
  );
}
