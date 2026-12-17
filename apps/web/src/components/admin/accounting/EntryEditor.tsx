"use client";

import { useRouter } from "next/navigation";
import { useState, type FormEvent } from "react";
import { FormAlert, FormField } from "@/components/account/FormParts";
import { useApiForm } from "@/components/account/useApiForm";
import { Button } from "@/components/ui/Button";
import type { ErrorTexts } from "@/lib/account/problems";
import type { JournalEntryView, LedgerAccount } from "@/lib/account/session";
import { draftTotals, linesBody, todayIso, type DraftLine } from "@/lib/accounting/entry";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { formatMoney } from "@/lib/i18n/format-money";
import { TableScroll } from "@/components/ui/TableScroll";

type Texts = Dictionary["admin"];

type Props = {
  locale: string;
  texts: Texts;
  /** Accounts that take lines (postable and active). */
  accounts: LedgerAccount[];
  currency: string;
  /** The draft being changed; none: a new entry. */
  entry?: JournalEntryView;
};

const empty = (): DraftLine => ({ accountId: "", debit: "", credit: "", memo: "" });

/**
 * A draft journal entry: date, description and lines (an account with a debit or a credit). The totals and the
 * difference show while typing; a saved, balanced draft can be posted (then it never changes) or deleted.
 */
