import Link from "next/link";
import { Suspense } from "react";
import { AdminShell } from "@/components/admin/AdminShell";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { reportKinds } from "@/lib/accounting/reports";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/accounting/reports">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.reportsTitle);
}

/** The accounting reports (accounting.view), each a card with what it shows. */
async function Reports({ locale, texts }: { locale: Locale; texts: Dictionary["admin"] }) {
  const user = await requirePermission(locale, "accounting.view", `/${locale}/admin/accounting/reports`);
  return (
    <AdminShell locale={locale} texts={texts} current="reports" permissions={user.permissions}>
      <p className="text-sm text-muted">{texts.reportsIntro}</p>
      <ul className="grid gap-3 sm:grid-cols-2">
        {reportKinds.map((kind) => (
          <li key={kind}>
            <Link href={`/${locale}/admin/accounting/reports/${kind}`} className="flex h-full flex-col gap-1 rounded-2xl border border-border bg-surface p-4 hover:border-primary">
              <span className="font-bold">{texts.reportNames[kind]}</span>
              <span className="text-sm text-muted">{texts.reportHints[kind]}</span>
            </Link>
          </li>
        ))}
      </ul>
    </AdminShell>
  );
}

export default async function ReportsPage({ params }: PageProps<"/[locale]/admin/accounting/reports">) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <Suspense fallback={<p role="status" className="p-6">{dict.account.working}</p>}>
      <Reports locale={locale} texts={dict.admin} />
    </Suspense>
  );
}
