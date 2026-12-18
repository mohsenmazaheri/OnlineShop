import Link from "next/link";
import { Suspense } from "react";
import { CreditNoteDocument } from "@/components/orders/CreditNoteDocument";
import { PrintButton } from "@/components/orders/PrintButton";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getAdminCreditNote } from "@/lib/account/session";
import { getDictionary } from "@/lib/i18n/dictionaries";
import { wholeNumber } from "@/lib/orders/format";
import { loadStore } from "@/lib/store/load";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/orders/[number]/credit-notes/[credit]">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.orders.creditNoteTitle);
}

type Params = PageProps<"/[locale]/admin/orders/[number]/credit-notes/[credit]">["params"];

/** An order's credit note for staff (orders.view), outside the admin frame so it prints alone. */
async function AdminCreditNote({ params }: { params: Params }) {
  const { locale: raw, number: rawNumber, credit: rawCredit } = await params;
  const locale = routeLocale(raw);
  await requirePermission(locale, "orders.view", `/${locale}/admin/orders/${rawNumber}/credit-notes/${rawCredit}`);
  const number = wholeNumber(rawNumber);
  const credit = wholeNumber(rawCredit);
  const [dict, note, store] = await Promise.all([
    getDictionary(locale),
    number === null || credit === null ? null : getAdminCreditNote(number, credit),
    loadStore(),
  ]);
  const back = `/${locale}/admin/orders/${rawNumber}`;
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

export default function AdminCreditNotePage({ params }: PageProps<"/[locale]/admin/orders/[number]/credit-notes/[credit]">) {
  return (
    <main className="mx-auto flex w-full max-w-4xl flex-1 flex-col gap-4 px-4 py-8 print:p-0">
      <Suspense fallback={<p role="status">…</p>}>
        <AdminCreditNote params={params} />
      </Suspense>
    </main>
  );
}
