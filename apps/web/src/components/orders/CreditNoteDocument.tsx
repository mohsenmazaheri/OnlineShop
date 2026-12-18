import type { CreditNoteView } from "@/lib/account/session";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { regionName } from "@/lib/i18n/display-names";
import { fillText } from "@/lib/i18n/fill";
import { formatDate } from "@/lib/i18n/format-date";
import { joinParts } from "@/lib/i18n/format-list";
import { formatMoney, formatNumber } from "@/lib/i18n/format-money";
import { formatOrderNumber } from "@/lib/orders/format";

type Props = {
  note: CreditNoteView;
  locale: string;
  /** The shop's name, for a seller name left empty. */
  shopName: string;
  texts: Dictionary["orders"];
};

/**
 * A credit note as a document: seller, buyer, the invoice it corrects, the returned items (when the refund was for a
 * return) and the amount paid back with its tax. Laid out like the invoice for printing; presentation only.
 */
export function CreditNoteDocument({ note, locale, shopName, texts }: Props) {
  const order = note.order;
  const money = (amount: number) => formatMoney(amount, order.currency, locale, { symbol: order.currencySymbol });
  const address = order.address;
  const buyerAddress = address
    ? joinParts([address.line1, address.line2, address.city, address.region, address.postalCode, address.countryCode ? regionName(address.countryCode, locale) : null], locale)
    : null;
  const invoiceNumber = formatOrderNumber(note.invoiceNumber, locale);
  const cell = "border-b border-border px-2 py-2 text-start print:border-black/30";
  return (
    <article className="mx-auto flex w-full max-w-3xl flex-col gap-6 rounded-2xl border border-border bg-surface p-6 text-sm print:max-w-none print:rounded-none print:border-0 print:p-0 print:text-black">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div className="flex flex-col gap-1">
          <p className="text-lg font-extrabold">{note.sellerName || shopName}</p>
          {note.sellerAddress && <p className="text-muted print:text-black">{note.sellerAddress}</p>}
          {note.sellerTaxNumber && (
            <p className="text-muted print:text-black">
              {texts.invoiceTaxNumber}: <span dir="ltr">{note.sellerTaxNumber}</span>
            </p>
          )}
        </div>
        <dl className="grid grid-cols-[auto_auto] gap-x-4 gap-y-1">
          <dt className="text-muted print:text-black">{texts.creditNoteTitle}</dt>
          <dd className="font-bold">{formatOrderNumber(note.number, locale)}</dd>
          <dt className="text-muted print:text-black">{texts.invoiceDate}</dt>
          <dd>{formatDate(note.issuedUtc, locale)}</dd>
          <dt className="text-muted print:text-black">{texts.creditNoteInvoice}</dt>
          <dd>
            {invoiceNumber} · {formatDate(note.invoiceIssuedUtc, locale)}
          </dd>
          <dt className="text-muted print:text-black">{texts.invoiceOrder}</dt>
          <dd>{formatOrderNumber(order.number, locale)}</dd>
          {note.returnNumber !== null && (
            <>
              <dt className="text-muted print:text-black">{texts.creditNoteReturn}</dt>
              <dd>R-{formatNumber(note.returnNumber, locale)}</dd>
            </>
          )}
        </dl>
      </header>

      <section aria-labelledby="credit-buyer" className="flex flex-col gap-1">
        <h2 id="credit-buyer" className="text-xs font-bold text-muted print:text-black">
          {texts.invoiceBuyer}
        </h2>
        <p className="font-medium">{order.recipientName}</p>
        {buyerAddress && <p>{buyerAddress}</p>}
        <p dir="ltr" className="text-start">
          {[order.phoneNumber, order.email].filter(Boolean).join(" · ")}
        </p>
      </section>

      <p>{fillText(texts.creditNoteText, { invoice: invoiceNumber }, locale)}</p>

      {note.lines.length > 0 && (
        <table className="w-full border-collapse">
          <caption className="pb-2 text-start text-xs font-bold text-muted print:text-black">{texts.creditNoteItems}</caption>
          <thead>
            <tr className="text-xs text-muted print:text-black">
              <th className={cell}>{texts.invoiceItem}</th>
              <th className={cell}>{texts.sku}</th>
              <th className={`${cell} text-end`}>{texts.invoiceQuantity}</th>
              <th className={`${cell} text-end`}>{texts.invoiceUnitPrice}</th>
              <th className={`${cell} text-end`}>{texts.invoiceLineTotal}</th>
            </tr>
          </thead>
          <tbody>
            {note.lines.map((line, index) => (
              <tr key={index}>
                <td className={cell}>
                  {line.name}
                  {line.variantLabel && <span className="block text-xs text-muted print:text-black">{line.variantLabel}</span>}
                </td>
                <td className={cell} dir="ltr">
                  {line.sku}
                </td>
                <td className={`${cell} text-end`}>{formatNumber(line.quantity, locale)}</td>
                <td className={`${cell} text-end`}>{money(line.unitPrice)}</td>
                <td className={`${cell} text-end`}>{money(line.lineTotal)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      <dl className="ms-auto flex w-full max-w-xs flex-col gap-1.5">
        {note.tax > 0 && (
          <>
            <div className="flex justify-between">
              <dt>{texts.creditNoteNet}</dt>
              <dd>{money(note.amount - note.tax)}</dd>
            </div>
            <div className="flex justify-between">
              <dt>{fillText(texts.invoiceTaxIncluded, { rate: order.taxRate }, locale)}</dt>
              <dd>{money(note.tax)}</dd>
            </div>
          </>
        )}
        <div className="flex justify-between border-t border-border pt-2 text-base font-bold print:border-black">
          <dt>{texts.creditNoteAmount}</dt>
          <dd>{money(note.amount)}</dd>
        </div>
        <div className="flex justify-between text-xs">
          <dt>{texts.creditNoteMethod}</dt>
          <dd>{note.method}</dd>
        </div>
      </dl>
    </article>
  );
}