export function EntryEditor({ locale, texts, accounts, currency, entry }: Props) {
  const router = useRouter();
  const { busy, submit, formError } = useApiForm({ ...texts.errors, ...texts.accountingErrors } as ErrorTexts);
  const [lines, setLines] = useState<DraftLine[]>(() =>
    entry && entry.lines.length > 0
      ? entry.lines.map((l) => ({ accountId: l.accountId, debit: l.debit ? String(l.debit) : "", credit: l.credit ? String(l.credit) : "", memo: l.memo ?? "" }))
      : [empty(), empty()],
  );
  const [dirty, setDirty] = useState(false);
  const totals = draftTotals(lines);
  const money = (amount: number) => formatMoney(amount, currency, locale);

  function change(index: number, patch: Partial<DraftLine>) {
    setDirty(true);
    setLines((all) => all.map((l, i) => (i === index ? { ...l, ...patch } : l)));
  }

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const body = { date: String(form.get("date") ?? ""), description: String(form.get("description") ?? "").trim(), lines: linesBody(lines) };
    const result = await submit<string>(entry ? `/api/v1/admin/accounting/entries/${entry.id}` : "/api/v1/admin/accounting/entries", body, entry ? "PUT" : "POST");
    if (!result.ok) return;
    setDirty(false);
    if (entry) router.refresh();
    else router.push(`/${locale}/admin/accounting/journal/${result.data}`);
  }

  async function post() {
    if (!entry || !window.confirm(texts.confirmPostEntry)) return;
    const result = await submit(`/api/v1/admin/accounting/entries/${entry.id}/post`, undefined);
    if (result.ok) router.refresh();
  }

  async function remove() {
    if (!entry || !window.confirm(texts.confirmDeleteEntry)) return;
    const result = await submit(`/api/v1/admin/accounting/entries/${entry.id}`, undefined, "DELETE");
    if (result.ok) router.push(`/${locale}/admin/accounting/journal`);
  }

  const cell = "h-11 w-full rounded-xl border border-border bg-surface px-3 outline-none focus:border-primary";
  return (
    <form method="post" onSubmit={save} noValidate className="flex flex-col gap-4">
      <div className="grid gap-3 sm:grid-cols-[12rem_1fr]">
        <FormField label={texts.entryDate} name="date" id="entry-date" type="date" dir="ltr" required defaultValue={entry?.date ?? todayIso()} onChange={() => setDirty(true)} />
        <FormField label={texts.entryDescription} name="description" id="entry-description" required maxLength={500} defaultValue={entry?.description} onChange={() => setDirty(true)} />
      </div>
      <TableScroll label={texts.entryLines}>
        <table className="w-full min-w-[40rem] text-sm">
          <caption className="sr-only">{texts.entryLines}</caption>
          <thead className="text-xs text-muted">
            <tr>
              <th className="p-1 text-start font-medium">{texts.entryAccount}</th>
              <th className="w-32 p-1 text-start font-medium">{texts.entryDebit}</th>
              <th className="w-32 p-1 text-start font-medium">{texts.entryCredit}</th>
              <th className="p-1 text-start font-medium">{texts.entryMemo}</th>
              <th className="w-10 p-1" />
            </tr>
          </thead>
          <tbody>
            {lines.map((line, index) => (
              <tr key={index}>
                <td className="p-1">
                  <select aria-label={`${texts.entryAccount} ${index + 1}`} value={line.accountId} onChange={(e) => change(index, { accountId: e.target.value })} className={cell}>
                    <option value="">—</option>
                    {accounts.map((a) => (
                      <option key={a.id} value={a.id}>
                        {a.code} · {a.name}
                      </option>
                    ))}
                  </select>
                </td>
                <td className="p-1">
                  <input aria-label={`${texts.entryDebit} ${index + 1}`} dir="ltr" inputMode="decimal" value={line.debit} onChange={(e) => change(index, { debit: e.target.value })} className={cell} />
                </td>
                <td className="p-1">
                  <input aria-label={`${texts.entryCredit} ${index + 1}`} dir="ltr" inputMode="decimal" value={line.credit} onChange={(e) => change(index, { credit: e.target.value })} className={cell} />
                </td>
                <td className="p-1">
                  <input aria-label={`${texts.entryMemo} ${index + 1}`} maxLength={300} value={line.memo} onChange={(e) => change(index, { memo: e.target.value })} className={cell} />
                </td>
                <td className="p-1">
                  {lines.length > 2 && (
                    <Button size="sm" variant="ghost" aria-label={`${texts.entryRemoveLine} ${index + 1}`} onClick={() => setLines((all) => all.filter((_, i) => i !== index))}>
                      ×
                    </Button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr className="font-bold">
              <td className="p-2">{texts.entryTotals}</td>
              <td className="p-2" dir="ltr">
                {money(totals.debit)}
              </td>
              <td className="p-2" dir="ltr">
                {money(totals.credit)}
              </td>
              <td className="p-2 text-sm" colSpan={2} role="status">
                {totals.balanced ? (
                  <span className="text-success">{texts.entryBalanced}</span>
                ) : (
                  <span className="text-danger">{texts.entryDifference.replace("{amount}", money(Math.abs(totals.difference)))}</span>
                )}
              </td>
            </tr>
          </tfoot>
        </table>
      </TableScroll>
      <div>
        <Button variant="secondary" size="sm" onClick={() => setLines((all) => [...all, empty()])}>
          {texts.entryAddLine}
        </Button>
      </div>
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      <div className="flex flex-wrap gap-2">
        <Button type="submit" disabled={busy || !totals.valid}>
          {texts.entrySaveDraft}
        </Button>
        {entry && (
          <>
            <Button variant="primary" disabled={busy || dirty || !totals.balanced} onClick={post}>
              {texts.entryPost}
            </Button>
            <Button variant="danger" disabled={busy} onClick={remove}>
              {texts.entryDeleteDraft}
            </Button>
          </>
        )}
      </div>
    </form>
  );
}

/** Undo a posted entry with a reversing entry on a date (today by default) with a reason. */
export function ReverseEntryForm({ texts, entryId }: { texts: Texts; entryId: string }) {
  const router = useRouter();
  const { busy, submit, formError } = useApiForm({ ...texts.errors, ...texts.accountingErrors } as ErrorTexts);
  const [open, setOpen] = useState(false);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const result = await submit(`/api/v1/admin/accounting/entries/${entryId}/reverse`, {
      date: String(form.get("date") ?? "") || null,
      reason: String(form.get("reason") ?? "").trim() || null,
    });
    if (!result.ok) return;
    setOpen(false);
    router.refresh();
  }

  if (!open)
    return (
      <div>
        <Button variant="secondary" onClick={() => setOpen(true)}>
          {texts.entryReverse}
        </Button>
      </div>
    );
  return (
    <form method="post" onSubmit={onSubmit} noValidate className="grid gap-3 rounded-xl border border-border p-3 sm:grid-cols-2">
      <FormField label={texts.entryReverseDate} name="date" id="reverse-date" type="date" dir="ltr" defaultValue={todayIso()} />
      <FormField label={texts.entryReverseReason} name="reason" id="reverse-reason" maxLength={300} />
      {formError && (
        <div className="sm:col-span-2">
          <FormAlert kind="error">{formError}</FormAlert>
        </div>
      )}
      <div className="sm:col-span-2">
        <Button type="submit" disabled={busy}>
          {texts.entryReverse}
        </Button>
      </div>
    </form>
  );
}
