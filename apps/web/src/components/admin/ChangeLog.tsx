import Link from "next/link";
import type { AuditPage } from "@/lib/account/session";
import { auditActions, auditSearch, entityName, type AuditFilters } from "@/lib/admin/audit";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { formatDate } from "@/lib/i18n/format-date";
import { formatNumber } from "@/lib/i18n/format-money";
import { TableScroll } from "@/components/ui/TableScroll";

type Texts = Dictionary["admin"];

const tone: Record<string, string> = { Created: "text-success", Updated: "text-primary", Deleted: "text-danger" };

/** A value as stored: empty shown as a dash, everything else as written (never interpreted). */
function Value({ value, texts }: { value: string | null; texts: Texts }) {
  if (value === null) return <span className="text-muted">—</span>;
  if (value === "•••") return <span className="text-muted">{texts.changeLogHidden}</span>;
  return (
    <bdi dir="auto" className="break-all">
      {value}
    </bdi>
  );
}

/** The filter form of the change log (GET, works without JavaScript). */
export function ChangeLogFilters({ texts, filters, page }: { texts: Texts; filters: AuditFilters; page: AuditPage }) {
  const field = "h-11 rounded-xl border border-border bg-surface px-3";
  const names = texts.changeLogEntities as Record<string, string>;
  return (
    <form method="get" className="flex flex-wrap items-end gap-2">
      <label className="flex flex-col gap-1 text-sm">
        <span className="font-medium">{texts.journalFrom}</span>
        <input type="date" name="from" defaultValue={filters.from} dir="ltr" className={field} />
      </label>
      <label className="flex flex-col gap-1 text-sm">
        <span className="font-medium">{texts.journalTo}</span>
        <input type="date" name="to" defaultValue={filters.to} dir="ltr" className={field} />
      </label>
      <label className="flex flex-col gap-1 text-sm">
        <span className="font-medium">{texts.changeLogWho}</span>
        <select name="actor" defaultValue={filters.actor} className={field}>
          <option value="">{texts.changeLogAnyone}</option>
          {page.actors.map((a) => (
            <option key={a.userId} value={a.userId}>
              {a.name ?? a.userId}
            </option>
          ))}
        </select>
      </label>
      <label className="flex flex-col gap-1 text-sm">
        <span className="font-medium">{texts.changeLogWhat}</span>
        <select name="entity" defaultValue={filters.entity} className={field}>
          <option value="">{texts.changeLogEverything}</option>
          {page.entityTypes.map((t) => (
            <option key={t} value={t}>
              {entityName(names, t)}
            </option>
          ))}
        </select>
      </label>
      <label className="flex flex-col gap-1 text-sm">
        <span className="font-medium">{texts.changeLogAction}</span>
        <select name="action" defaultValue={filters.action} className={field}>
          <option value="">{texts.changeLogAnyAction}</option>
          {auditActions.map((a) => (
            <option key={a} value={a}>
              {texts.changeLogActions[a]}
            </option>
          ))}
        </select>
      </label>
      <label className="flex min-w-48 flex-1 flex-col gap-1 text-sm">
        <span className="font-medium">{texts.changeLogSearch}</span>
        <input type="search" name="q" defaultValue={filters.q} className={field} />
      </label>
      <button type="submit" className="h-11 rounded-xl border border-border px-4 text-sm font-medium hover:bg-surface-muted">
        {texts.journalFilter}
      </button>
    </form>
  );
}

/**
 * Changes staff made, newest first: when, who, what happened to which item, and (opened on demand) each value before and
 * after. Presentation only; the values are shown as text, never as markup.
 */
export function ChangeLog({ locale, texts, filters, page, path }: { locale: string; texts: Texts; filters: AuditFilters; page: AuditPage; path: string }) {
  if (page.items.length === 0) return <p className="text-sm text-muted">{texts.changeLogEmpty}</p>;
  const names = texts.changeLogEntities as Record<string, string>;
  const pages = Math.ceil(page.total / page.pageSize);
  const href = (p: number) => {
    const search = auditSearch(filters, p);
    return search ? `${path}?${search}` : path;
  };
  return (
    <div className="flex flex-col gap-3">
      <ol className="flex flex-col divide-y divide-border">
        {page.items.map((e) => (
          <li key={e.id} className="py-2">
            <details className="group">
              <summary className="flex cursor-pointer list-none flex-wrap items-baseline gap-x-2 gap-y-1 text-sm">
                <time dateTime={e.utc} className="text-xs text-muted">
                  {formatDate(e.utc, locale, true)}
                </time>
                <span className="font-medium">{e.actorName ?? e.actorUserId}</span>
                <span className={`font-bold ${tone[e.action] ?? ""}`}>{texts.changeLogActions[e.action]}</span>
                <span>{entityName(names, e.entityType)}</span>
                {e.label && (
                  <bdi dir="auto" className="font-medium">
                    {e.label}
                  </bdi>
                )}
                {e.changes.length > 0 && (
                  <span className="text-xs text-primary group-open:hidden">{texts.changeLogShow.replace("{count}", formatNumber(e.changes.length, locale))}</span>
                )}
              </summary>
              <div className="mt-2 flex flex-col gap-2 rounded-xl bg-surface-muted p-3 text-xs">
                <p className="break-all text-muted" dir="ltr">
                  {[e.request, e.request?.includes(e.entityId) ? null : e.entityId].filter(Boolean).join(" · ")}
                </p>
                {e.changes.length > 0 && (
                  <TableScroll label={texts.navChangeLog}>
                    <table className="w-full">
                      <thead className="text-muted">
                        <tr>
                          <th className="p-1 text-start font-medium">{texts.changeLogField}</th>
                          <th className="p-1 text-start font-medium">{texts.changeLogBefore}</th>
                          <th className="p-1 text-start font-medium">{texts.changeLogAfter}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {e.changes.map((c) => (
                          <tr key={c.property} className="border-t border-border align-top">
                            <td className="p-1 font-medium" dir="ltr">
                              {c.property}
                            </td>
                            <td className="p-1">
                              <Value value={c.before} texts={texts} />
                            </td>
                            <td className="p-1">
                              <Value value={c.after} texts={texts} />
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </TableScroll>
                )}
              </div>
            </details>
          </li>
        ))}
      </ol>
      {pages > 1 && (
        <nav aria-label={texts.changeLogPages} className="flex items-center justify-between text-sm">
          {page.page > 1 ? (
            <Link href={href(page.page - 1)} className="text-primary hover:underline">
              {texts.changeLogNewer}
            </Link>
          ) : (
            <span />
          )}
          <span className="text-muted">
            {formatNumber(page.page, locale)} / {formatNumber(pages, locale)}
          </span>
          {page.page < pages ? (
            <Link href={href(page.page + 1)} className="text-primary hover:underline">
              {texts.changeLogOlder}
            </Link>
          ) : (
            <span />
          )}
        </nav>
      )}
    </div>
  );
}
