"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { FormAlert } from "@/components/account/FormParts";
import { useApiForm } from "@/components/account/useApiForm";
import { Badge } from "@/components/ui/Surface";
import type { ErrorTexts } from "@/lib/account/problems";
import { redirectHref, type NotFoundRow } from "@/lib/admin/analytics";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { formatDate } from "@/lib/i18n/format-date";
import { formatNumber } from "@/lib/i18n/format-money";
import { TableScroll } from "@/components/ui/TableScroll";

type Texts = Dictionary["admin"];

/**
 * The 404 report: addresses most hit first, where they were last reached from, and a way to fix them (a redirect, for
 * those who manage the catalog) or forget them. canManage: catalog.manage (the API checks it again).
 */
export function NotFoundList({ locale, texts, rows, canManage }: { locale: string; texts: Texts; rows: NotFoundRow[]; canManage: boolean }) {
  const router = useRouter();
  const { busy, submit, formError } = useApiForm(texts.errors as ErrorTexts);

  async function forget(path: string) {
    if ((await submit(`/api/v1/admin/analytics/not-found?path=${encodeURIComponent(path)}`, undefined, "DELETE")).ok) router.refresh();
  }

  if (rows.length === 0) return <p className="text-sm text-muted">{texts.notFoundEmpty}</p>;
  return (
    <div className="flex flex-col gap-3">
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      <TableScroll label={texts.notFoundTitle}>
        <table className="w-full text-sm">
          <thead>
            <tr className="text-xs text-muted">
              <th scope="col" className="pb-2 text-start font-normal">{texts.notFoundPath}</th>
              <th scope="col" className="pb-2 text-end font-normal">{texts.notFoundHits}</th>
              <th scope="col" className="pb-2 text-end font-normal">{texts.notFoundLastSeen}</th>
              <th scope="col" className="pb-2 text-end font-normal">{texts.notFoundFrom}</th>
              {canManage && <th scope="col" className="pb-2 text-end font-normal"><span className="sr-only">{texts.notFoundActions}</span></th>}
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.path} className="border-t border-border align-top">
                <td className="py-2 break-all" dir="ltr">
                  <span className="flex flex-wrap items-center gap-2">
                    <a href={r.path} className="hover:text-primary">{r.path}</a>
                    {r.hasRedirect && <Badge tone="success">{texts.notFoundCovered}</Badge>}
                  </span>
                </td>
                <td className="py-2 text-end tabular-nums">{formatNumber(r.hits, locale)}</td>
                <td className="py-2 text-end">{formatDate(r.lastSeenUtc, locale)}</td>
                <td className="py-2 text-end break-all" dir="ltr">{r.lastReferrer ?? "—"}</td>
                {canManage && (
                  <td className="py-2 text-end">
                    <span className="flex flex-wrap justify-end gap-3">
                      {!r.hasRedirect && (
                        <Link href={redirectHref(locale, r.path)} className="text-primary underline">
                          {texts.notFoundRedirect}
                        </Link>
                      )}
                      <button type="button" disabled={busy} onClick={() => forget(r.path)} className="text-danger underline disabled:opacity-50">
                        {texts.notFoundForget}
                      </button>
                    </span>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      </TableScroll>
    </div>
  );
}
