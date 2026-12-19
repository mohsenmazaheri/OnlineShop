import Image from "next/image";
import type { ReactNode } from "react";
import Link from "next/link";
import type { OrderView } from "@/lib/account/session";
import { productPath } from "@/lib/catalog/product-path";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { regionName } from "@/lib/i18n/display-names";
import { fillText } from "@/lib/i18n/fill";
import { formatDate } from "@/lib/i18n/format-date";
import { joinParts } from "@/lib/i18n/format-list";
import { formatMoney, formatNumber } from "@/lib/i18n/format-money";
import { imageVariant } from "@/lib/media/image";
import { splitHistory } from "@/lib/messages/messages";
import { formatOrderNumber, historyText, statusTint } from "@/lib/orders/format";
import { gatewayLabel } from "@/lib/payments/client";

type Texts = Dictionary["orders"];

type Props = {
  order: OrderView;
  locale: string;
  texts: Texts;
  /** Staff see internal notes and who acted. */
  staff?: boolean;
  /** The invoice page of this view (customer, guest link or staff); shown once the order is paid. */
  invoiceHref?: string;
  /** The page of a credit note of this order in the same view. */
  creditNoteHref?: (credit: number) => string;
  /** The customer's return form, shown under the lines while a return may be asked for. */
  returnForm?: ReactNode;
  /** The messages between the customer and the shop, with the form to write one (left out where nobody may write). */
  conversation?: { texts: Dictionary["messages"]; form?: ReactNode };
};

type ConversationProps = { entries: OrderView["history"]; locale: string; staff: boolean; texts: Dictionary["messages"]; form?: ReactNode };

/** The conversation on an order, oldest first; the shop's messages on the other side. */
function OrderConversation({ entries, locale, staff, texts, form }: ConversationProps) {
  const author = (fromShop: boolean) => (fromShop ? texts.orderMessageFromShop : staff ? texts.orderMessageFromCustomer : texts.orderMessageYou);
  return (
    <section className="flex flex-col gap-3 rounded-2xl border border-border bg-surface p-4" aria-labelledby="order-messages">
      <h2 id="order-messages" className="font-bold">
        {texts.orderMessagesTitle}
      </h2>
      {entries.length === 0 ? (
        <p className="text-sm text-muted">{staff ? texts.orderMessagesEmptyStaff : texts.orderMessagesEmpty}</p>
      ) : (
        <ol className="flex flex-col gap-2">
          {entries.map((entry, index) => {
            const fromShop = entry.kind === "StaffMessage";
            return (
              <li key={index} className={`flex max-w-[85%] flex-col gap-0.5 rounded-2xl px-3 py-2 text-sm ${fromShop ? "self-end bg-primary/10" : "self-start bg-surface-muted"}`}>
                <span className="text-xs font-bold">{author(fromShop)}</span>
                <span dir="auto" className="whitespace-pre-line">
                  {entry.text}
                </span>
                <span className="text-xs text-muted">{formatDate(entry.atUtc, locale, true)}</span>
              </li>
            );
          })}
        </ol>
      )}
      {form}
    </section>
  );
}

/** A status as a small coloured label. */
export function OrderStatusBadge({ status, texts }: { status: OrderView["status"]; texts: Texts }) {
  return <span className={`${statusTint(status)} rounded-full px-2.5 py-0.5 text-xs font-bold`}>{texts.status[status]}</span>;
}

/**
 * One order: status, lines, amounts, delivery and the history. Server-rendered and presentation only; the pages load
 * the order (the customer's own, a guest's signed link, or any for staff).
 */
