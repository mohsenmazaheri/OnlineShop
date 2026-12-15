import { describe, expect, it } from "vitest";
import type { LedgerAccount } from "@/lib/account/session";
import { cashDefaults, counterAccounts, moneyAccounts, parseCashKind, transferArrives } from "./cash";

const account = (over: Partial<LedgerAccount>): LedgerAccount => ({
  id: "x", code: "1", name: "X", type: "Asset", parentId: null, isPostable: true, isActive: true, isContra: false,
  systemRole: null, depth: 1, debit: 0, credit: 0, balance: 0, isMoney: false, ...over,
});
const cash = account({ id: "cash", systemRole: "cash", isMoney: true });
const bank = account({ id: "bank", systemRole: "bank", isMoney: true });
const gateways = account({ id: "gw", systemRole: "gateways", isMoney: true });
const closed = account({ id: "old", isMoney: true, isActive: false });
const header = account({ id: "h", isPostable: false, isMoney: true });
const inventory = account({ id: "inv" });
const payable = account({ id: "pay", type: "Liability", systemRole: "payable" });
const capital = account({ id: "cap", type: "Equity", systemRole: "capital" });
const rent = account({ id: "rent", type: "Expense" });
const general = account({ id: "gen", type: "Expense", systemRole: "general_expenses" });
const all = [cash, bank, gateways, closed, header, inventory, payable, capital, rent, general];

describe("cash helpers", () => {
  it("offers active postable money accounts only", () => {
    expect(moneyAccounts(all).map((a) => a.id)).toEqual(["cash", "bank", "gw"]);
  });

  it("offers the other side each kind takes", () => {
    expect(counterAccounts("Expense", all).map((a) => a.id)).toEqual(["rent", "gen"]);
    expect(counterAccounts("Transfer", all).map((a) => a.id)).toEqual(["cash", "bank", "gw"]);
    expect(counterAccounts("Payment", all).map((a) => a.id)).toEqual(["inv", "pay", "cap", "rent", "gen"]);
    expect(counterAccounts("Receipt", all).map((a) => a.id)).toEqual(counterAccounts("Payment", all).map((a) => a.id));
  });

  it("starts with the usual accounts of each kind", () => {
    expect(cashDefaults("Expense", all)).toEqual({ money: "bank", counter: "gen" });
    expect(cashDefaults("Payment", all)).toEqual({ money: "bank", counter: "pay" });
    expect(cashDefaults("Receipt", all)).toEqual({ money: "bank", counter: "cap" });
    expect(cashDefaults("Transfer", all)).toEqual({ money: "gw", counter: "bank" });
    // Without the shop's own accounts: the first that fits, never the same account twice.
    expect(cashDefaults("Transfer", [cash, rent])).toEqual({ money: "cash", counter: "" });
    expect(cashDefaults("Expense", [])).toEqual({ money: "", counter: "" });
  });

  it("reads the kind from the address and what a transfer delivers", () => {
    expect(parseCashKind("transfer")).toBe("Transfer");
    expect(parseCashKind("Payment")).toBe("Payment");
    expect(parseCashKind("odd")).toBe("Expense");
    expect(parseCashKind(undefined)).toBe("Expense");
    expect(transferArrives("100", "2.5")).toBe(97.5);
    expect(transferArrives("۱۰۰", "")).toBe(100);
    expect(transferArrives("0.3", "0.1")).toBe(0.2);
    expect(transferArrives("10", "10")).toBeNull();
    expect(transferArrives("x", "1")).toBeNull();
  });
});
