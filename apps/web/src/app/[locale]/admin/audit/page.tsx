import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { ChangeLog, ChangeLogFilters } from "@/components/admin/ChangeLog";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getAuditLog } from "@/lib/account/session";
import { auditSearch, readAuditFilters } from "@/lib/admin/audit";
import { getDictionary } from "@/lib/i18n/dictionaries";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/audit">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.changeLogTitle);
}

type Props = PageProps<"/[locale]/admin/audit">;

/** Every change staff made in the back office (staff.manage), with filters and paging. */
async function Changes({ params, searchParams }: Props) {
  const locale = routeLocale((await params).locale);
  const texts = (await getDictionary(locale)).admin;
  const user = await requirePermission(locale, "staff.manage", `/${locale}/admin/audit`);
  const { filters, page } = readAuditFilters(await searchParams);
  const log = await getAuditLog(auditSearch(filters, page));

  return (
    <AdminShell locale={locale} texts={texts} current="changes" permissions={user.permissions}>
      <p className="text-sm text-muted">{texts.changeLogIntro}</p>
      {log ? (
        <>
          <ChangeLogFilters texts={texts} filters={filters} page={log} />
          <AdminCard title={texts.changeLogTitle} id="changes">
            <ChangeLog locale={locale} texts={texts} filters={filters} page={log} path={`/${locale}/admin/audit`} />
          </AdminCard>
        </>
      ) : (
        <FormAlert kind="error">{texts.changeLogFailed}</FormAlert>
      )}
    </AdminShell>
  );
}

/** The locale and filters are read inside Suspense: the page is rendered per request. */
export default function ChangeLogPage(props: Props) {
  return (
    <Suspense fallback={<p role="status" className="p-6">…</p>}>
      <Changes {...props} />
    </Suspense>
  );
}
