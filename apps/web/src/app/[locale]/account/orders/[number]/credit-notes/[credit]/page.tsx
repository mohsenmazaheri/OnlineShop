import Link from "next/link";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { CreditNoteDocument } from "@/components/orders/CreditNoteDocument";
import { PrintButton } from "@/components/orders/PrintButton";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getMyCreditNote } from "@/lib/account/session";
import { getDictionary } from "@/lib/i18n/dictionaries";
import { wholeNumber } from "@/lib/orders/format";
import { loadStore } from "@/lib/store/load";

export async function generateMetadata({ params }: PageProps<"/[locale]/account/orders/[number]/credit-notes/[credit]">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.orders.creditNoteTitle);
}

type Params = PageProps<"/[locale]/account/orders/[number]/credit-notes/[credit]">["params"];

/** A credit note of one of the customer's own orders, ready to print (the numbers are read inside Suspense). */
async function CreditNote({ params }: { params: Params }) {
  const { locale: raw, number: rawNumber, credit: rawCredit } = await params;
  const locale = routeLocale(raw);
  const number = wholeNumber(rawNumber);
  const credit = wholeNumber(rawCredit);
  if (number === null || credit === null) notFound();
  const [dict, note, store] = await Promise.all([getDictionary(locale), getMyCreditNote(number, credit), loadStore()]);
  const back = `/${locale}/account/orders/${number}`;
  return (
    <>
      <div className="flex flex-wrap items-center justify-between gap-3 print:hidden">
        <Link href={back} className="text-sm text-primary hover:underline">
          {dict.orders.backToOrder}
        </Link>
        {note && <PrintButton label={dict.orders.invoicePrint} />}
      </div>
      {note ? <CreditNoteDocument note={note} locale={locale} shopName={store.name} texts={dict.orders} /> : <p className="text-muted">{dict.orders.noCreditNote}</p>}
    </>
  );
}

export default function CreditNotePage({ params }: PageProps<"/[locale]/account/orders/[number]/credit-notes/[credit]">) {
  return (
    <main className="mx-auto flex w-full max-w-4xl flex-1 flex-col gap-4 px-4 py-8 print:p-0">
      <Suspense fallback={<p role="status">…</p>}>
        <CreditNote params={params} />
      </Suspense>
    </main>
  );
}
