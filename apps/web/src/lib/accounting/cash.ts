/** Helpers of the cash and bank form: which accounts each kind takes and its sensible defaults. Pure, shared by tests. */
import type { LedgerAccount } from "@/lib/account/session";
import { parseAmount } from "@/lib/accounting/entry";

export type CashKind = "Expense" | "Receipt" | "Payment" | "Transfer";

export const cashKinds: readonly CashKind[] = ["Expense", "Payment", "Receipt", "Transfer"];

/** Parses a ?kind= value (any case); anything else is an expense. */
export function parseCashKind(value: unknown): CashKind {
  const text = typeof value === "string" ? value.toLowerCase() : "";
  return cashKinds.find((k) => k.toLowerCase() === text) ?? "Expense";
}

const usable = (a: LedgerAccount) => a.isPostable && a.isActive;

/** Active cash, bank and gateway accounts. */
export function moneyAccounts(accounts: LedgerAccount[]): LedgerAccount[] {
  return accounts.filter((a) => usable(a) && a.isMoney);
}

/**
 * The other side each kind takes (the API checks the same): expense accounts for an expense, another money account
 * for a transfer, and any account but a money account for a receipt or payment.
 */
export function counterAccounts(kind: CashKind, accounts: LedgerAccount[]): LedgerAccount[] {
  return accounts.filter((a) => {
    if (!usable(a)) return false;
    if (kind === "Expense") return a.type === "Expense";
    if (kind === "Transfer") return Boolean(a.isMoney);
    return !a.isMoney;
  });
}

const byRole = (accounts: LedgerAccount[], role: string) => accounts.find((a) => a.systemRole === role)?.id;

/**
 * The accounts a new transaction starts with: money from the bank (a transfer from the gateways to the bank, as when
 * a gateway settles); the other side general expenses, accounts payable (a supplier is paid) or the owner's capital.
 */
export function cashDefaults(kind: CashKind, accounts: LedgerAccount[]): { money: string; counter: string } {
  const money = moneyAccounts(accounts);
  const counter = counterAccounts(kind, accounts);
  const preferredMoney = kind === "Transfer" ? "gateways" : "bank";
  const preferredCounter = { Expense: "general_expenses", Payment: "payable", Receipt: "capital", Transfer: "bank" }[kind];
  const moneyId = byRole(money, preferredMoney) ?? money[0]?.id ?? "";
  const counterId = byRole(counter.filter((a) => a.id !== moneyId), preferredCounter) ?? counter.find((a) => a.id !== moneyId)?.id ?? "";
  return { money: moneyId, counter: counterId };
}

/** What reaches the receiving account of a transfer (amount − fee, in cents), or null while either is invalid or the fee is too high. */
export function transferArrives(amount: string, fee: string): number | null {
  const a = parseAmount(amount);
  const f = parseAmount(fee);
  if (a === null || f === null || a <= 0 || f >= a) return null;
  return (Math.round(a * 100) - Math.round(f * 100)) / 100;
}
