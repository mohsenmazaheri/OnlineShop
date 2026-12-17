"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState, type FormEvent } from "react";
import { FormAlert, FormField, SelectField } from "@/components/account/FormParts";
import { useApiForm } from "@/components/account/useApiForm";
import { Button } from "@/components/ui/Button";
import { Badge } from "@/components/ui/Surface";
import type { ErrorTexts } from "@/lib/account/problems";
import type { LedgerAccount } from "@/lib/account/session";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { formatMoney } from "@/lib/i18n/format-money";
import { TableScroll } from "@/components/ui/TableScroll";

type Texts = Dictionary["admin"];
type AccountType = LedgerAccount["type"];

const types: AccountType[] = ["Asset", "Liability", "Equity", "Income", "Expense"];

type FormProps = { texts: Texts; accounts: LedgerAccount[]; account?: LedgerAccount; onDone: () => void };

/** One account's form (or "add"): number, name, kind, the header it sits under and its flags. The API keeps the rules. */
function AccountForm({ texts, accounts, account, onDone }: FormProps) {
  const router = useRouter();
  const { busy, submit, formError, fieldError } = useApiForm({ ...texts.errors, ...texts.accountingErrors } as ErrorTexts);
  const [type, setType] = useState<AccountType>(account?.type ?? "Expense");
  const prefix = `account-${account?.id ?? "new"}-`;
  const headers = accounts.filter((a) => !a.isPostable && a.type === type && a.id !== account?.id);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const body = {
      code: String(form.get("code") ?? "").trim(),
      name: String(form.get("name") ?? "").trim(),
      type,
      parentId: String(form.get("parentId") ?? "") || null,
      isPostable: form.get("isPostable") === "on",
      isActive: form.get("isActive") === "on",
      isContra: form.get("isContra") === "on",
      isMoney: form.get("isMoney") === "on",
    };
    const result = await submit(account ? `/api/v1/admin/accounting/accounts/${account.id}` : "/api/v1/admin/accounting/accounts", body, account ? "PUT" : "POST");
    if (!result.ok) return;
    onDone();
    router.refresh();
  }

  return (
    <form method="post" onSubmit={onSubmit} noValidate className="grid gap-3 rounded-xl border border-border p-3 sm:grid-cols-2">
      <FormField label={texts.accountCode} name="code" id={`${prefix}code`} dir="ltr" inputMode="numeric" required maxLength={20} defaultValue={account?.code} error={fieldError("code")} />
      <FormField label={texts.accountName} name="name" id={`${prefix}name`} required maxLength={200} defaultValue={account?.name} error={fieldError("name")} />
      <SelectField
        label={texts.accountType}
        name="type"
        id={`${prefix}type`}
        value={type}
        onChange={(e) => setType(e.target.value as AccountType)}
        options={types.map((t) => ({ value: t, label: texts.accountTypes[t] }))}
      />
      <SelectField
        key={type}
        label={texts.accountParent}
        name="parentId"
        id={`${prefix}parent`}
        defaultValue={account?.parentId ?? headers[0]?.id ?? ""}
        options={[{ value: "", label: texts.accountNoParent }, ...headers.map((h) => ({ value: h.id, label: `${h.code} · ${h.name}` }))]}
      />
      <label className="flex items-center gap-2 text-sm">
        <input type="checkbox" name="isPostable" defaultChecked={account?.isPostable ?? true} className="h-4 w-4 accent-[var(--primary)]" />
        {texts.accountPostable}
      </label>
      <label className="flex items-center gap-2 text-sm">
        <input type="checkbox" name="isActive" defaultChecked={account?.isActive ?? true} className="h-4 w-4 accent-[var(--primary)]" />
        {texts.accountActive}
      </label>
      <label className="flex items-center gap-2 text-sm sm:col-span-2">
        <input type="checkbox" name="isContra" defaultChecked={account?.isContra ?? false} className="h-4 w-4 accent-[var(--primary)]" />
        {texts.accountContra}
      </label>
      {type === "Asset" && (
        <label className="flex items-center gap-2 text-sm sm:col-span-2">
          <input type="checkbox" name="isMoney" defaultChecked={account?.isMoney ?? false} className="h-4 w-4 accent-[var(--primary)]" />
          {texts.accountMoney}
        </label>
      )}
      {formError && (
        <div className="sm:col-span-2">
          <FormAlert kind="error">{formError}</FormAlert>
        </div>
      )}
      <div className="flex gap-2 sm:col-span-2">
        <Button type="submit" disabled={busy}>
          {texts.accountSave}
        </Button>
        <Button variant="ghost" onClick={onDone}>
          {texts.cancel}
        </Button>
      </div>
    </form>
  );
}

type Props = { locale: string; texts: Texts; accounts: LedgerAccount[]; currency: string; canManage: boolean };

/**
 * The chart of accounts as a tree with each account's balance (headers add up their children). Staff with
 * accounting.manage add, change and delete accounts; the shop's own accounts are marked and stay.
 */
