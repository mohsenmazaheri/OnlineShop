import Link from "next/link";
import { notFound, redirect } from "next/navigation";
import { Suspense } from "react";
import { OrderDetails, OrderStatusBadge } from "@/components/orders/OrderDetails";
import { PayButton } from "@/components/orders/PayButton";
import { PaymentNotice } from "@/components/orders/PaymentNotice";
import { OrderMessageForm } from "@/components/messages/OrderMessageForm";
import { ReturnRequestForm } from "@/components/orders/ReturnRequestForm";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getCurrentUser, getMyOrder } from "@/lib/account/session";
import { formatOrderNumber } from "@/lib/orders/format";
import { getDictionary } from "@/lib/i18n/dictionaries";
import { paymentOutcome } from "@/lib/payments/client";
import { getPaymentGateways } from "@/lib/payments/server";

export async function generateMetadata({ params }: PageProps<"/[locale]/account/orders/[number]">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.orders.title);
}

type Props = PageProps<"/[locale]/account/orders/[number]">;

/** One of the customer's own orders (another customer's number is "not found"); the number is read inside Suspense. */
async function Order({ params, searchParams }: Pick<Props, "params" | "searchParams">) {
  const { locale: raw, number: rawNumber } = await params;
  const locale = routeLocale(raw);
  const dict = await getDictionary(locale);
  const number = /^\d{1,15}$/.test(rawNumber) ? Number(rawNumber) : null;
  if (number === null) notFound();
  const order = await getMyOrder(number);
  if (!order && !(await getCurrentUser())) redirect(`/${locale}/account/login?returnUrl=${encodeURIComponent(`/${locale}/account/orders/${number}`)}`);
  const outcome = paymentOutcome((await searchParams).payment);
  const gateways = order?.actions.canPay ? await getPaymentGateways(order.currency) : [];
  return (
    <>
      <Link href={`/${locale}/account/orders`} className="text-sm text-primary hover:underline">
        {dict.orders.backToOrders}
      </Link>
      {order ? (
        <div className="flex flex-col gap-4">
          <div className="flex flex-wrap items-center gap-3">
            <h1 className="text-xl font-extrabold">{dict.orders.orderNumber.replace("{number}", formatOrderNumber(order.number, locale))}</h1>
            <OrderStatusBadge status={order.status} texts={dict.orders} />
          </div>
          <PaymentNotice outcome={outcome} texts={dict.orders} />
          <PayButton
            locale={locale}
            endpoint={`/api/v1/account/orders/${order.number}/payments`}
            gateways={gateways}
            texts={dict.orders}
            errors={dict.orders.errors}
            order={{ total: order.total, currency: order.currency }}
          />
          <OrderDetails
            order={order}
            locale={locale}
            texts={dict.orders}
            invoiceHref={`/${locale}/account/orders/${order.number}/invoice`}
            creditNoteHref={(credit) => `/${locale}/account/orders/${order.number}/credit-notes/${credit}`}
            conversation={{
              texts: dict.messages,
              form: (
                <OrderMessageForm
                  endpoint={`/api/v1/account/orders/${order.number}/messages`}
                  label={dict.messages.orderMessageLabel}
                  send={dict.messages.orderMessageSend}
                  errors={dict.orders.errors}
                />
              ),
            }}
            returnForm={
              order.actions.canRequestReturn ? (
                <ReturnRequestForm order={order} locale={locale} endpoint={`/api/v1/account/orders/${order.number}/returns`} texts={dict.orders} errors={dict.orders.errors} />
              ) : null
            }
          />
        </div>
      ) : (
        <p className="text-muted">{dict.orders.notFound}</p>
      )}
    </>
  );
}

export default function OrderPage({ params, searchParams }: Props) {
  return (
    <main className="mx-auto flex w-full max-w-5xl flex-1 flex-col gap-4 px-4 py-8">
      <Suspense fallback={<p role="status">…</p>}>
        <Order params={params} searchParams={searchParams} />
      </Suspense>
    </main>
  );
}
