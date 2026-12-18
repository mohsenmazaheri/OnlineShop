import Link from "next/link";
import { Suspense } from "react";
import { AdminShell } from "@/components/admin/AdminShell";
import { CustomerView } from "@/components/admin/CustomersAdmin";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getCustomer } from "@/lib/account/session";
import { getDictionary } from "@/lib/i18n/dictionaries";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/customers/[id]">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.navCustomers);
}

type Props = PageProps<"/[locale]/admin/customers/[id]">;

/** One customer (customers.view); suspending needs customers.manage. The id is read inside Suspense. */
async function Customer({ params }: Props) {
  const { locale: raw, id } = await params;
  const locale = routeLocale(raw);
  const dict = await getDictionary(locale);
  const t = dict.admin;
  const user = await requirePermission(locale, "customers.view", `/${locale}/admin/customers/${encodeURIComponent(id)}`);
  const customer = /^[A-Za-z0-9-]{1,64}$/.test(id) ? await getCustomer(id) : null;
  return (
    <AdminShell locale={locale} texts={t} current="customers" permissions={user.permissions}>
      <Link href={`/${locale}/admin/customers`} className="text-sm text-primary hover:underline">
        {t.customersBack}
      </Link>
      {customer ? (
        <CustomerView locale={locale} texts={t} orderTexts={dict.orders} customer={customer} canManage={user.permissions.includes("customers.manage")} />
      ) : (
        <p className="text-muted">{t.customerErrors.not_found}</p>
      )}
    </AdminShell>
  );
}

export default function CustomerPage(props: Props) {
  return (
    <Suspense fallback={<p role="status" className="p-6">…</p>}>
      <Customer {...props} />
    </Suspense>
  );
}