export function OrderDetails({ order, locale, texts, staff = false, invoiceHref, creditNoteHref, returnForm, conversation }: Props) {
  const { messages, events } = splitHistory(order.history);
  // A shop-defined currency (IRT) is written with the symbol the shop gave it ("تومان").
  const money = (amount: number) => formatMoney(amount, order.currency, locale, { symbol: order.currencySymbol });
  const section = "flex flex-col gap-3 rounded-2xl border border-border bg-surface p-4";
  const address = order.address;
  return (
    <div className="grid gap-4 lg:grid-cols-3">
      <div className="flex flex-col gap-4 lg:col-span-2">
        <section className={section} aria-labelledby="order-lines">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h2 id="order-lines" className="font-bold">
              {texts.linesTitle}
            </h2>
            <span className="text-xs text-muted">{texts.placedOn.replace("{date}", formatDate(order.orderedUtc, locale, true))}</span>
          </div>
          <ul className="flex flex-col divide-y divide-border">
            {order.lines.map((line) => (
              <li key={`${line.sku}-${line.number}`} className="flex items-center gap-3 py-3">
                <span className="relative block h-14 w-14 shrink-0 overflow-hidden rounded-xl bg-surface-muted">
                  {line.imageUrl && <Image src={imageVariant(line.imageUrl, 300)} alt="" width={56} height={56} unoptimized className="h-full w-full object-cover" />}
                </span>
                <span className="flex min-w-0 flex-1 flex-col gap-0.5 text-sm">
                  <Link href={productPath(locale, line.number, "")} className="line-clamp-2 font-medium hover:text-primary">
                    {line.name}
                  </Link>
                  <span className="text-xs text-muted">
                    {[line.variantLabel, `${texts.sku}: ${line.sku}`, `× ${formatNumber(line.quantity, locale)}`].filter(Boolean).join(" · ")}
                  </span>
                </span>
                <span className="shrink-0 text-sm font-bold">{money(line.lineTotal)}</span>
              </li>
            ))}
          </ul>
        </section>

        {returnForm}

        {(order.returns.length > 0 || order.refunds.length > 0) && (
          <section className={section} aria-labelledby="order-returns">
            <h2 id="order-returns" className="font-bold">
              {texts.returnsTitle}
            </h2>
            {order.returns.map((r) => (
              <div key={r.id} className="flex flex-col gap-1 rounded-xl border border-border p-3 text-sm">
                <p className="flex flex-wrap items-center justify-between gap-2">
                  <span className="font-bold">R-{formatNumber(r.number, locale)}</span>
                  <span className="rounded-full bg-surface-muted px-2.5 py-0.5 text-xs font-bold">{texts.returnStatus[r.status]}</span>
                </p>
                <p className="text-xs text-muted">
                  {r.lines.map((l) => `${l.name}${l.variantLabel ? ` (${l.variantLabel})` : ""} × ${formatNumber(l.quantity, locale)}`).join(" · ")}
                </p>
                <p>
                  <span className="text-muted">{texts.returnReasonLabel}: </span>
                  {r.reason}
                </p>
                {r.answer && (
                  <p>
                    <span className="text-muted">{texts.returnAnswerLabel}: </span>
                    {r.answer}
                  </p>
                )}
                {staff && r.status !== "Rejected" && <p className="text-xs text-muted">{texts.returnSuggested.replace("{amount}", money(r.suggestedRefund))}</p>}
              </div>
            ))}
            {order.refunds.map((refund, index) => (
              <p key={index} className="flex flex-wrap justify-between gap-2 text-sm">
                <span>
                  {texts.refundLine.replace("{method}", refund.method)}
                  {refund.returnNumber !== null && ` · R-${formatNumber(refund.returnNumber, locale)}`}
                  <span className="block text-xs text-muted">
                    {formatDate(refund.atUtc, locale, true)}
                    {staff && refund.note && ` · ${refund.note}`}
                  </span>
                  {refund.creditNote != null && creditNoteHref && (
                    <a href={creditNoteHref(refund.creditNote)} className="block text-xs font-medium text-primary hover:underline">
                      {fillText(texts.creditNoteLink, { number: formatOrderNumber(refund.creditNote, locale) }, locale)}
                    </a>
                  )}
                </span>
                <span className="font-bold">{money(refund.amount)}</span>
              </p>
            ))}
          </section>
        )}

        {order.payments.length > 0 && (
          <section className={section} aria-labelledby="order-payments">
            <h2 id="order-payments" className="font-bold">
              {texts.paymentsTitle}
            </h2>
            {order.payments.map((p, index) => (
              <p key={index} className="flex flex-wrap justify-between gap-2 text-sm">
                <span>
                  {gatewayLabel({ key: p.gateway, name: p.gatewayName }, texts.gateways as Record<string, string>)} · {texts.paymentStatus[p.status]}
                  <span className="block text-xs text-muted">
                    {formatDate(p.startedUtc, locale, true)}
                    {p.transactionId && (
                      <>
                        {` · ${texts.paymentReference}: `}
                        <span dir="ltr">{p.transactionId}</span>
                      </>
                    )}
                    {p.cardMask && (
                      <>
                        {" · "}
                        <span dir="ltr">{p.cardMask}</span>
                      </>
                    )}
                    {staff && p.failure && ` · ${p.failure}`}
                  </span>
                </span>
                <span className="font-bold">{p.currency === order.currency ? money(p.amount) : formatMoney(p.amount, p.currency, locale)}</span>
              </p>
            ))}
          </section>
        )}

        {conversation && <OrderConversation entries={messages} locale={locale} staff={staff} texts={conversation.texts} form={conversation.form} />}

        <section className={section} aria-labelledby="order-history">
          <h2 id="order-history" className="font-bold">
            {texts.historyTitle}
          </h2>
          <ol className="flex flex-col gap-3 border-s-2 border-border ps-4">
            {events.map((entry, index) => (
              <li key={index} className="relative flex flex-col gap-0.5 text-sm">
                <span aria-hidden className="absolute -start-[1.4rem] top-1.5 h-2.5 w-2.5 rounded-full bg-primary" />
                <span className={entry.isInternal ? "text-muted italic" : "font-medium"}>
                  {historyText(entry, texts, money)}
                  {staff && entry.isInternal && <span className="ms-2 rounded bg-surface-muted px-1.5 text-xs not-italic">{texts.internal}</span>}
                </span>
                <span className="text-xs text-muted">
                  {formatDate(entry.atUtc, locale, true)}
                  {staff && entry.byStaff && ` · ${texts.byStaff}`}
                </span>
              </li>
            ))}
          </ol>
        </section>
      </div>

      <div className="flex flex-col gap-4">
        <section className={section} aria-labelledby="order-summary">
          <h2 id="order-summary" className="font-bold">
            {texts.summaryTitle}
          </h2>
          <dl className="flex flex-col gap-1.5 text-sm">
            <div className="flex justify-between">
              <dt className="text-muted">{texts.subtotal}</dt>
              <dd>{money(order.subtotal)}</dd>
            </div>
            {order.discount > 0 && (
              <div className="flex justify-between text-success">
                <dt>{order.discountCode ? texts.discountCode.replace("{code}", order.discountCode) : texts.discount}</dt>
                <dd>−{money(order.discount)}</dd>
              </div>
            )}
            <div className="flex justify-between">
              <dt className="text-muted">{texts.shipping}</dt>
              <dd>{order.shipping === 0 ? texts.free : money(order.shipping)}</dd>
            </div>
            {order.taxRate > 0 && !order.pricesIncludeTax && (
              <div className="flex justify-between">
                <dt className="text-muted">{texts.taxAdded.replace("{rate}", formatNumber(order.taxRate, locale))}</dt>
                <dd>{money(order.tax)}</dd>
              </div>
            )}
            {/* The included-tax note belongs to the total (a <dl> holds only dt/dd groups). */}
            <div className="flex flex-wrap justify-between gap-y-1.5 border-t border-border pt-2 text-base font-bold">
              <dt>{texts.total}</dt>
              <dd>{money(order.total)}</dd>
              {order.taxRate > 0 && order.pricesIncludeTax && (
                <dd className="w-full text-xs font-normal text-muted">
                  {texts.taxIncluded.replace("{amount}", money(order.tax)).replace("{rate}", formatNumber(order.taxRate, locale))}
                </dd>
              )}
            </div>
            {order.refundedTotal > 0 && (
              <div className="flex justify-between text-sm">
                <dt className="text-muted">{texts.refunded}</dt>
                <dd>−{money(order.refundedTotal)}</dd>
              </div>
            )}
          </dl>
          {order.invoice && invoiceHref && (
            <a href={invoiceHref} className="text-sm font-medium text-primary hover:underline">
              {texts.invoiceLink.replace("{number}", formatOrderNumber(order.invoice.number, locale))}
            </a>
          )}
          {order.paymentDueUtc && <p className="rounded-xl bg-surface-muted p-3 text-xs">{texts.awaitingPayment.replace("{time}", formatDate(order.paymentDueUtc, locale, true))}</p>}
        </section>

        <section className={section} aria-labelledby="order-delivery">
          <h2 id="order-delivery" className="font-bold">
            {texts.deliveryTitle}
          </h2>
          <p className="text-sm font-medium">{order.isPickup ? texts.pickup : order.shippingMethodName}</p>
          <p className="text-sm">
            {order.recipientName}
            <span className="block text-muted" dir="ltr">
              {order.phoneNumber}
            </span>
            {staff && order.email && (
              <span className="block text-muted" dir="ltr">
                {order.email}
              </span>
            )}
          </p>
          {address && (
            <p className="text-sm text-muted">
              {joinParts([address.line1, address.line2, address.city, address.region, address.postalCode, address.countryCode ? regionName(address.countryCode, locale) : null], locale)}
            </p>
          )}
          {order.trackingCode && (
            <p className="rounded-xl bg-surface-muted p-3 text-sm">
              {texts.tracking}: <span className="font-bold">{order.trackingCarrier}</span>{" "}
              <span dir="ltr" className="font-mono">
                {order.trackingCode}
              </span>
            </p>
          )}
          {order.note && (
            <p className="text-sm">
              <span className="text-muted">{texts.customerNote}: </span>
              {order.note}
            </p>
          )}
        </section>
      </div>
    </div>
  );
}
