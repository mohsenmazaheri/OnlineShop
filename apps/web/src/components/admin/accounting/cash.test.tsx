// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CashPage, LedgerAccount } from "@/lib/account/session";
import en from "@/lib/i18n/dictionaries/en.json";

const { router } = vi.hoisted(() => ({ router: { refresh: vi.fn(), push: vi.fn() } }));
vi.mock("next/navigation", () => ({ useRouter: () => router }));

import { CashForm } from "./CashForm";
import { CashTable, MoneyBalances } from "./CashViews";

const texts = en.admin;
const fetchMock = vi.fn();
let confirmed = true;
beforeEach(() => {
  confirmed = true;
  fetchMock.mockReset();
  fetchMock.mockImplementation(async () => new Response(JSON.stringify({ id: "t1", entryId: "e1", number: 42 })));
  router.push.mockReset();
  vi.stubGlobal("fetch", fetchMock);
  vi.stubGlobal("confirm", () => confirmed);
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const account = (over: Partial<LedgerAccount>): LedgerAccount => ({
  id: "x", code: "1", name: "X", type: "Asset", parentId: "g1", isPostable: true, isActive: true, isContra: false,
  systemRole: null, depth: 1, debit: 0, credit: 0, balance: 0, isMoney: false, ...over,
});
const bank = account({ id: "bank", code: "1110", name: "Bank", systemRole: "bank", isMoney: true, balance: 1200 });
const gateways = account({ id: "gw", code: "1120", name: "Gateways", systemRole: "gateways", isMoney: true, balance: -5 });
const payable = account({ id: "pay", code: "2100", name: "Payable", type: "Liability", systemRole: "payable" });
const general = account({ id: "gen", code: "5400", name: "General", type: "Expense", systemRole: "general_expenses" });
const rent = account({ id: "rent", code: "5410", name: "Rent", type: "Expense" });
const accounts = [bank, gateways, payable, general, rent];

const body = () => JSON.parse(String((fetchMock.mock.calls[0] as unknown as [string, RequestInit])[1].body));

describe("CashForm", () => {
  it("books an expense from the bank after asking", async () => {
    render(<CashForm locale="en" texts={texts} accounts={accounts} currency="EUR" kind="Expense" />);
    // Expense accounts only on the other side, general expenses first chosen.
    const counter = screen.getByLabelText(texts.cashCounter.Expense) as HTMLSelectElement;
    expect(within(counter).getAllByRole("option").map((o) => o.textContent)).toEqual(["—", "5400 · General", "5410 · Rent"]);
    fireEvent.change(counter, { target: { value: "rent" } });
    fireEvent.change(screen.getByLabelText(texts.cashAmount.replace("{currency}", "EUR")), { target: { value: "1,250.50" } });
    fireEvent.change(screen.getByLabelText(texts.cashParty), { target: { value: " Landlord " } });
    fireEvent.change(screen.getByLabelText(texts.entryDescription), { target: { value: "Rent December" } });
    expect(screen.queryByLabelText(texts.cashFee)).toBeNull();

    confirmed = false;
    fireEvent.click(screen.getByRole("button", { name: texts.cashSave }));
    expect(fetchMock).not.toHaveBeenCalled();
    confirmed = true;
    fireEvent.click(screen.getByRole("button", { name: texts.cashSave }));
    await waitFor(() => expect(router.push).toHaveBeenCalledWith("/en/admin/accounting/cash?booked=42"));
    expect(fetchMock.mock.calls[0][0]).toBe("/api/v1/admin/accounting/cash");
    expect(body()).toMatchObject({
      kind: "Expense", moneyAccountId: "bank", counterAccountId: "rent", amount: 1250.5, fee: 0, party: "Landlord", reference: null, description: "Rent December",
    });
  });

  it("settles a gateway to the bank less its fee", async () => {
    render(<CashForm locale="en" texts={texts} accounts={accounts} currency="EUR" kind="Expense" />);
    fireEvent.click(screen.getByLabelText(texts.cashKinds.Transfer));
    expect((screen.getByLabelText(texts.cashMoneyFrom) as HTMLSelectElement).value).toBe("gw");
    expect((screen.getByLabelText(texts.cashCounter.Transfer) as HTMLSelectElement).value).toBe("bank");
    fireEvent.change(screen.getByLabelText(texts.cashAmount.replace("{currency}", "EUR")), { target: { value: "100" } });
    fireEvent.change(screen.getByLabelText(texts.cashFee), { target: { value: "2.5" } });
    expect(screen.getByRole("status").textContent).toBe(texts.cashArrives.replace("{amount}", "€97.50"));
    fireEvent.change(screen.getByLabelText(texts.entryDescription), { target: { value: "Settlement" } });
    fireEvent.click(screen.getByRole("button", { name: texts.cashSave }));
    await waitFor(() => expect(router.push).toHaveBeenCalled());
    expect(body()).toMatchObject({ kind: "Transfer", moneyAccountId: "gw", counterAccountId: "bank", amount: 100, fee: 2.5 });
  });

  it("shows the API's reason and cannot save without a money account", async () => {
    fetchMock.mockImplementation(async () =>
      new Response(JSON.stringify({ status: 400, code: "accounting.date_locked" }), { status: 400, headers: { "content-type": "application/problem+json" } }));
    const { unmount } = render(<CashForm locale="en" texts={texts} accounts={accounts} currency="EUR" kind="Payment" />);
    expect((screen.getByLabelText(texts.cashCounter.Payment) as HTMLSelectElement).value).toBe("pay");
    fireEvent.change(screen.getByLabelText(texts.cashAmount.replace("{currency}", "EUR")), { target: { value: "10" } });
    fireEvent.change(screen.getByLabelText(texts.entryDescription), { target: { value: "Supplier" } });
    fireEvent.click(screen.getByRole("button", { name: texts.cashSave }));
    expect(await screen.findByText(texts.accountingErrors.date_locked)).toBeTruthy();
    unmount();

    render(<CashForm locale="en" texts={texts} accounts={[general]} currency="EUR" kind="Expense" />);
    expect(screen.getByText(texts.cashNoMoneyAccounts)).toBeTruthy();
    expect((screen.getByRole("button", { name: texts.cashSave }) as HTMLButtonElement).disabled).toBe(true);
  });
});

describe("CashViews", () => {
  it("shows money balances linking to their transactions", () => {
    render(<MoneyBalances locale="en" texts={texts} accounts={[bank, gateways]} currency="EUR" />);
    const links = screen.getAllByRole("link");
    expect(links[0].getAttribute("href")).toBe("/en/admin/accounting/cash?accountId=bank");
    expect(within(links[0]).getByText("€1,200")).toBeTruthy();
    expect(within(links[1]).getByText("-€5").className).toContain("text-danger");
  });

  it("lists transactions with their entry, direction, fee and voided ones", () => {
    const page: CashPage = {
      total: 2, page: 1, pageSize: 30,
      items: [
        {
          id: "t2", kind: "Transfer", date: "2026-12-11", moneyAccountId: "gw", moneyAccountCode: "1120", moneyAccountName: "Gateways",
          counterAccountId: "bank", counterAccountCode: "1110", counterAccountName: "Bank", amount: 100, fee: 2.5, party: null, reference: "S-1",
          description: "Settlement", entryId: "e2", number: 8, voided: false,
        },
        {
          id: "t1", kind: "Receipt", date: "2026-12-10", moneyAccountId: "bank", moneyAccountCode: "1110", moneyAccountName: "Bank",
          counterAccountId: "cap", counterAccountCode: "3100", counterAccountName: "Capital", amount: 500, fee: 0, party: "Owner", reference: null,
          description: "Capital", entryId: "e1", number: 7, voided: true,
        },
      ],
    };
    render(<CashTable locale="en" texts={texts} page={page} currency="EUR" />);
    const rows = screen.getAllByRole("row");
    expect(within(rows[1]).getByRole("link", { name: "#8" }).getAttribute("href")).toBe("/en/admin/accounting/journal/e2");
    expect(within(rows[1]).getByText("Gateways → Bank")).toBeTruthy();
    expect(within(rows[1]).getByText(texts.cashFeeShort.replace("{amount}", "€2.50"))).toBeTruthy();
    expect(within(rows[2]).getByText("Capital → Bank")).toBeTruthy();
    expect(within(rows[2]).getByText(texts.cashVoided)).toBeTruthy();
    expect(within(rows[2]).getByText("Owner")).toBeTruthy();
  });

  it("says when nothing was booked", () => {
    render(<CashTable locale="en" texts={texts} page={{ items: [], total: 0, page: 1, pageSize: 30 }} currency="EUR" />);
    expect(screen.getByText(texts.cashEmpty)).toBeTruthy();
  });
});
