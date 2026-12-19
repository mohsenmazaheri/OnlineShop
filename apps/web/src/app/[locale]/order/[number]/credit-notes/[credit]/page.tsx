import type { Metadata } from "next";
import Link from "next/link";
import { connection } from "next/server";
import { Suspense } from "react";
import { CreditNoteDocument } from "@/components/orders/CreditNoteDocument";
import { PrintButton } from "@/components/orders/PrintButton";
import { routeLocale } from "@/lib/account/page-helpers";
import { getCreditNoteByLink } from "@/lib/orders/server";
import { getDictionary } from "@/lib/i18n/dictionaries";
import { wholeNumber } from "@/lib/orders/format";
import { loadStore } from "@/lib/store/load";

// A guest's credit note through the order's signed link: private, never indexed, the key never sent on.
export async function generateMetadata({ params }: PageProps<"/[locale]/order/[number]/credit-notes/[credit]">): Promise<Metadata> {
  const dict = await getDictionary(routeLocale((await params).locale));
  return { title: dict.orders.creditNoteTitle, robots: { index: false, follow: false }, referrer: "no-referrer" };
}

type Props = PageProps<"/[locale]/order/[number]/credit-notes/[credit]">;

/** A guest's credit note through the order's link. */
async function GuestCreditNote({ params, searchParams }: Props) {
  await connection();
  const { locale: raw, number: rawNumber, credit: rawCredit } = await params;
  const locale = routeLocale(raw);
  const key = (await searchParams).key;
  const number = wholeNumber(rawNumber);
  const credit = wholeNumber(rawCredit);
  const [dict, store] = await Promise.all([getDictionary(locale), loadStore()]);
  const note = number !== null && credit !== null && typeof key === "string" ? await getCreditNoteByLink(number, credit, key) : null;
  const back = number !== null && typeof key === "string" ? `/${locale}/order/${number}?key=${encodeURIComponent(key)}` : null;
  return (
    <>
      {back && (
        <div className="flex flex-wrap items-center justify-between gap-3 print:hidden">
          <Link href={back} className="text-sm text-primary hover:underline">
            {dict.orders.backToOrder}
          </Link>
          {note && <PrintButton label={dict.orders.invoicePrint} />}
        </div>
      )}
      {note ? <CreditNoteDocument note={note} locale={locale} shopName={store.name} texts={dict.orders} /> : <p className="text-muted">{dict.orders.noCreditNote}</p>}
    </>
  );
}

export default function GuestCreditNotePage({ params, searchParams }: Props) {
  return (
    <main className="mx-auto flex w-full max-w-4xl flex-1 flex-col gap-4 px-4 py-8 print:p-0">
      <Suspense fallback={<p role="status">…</p>}>
        <GuestCreditNote params={params} searchParams={searchParams} />
      </Suspense>
    </main>
  );
}