export function AccountsEditor({ locale, texts, accounts, currency, canManage }: Props) {
  const router = useRouter();
  const { submit, formError } = useApiForm({ ...texts.errors, ...texts.accountingErrors } as ErrorTexts);
  const [editing, setEditing] = useState<string | null>(null);

  async function remove(account: LedgerAccount) {
    if (!window.confirm(texts.confirmDeleteAccount)) return;
    const result = await submit(`/api/v1/admin/accounting/accounts/${account.id}`, undefined, "DELETE");
    if (result.ok) router.refresh();
  }

  return (
    <div className="flex flex-col gap-3">
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      <TableScroll label={texts.accountsTitle}>
        <table className="w-full text-sm">
          <thead className="text-start text-xs text-muted">
            <tr>
              <th className="p-2 text-start font-medium">{texts.accountCode}</th>
              <th className="p-2 text-start font-medium">{texts.accountName}</th>
              <th className="p-2 text-start font-medium">{texts.accountType}</th>
              <th className="p-2 text-end font-medium">{texts.accountBalance}</th>
              {canManage && <th className="p-2" />}
            </tr>
          </thead>
          <tbody className="divide-y divide-border">
            {accounts.map((a) => (
              <tr key={a.id} className={a.isPostable ? "" : "bg-surface-muted font-bold"}>
                <td className="p-2" dir="ltr">
                  {a.code}
                </td>
                <td className="p-2">
                  <span style={{ paddingInlineStart: `${a.depth * 1.25}rem` }} className="inline-flex flex-wrap items-center gap-2">
                    <Link href={`/${locale}/admin/accounting/reports/ledger?accountId=${a.id}`} className="hover:underline">
                      {a.name}
                    </Link>
                    {a.systemRole && <Badge tone="primary">{texts.accountRole}</Badge>}
                    {a.isMoney && <Badge>{texts.accountMoneyBadge}</Badge>}
                    {!a.isActive && <Badge tone="warning">{texts.accountInactive}</Badge>}
                  </span>
                  {editing === a.id && (
                    <div className="mt-2">
                      <AccountForm texts={texts} accounts={accounts} account={a} onDone={() => setEditing(null)} />
                    </div>
                  )}
                </td>
                <td className="p-2 text-muted">{texts.accountTypes[a.type]}</td>
                <td className="p-2 text-end" dir="ltr">
                  {formatMoney(a.balance, currency, locale)}
                </td>
                {canManage && (
                  <td className="p-2 text-end">
                    <span className="inline-flex gap-1">
                      <Button size="sm" variant="ghost" onClick={() => setEditing(editing === a.id ? null : a.id)}>
                        {texts.accountEdit}
                      </Button>
                      {!a.systemRole && (
                        <Button size="sm" variant="ghost" onClick={() => remove(a)}>
                          {texts.accountDelete}
                        </Button>
                      )}
                    </span>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      </TableScroll>
      {canManage &&
        (editing === "new" ? (
          <AccountForm texts={texts} accounts={accounts} onDone={() => setEditing(null)} />
        ) : (
          <div>
            <Button variant="secondary" onClick={() => setEditing("new")}>
              {texts.accountAdd}
            </Button>
          </div>
        ))}
    </div>
  );
}

/**
 * The closed period (nothing may be posted on or before the date) and the day the shop's automatic entries start
 * (what happened before is the opening balance). accounting.manage.
 */
export function AccountingLockForm({ texts, lockedUntil, automaticFrom }: { texts: Texts; lockedUntil: string | null; automaticFrom?: string | null }) {
  const router = useRouter();
  const { busy, submit, formError } = useApiForm({ ...texts.errors, ...texts.accountingErrors } as ErrorTexts);
  const [saved, setSaved] = useState(false);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSaved(false);
    const form = new FormData(event.currentTarget);
    const date = String(form.get("lockedUntil") ?? "");
    const from = String(form.get("automaticFrom") ?? "");
    const result = await submit("/api/v1/admin/accounting/settings", { lockedUntil: date || null, automaticFrom: from || null }, "PUT");
    if (!result.ok) return;
    setSaved(true);
    router.refresh();
  }

  return (
    <form method="post" onSubmit={onSubmit} noValidate className="flex flex-wrap items-end gap-3">
      <FormField label={texts.lockDate} name="lockedUntil" id="accounting-locked-until" type="date" dir="ltr" defaultValue={lockedUntil ?? ""} hint={texts.lockIntro} />
      <FormField
        label={texts.automaticFrom}
        name="automaticFrom"
        id="accounting-automatic-from"
        type="date"
        dir="ltr"
        defaultValue={automaticFrom ?? ""}
        hint={texts.automaticFromHint}
      />
      <Button type="submit" disabled={busy}>
        {texts.lockSave}
      </Button>
      {saved && <FormAlert kind="success">{texts.saved}</FormAlert>}
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
    </form>
  );
}
