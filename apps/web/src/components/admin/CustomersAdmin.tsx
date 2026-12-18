import Link from "next/link";
import type { ErrorTexts } from "@/lib/account/problems";
import type { CustomerDetails, CustomerListPage } from "@/lib/account/session";
import { joinParts } from "@/lib/i18n/format-list";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { fillText } from "@/lib/i18n/fill";
import { formatDate } from "@/lib/i18n/format-date";
import { formatMoney } from "@/lib/i18n/format-money";
import type { ListFilters } from "@/lib/messages/messages";
import { formatOrderNumber } from "@/lib/orders/format";
import { OrderStatusBadge } from "@/components/orders/OrderDetails";
import { TableScroll } from "@/components/ui/TableScroll";
import { Pager } from "./MessagesAdmin";
import { CustomerSuspendButton } from "./CustomerActions";

type Texts = Dictionary["admin"];

/** Search by name, email or mobile (a GET form: works without JavaScript). */
export function CustomerSearchForm({ texts, q }: { texts: Texts; q: string }) {
  return (
    <form method="get" className="flex flex-wrap items-end gap-2">
      <input name="q" defaultValue={q} placeholder={texts.customersSearch} aria-label={texts.customersSearch} className="h-11 min-w-48 flex-1 rounded-xl border border-border bg-surface px-3 text-sm" />
      <button type="submit" className="h-11 rounded-xl border border-border px-4 text-sm font-semibold hover:bg-surface-muted">
        {texts.customersFind}
      </button>
    </form>
  );
}

/** Customer accounts, the newest first, each linking to its page. */
export function CustomerList({ locale, texts, paging, page, filters }: {
  locale: string;
  texts: Texts;
  paging: Dictionary["messages"]["admin"];
  page: CustomerListPage;
  filters: ListFilters<string>;
}) {
  if (page.items.length === 0) return <p className="text-sm text-muted">{texts.customersEmpty}</p>;
  return (
    <div className="flex flex-col gap-3">
      <ul className="flex flex-col divide-y divide-border">
        {page.items.map((c) => (
          <li key={c.id}>
            <Link href={`/${locale}/admin/customers/${c.id}`} className="flex flex-wrap items-center gap-x-3 gap-y-1 py-3 hover:bg-surface-muted">
              <span className="min-w-0 flex-1 truncate font-semibold">{c.name ?? c.email ?? c.phoneNumber}</span>
              {c.suspended && <span className="rounded bg-surface-muted px-1.5 text-xs">{texts.customersSuspended}</span>}
              <span className="w-full text-xs text-muted sm:w-auto">
                {[c.email, c.phoneNumber].filter(Boolean).map((v, i) => (
                  <bdi key={i} dir="ltr" className="me-2">
                    {v}
                  </bdi>
                ))}
                {fillText(texts.customersOrders, { count: c.orders }, locale)} · {formatDate(c.createdUtc, locale)}
              </span>
            </Link>
          </li>
        ))}
      </ul>
      <Pager texts={paging} locale={locale} path={`/${locale}/admin/customers`} filters={filters} page={page.page} total={page.total} pageSize={page.pageSize} />
    </div>
  );
}

/** One customer: contact details, newest orders, saved addresses and (customers.manage) suspension. */
export function CustomerView({ locale, texts, orderTexts, customer, canManage }: {
  locale: string;
  texts: Texts;
  orderTexts: Dictionary["orders"];
  customer: CustomerDetails;
  canManage: boolean;
}) {
  const unconfirmed = (confirmed: boolean) => (confirmed ? null : <span className="ms-2 text-xs text-muted">({texts.customersNotConfirmed})</span>);
  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center gap-3">
        <h2 className="text-lg font-extrabold">{customer.name ?? customer.email ?? customer.phoneNumber}</h2>
        {customer.suspended && <span className="rounded bg-surface-muted px-2 py-0.5 text-xs">{texts.customersSuspended}</span>}
      </div>
      <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
        <dt className="text-muted">{texts.customersContact}</dt>
        <dd className="flex flex-col">
          {customer.email && (
            <span>
              <bdi dir="ltr">{customer.email}</bdi>
              {unconfirmed(customer.emailConfirmed)}
            </span>
          )}
          {customer.phoneNumber && (
            <span>
              <bdi dir="ltr">{customer.phoneNumber}</bdi>
              {unconfirmed(customer.phoneNumberConfirmed)}
            </span>
          )}
        </dd>
        <dt className="text-muted">{texts.customersJoined}</dt>
        <dd>{formatDate(customer.createdUtc, locale)}</dd>
      </dl>
      {canManage && (
        <div className="flex flex-col gap-1">
          {customer.suspended && <p className="text-sm text-muted">{texts.customersSuspendedNote}</p>}
          <CustomerSuspendButton
            id={customer.id}
            suspend={!customer.suspended}
            label={customer.suspended ? texts.customersReactivate : texts.customersSuspend}
            confirmText={texts.customersConfirmSuspend}
            errors={{ ...texts.errors, ...texts.customerErrors } as ErrorTexts}
          />
        </div>
      )}

      <section aria-labelledby="customer-orders" className="flex flex-col gap-2">
        <h3 id="customer-orders" className="font-bold">
          {texts.customersOrdersTitle}
        </h3>
        {customer.orders.length === 0 ? (
          <p className="text-sm text-muted">{texts.customersNoOrders}</p>
        ) : (
          <TableScroll label={texts.customersOrdersTitle}>
            <table className="w-full text-sm">
              <tbody className="divide-y divide-border">
                {customer.orders.map((o) => (
                  <tr key={o.number}>
                    <td className="py-2 pe-3">
                      <Link href={`/${locale}/admin/orders/${o.number}`} className="font-semibold text-primary hover:underline">
                        {fillText(orderTexts.orderNumber, { number: formatOrderNumber(o.number, locale) }, locale)}
                      </Link>
                    </td>
                    <td className="py-2 pe-3">
                      <OrderStatusBadge status={o.status} texts={orderTexts} />
                    </td>
                    <td className="py-2 pe-3">{formatMoney(o.total, o.currency, locale, { symbol: o.currencySymbol })}</td>
                    <td className="py-2 text-muted">{formatDate(o.createdUtc, locale)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </TableScroll>
        )}
        {customer.orderCount > customer.orders.length && (
          <p className="text-xs text-muted">{fillText(texts.customersOrdersMore, { shown: customer.orders.length, count: customer.orderCount }, locale)}</p>
        )}
      </section>

      <section aria-labelledby="customer-addresses" className="flex flex-col gap-2">
        <h3 id="customer-addresses" className="font-bold">
          {texts.customersAddresses}
        </h3>
        {customer.addresses.length === 0 ? (
          <p className="text-sm text-muted">{texts.customersNoAddresses}</p>
        ) : (
          <ul className="flex flex-col gap-2 text-sm">
            {customer.addresses.map((a) => (
              <li key={a.id} className="rounded-xl border border-border p-3">
                <p className="font-semibold">
                  {a.recipientName} · <bdi dir="ltr">{a.phoneNumber}</bdi>
                </p>
                <p className="text-muted">{joinParts([a.line1, a.line2, a.city, a.region, a.postalCode, a.countryCode], locale)}</p>
              </li>
            ))}
          </ul>
        )}
      </section>
    </div>
  );
}
