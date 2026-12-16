import Link from "next/link";
import { locale as rootLocale } from "next/root-params";
import { Suspense } from "react";
import { NotFoundBeacon } from "@/components/analytics/NotFoundBeacon";
import { isLocale } from "@/lib/i18n/config";
import { getDictionary } from "@/lib/i18n/dictionaries";
import { loadStore } from "@/lib/store/load";

/** In the address's language (the root parameter), else the shop's default one. */
async function NotFoundContent() {
  const store = await loadStore();
  const requested = await rootLocale();
  const locale = requested && isLocale(requested) ? requested : store.defaultLocale;
  const dict = await getDictionary(locale);
  return (
    <>
      <h1 className="text-xl font-bold">{dict.notFound.title}</h1>
      <Link href={`/${locale}`} className="text-primary underline">
        {dict.notFound.home}
      </Link>
    </>
  );
}

export default function NotFound() {
  return (
    <main className="mx-auto flex max-w-md flex-1 flex-col items-center justify-center gap-3 px-4 text-center">
      <Suspense fallback={null}>
        <NotFoundContent />
      </Suspense>
      <NotFoundBeacon />
    </main>
  );
}
