"use client";

import { useRouter } from "next/navigation";
import { useState, type FormEvent } from "react";
import { FormAlert, FormField, SelectField } from "@/components/account/FormParts";
import { useApiForm } from "@/components/account/useApiForm";
import { Button } from "@/components/ui/Button";
import type { ErrorTexts } from "@/lib/account/problems";
import type { LedgerAccount } from "@/lib/account/session";
import { cashDefaults, cashKinds, counterAccounts, moneyAccounts, transferArrives, type CashKind } from "@/lib/accounting/cash";
import { parseAmount, todayIso } from "@/lib/accounting/entry";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { formatMoney } from "@/lib/i18n/format-money";

type Texts = Dictionary["admin"];

type Props = {
  locale: string;
  texts: Texts;
  /** The whole chart (the form picks the accounts each kind takes). */
  accounts: LedgerAccount[];
  currency: string;
  kind: CashKind;
};

/**
 * A new expense, receipt, payment or transfer: the kind chooses which accounts are offered. Saving books it at once
 * as a posted entry (it never changes; reversing the entry voids it), so the form asks before saving.
 */
export function CashForm({ locale, texts, accounts, currency, kind: initialKind }: Props) {
  const router = useRouter();
  const { busy, submit, formError, fieldError } = useApiForm({ ...texts.errors, ...texts.accountingErrors } as ErrorTexts);
  const [kind, setKind] = useState<CashKind>(initialKind);
  const [selected, setSelected] = useState(() => cashDefaults(initialKind, accounts));
  const [amount, setAmount] = useState("");
  const [fee, setFee] = useState("");
  const money = moneyAccounts(accounts);
  const counters = counterAccounts(kind, accounts).filter((a) => a.id !== selected.money);
  const arrives = kind === "Transfer" ? transferArrives(amount, fee) : null;
  const option = (a: LedgerAccount) => ({ value: a.id, label: `${a.code} · ${a.name}` });

  function changeKind(next: CashKind) {
    setKind(next);
    setSelected(cashDefaults(next, accounts));
    if (next !== "Transfer") setFee("");
  }

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const body = {
      kind,
      date: String(form.get("date") ?? ""),
      moneyAccountId: selected.money,
      counterAccountId: selected.counter,
      amount: parseAmount(amount) ?? -1,
      fee: kind === "Transfer" ? (parseAmount(fee) ?? -1) : 0,
      party: String(form.get("party") ?? "").trim() || null,
      reference: String(form.get("reference") ?? "").trim() || null,
      description: String(form.get("description") ?? "").trim(),
    };
    if (!window.confirm(texts.cashConfirm)) return;
    const result = await submit<{ number: number }>("/api/v1/admin/accounting/cash", body);
    if (result.ok) router.push(`/${locale}/admin/accounting/cash?booked=${result.data.number}`);
  }

  return (
    <form method="post" onSubmit={onSubmit} noValidate className="grid gap-4 sm:grid-cols-2">
      <fieldset className="sm:col-span-2">
        <legend className="mb-2 text-sm font-medium">{texts.cashKind}</legend>
        <div className="flex flex-wrap gap-2">
          {cashKinds.map((k) => (
            <label key={k} className="flex cursor-pointer items-center gap-2 rounded-xl border border-border px-3 py-2 text-sm has-[:checked]:border-primary has-[:checked]:bg-surface-muted">
              <input type="radio" name="kind" value={k} checked={kind === k} onChange={() => changeKind(k)} className="accent-[var(--primary)]" />
              {texts.cashKinds[k]}
            </label>
          ))}
        </div>
        <p className="mt-2 text-xs text-muted">{texts.cashKindHints[kind]}</p>
      </fieldset>
      <FormField label={texts.entryDate} name="date" id="cash-date" type="date" dir="ltr" required defaultValue={todayIso()} error={fieldError("date")} />
      <FormField
        label={texts.cashAmount.replace("{currency}", currency)}
        name="amount"
        id="cash-amount"
        dir="ltr"
        inputMode="decimal"
        required
        value={amount}
        onChange={(e) => setAmount(e.target.value)}
        error={fieldError("amount")}
      />
      <SelectField
        label={kind === "Receipt" ? texts.cashMoneyInto : texts.cashMoneyFrom}
        name="moneyAccountId"
        id="cash-money"
        value={selected.money}
        onChange={(e) => setSelected((s) => ({ money: e.target.value, counter: s.counter === e.target.value ? "" : s.counter }))}
        options={[{ value: "", label: "—" }, ...money.map(option)]}
        error={fieldError("moneyAccountId")}
      />
      <SelectField
        label={texts.cashCounter[kind]}
        name="counterAccountId"
        id="cash-counter"
        value={selected.counter}
        onChange={(e) => setSelected((s) => ({ ...s, counter: e.target.value }))}
        options={[{ value: "", label: "—" }, ...counters.map(option)]}
        error={fieldError("counterAccountId")}
      />
      {kind === "Transfer" && (
        <div className="flex flex-col gap-1 sm:col-span-2">
          <FormField label={texts.cashFee} name="fee" id="cash-fee" dir="ltr" inputMode="decimal" value={fee} onChange={(e) => setFee(e.target.value)} error={fieldError("fee")} hint={texts.cashFeeHint} />
          {arrives !== null && (
            <p role="status" className="text-sm text-muted">
              {texts.cashArrives.replace("{amount}", formatMoney(arrives, currency, locale))}
            </p>
          )}
        </div>
      )}
      <FormField label={texts.cashParty} name="party" id="cash-party" maxLength={200} error={fieldError("party")} />
      <FormField label={texts.cashReference} name="reference" id="cash-reference" maxLength={100} error={fieldError("reference")} />
      <div className="sm:col-span-2">
        <FormField label={texts.entryDescription} name="description" id="cash-description" required maxLength={500} error={fieldError("description")} />
      </div>
      {money.length === 0 && (
        <div className="sm:col-span-2">
          <FormAlert kind="error">{texts.cashNoMoneyAccounts}</FormAlert>
        </div>
      )}
      {formError && (
        <div className="sm:col-span-2">
          <FormAlert kind="error">{formError}</FormAlert>
        </div>
      )}
      <div className="sm:col-span-2">
        <Button type="submit" disabled={busy || money.length === 0}>
          {texts.cashSave}
        </Button>
      </div>
    </form>
  );
}
