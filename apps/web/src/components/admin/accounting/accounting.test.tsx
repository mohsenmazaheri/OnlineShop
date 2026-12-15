// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { JournalEntryView, LedgerAccount } from "@/lib/account/session";
import en from "@/lib/i18n/dictionaries/en.json";

const { router } = vi.hoisted(() => ({ router: { refresh: vi.fn(), push: vi.fn() } }));
vi.mock("next/navigation", () => ({ useRouter: () => router }));

import { EntryDetails, JournalTable, TrialBalanceTable } from "./AccountingViews";
import { AccountingLockForm, AccountsEditor } from "./AccountsEditor";
import { EntryEditor, ReverseEntryForm } from "./EntryEditor";

const texts = en.admin;
const fetchMock = vi.fn();
beforeEach(() => {
  fetchMock.mockReset();
  fetchMock.mockImplementation(async () => new Response(JSON.stringify("0190a1b2-0000-7000-8000-000000000010")));
  router.refresh.mockReset();
  router.push.mockReset();
  vi.stubGlobal("fetch", fetchMock);
  vi.stubGlobal("confirm", () => true);
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const account = (over: Partial<LedgerAccount>): LedgerAccount => ({
  id: "a1", code: "1110", name: "Bank", type: "Asset", parentId: "g1", isPostable: true, isActive: true, isContra: false,
  systemRole: null, depth: 1, debit: 0, credit: 0, balance: 0, isMoney: false, ...over,
});
const assets = account({ id: "g1", code: "1", name: "Assets", parentId: null, isPostable: false, depth: 0, balance: 1500 });
const bank = account({ id: "a1", balance: 1500, systemRole: "bank" });
const savings = account({ id: "a2", code: "1111", name: "Savings" });
const capital = account({ id: "c1", code: "3100", name: "Capital", type: "Equity", parentId: "g3" });

const call = (n: number) => {
  const [url, init] = fetchMock.mock.calls[n] as unknown as [string, RequestInit];
  return { url, method: init.method, body: init.body ? JSON.parse(String(init.body)) : undefined };
};

describe("AccountsEditor", () => {
  it("shows the tree with balances and the shop's own accounts", () => {
    render(<AccountsEditor locale="en" texts={texts} accounts={[assets, bank, savings]} currency="EUR" canManage />);
    const rows = screen.getAllByRole("row");
    expect(within(rows[1]).getByText("Assets")).toBeTruthy();
    expect(within(rows[2]).getByText(texts.accountRole)).toBeTruthy();
    expect(within(rows[2]).getByText("€1,500")).toBeTruthy();
    // The shop's own account cannot be deleted; another can.
    expect(within(rows[2]).queryByRole("button", { name: texts.accountDelete })).toBeNull();
    expect(within(rows[3]).getByRole("button", { name: texts.accountDelete })).toBeTruthy();
  });

  it("adds an account under a header of its kind and deletes one", async () => {
    render(<AccountsEditor locale="en" texts={texts} accounts={[assets, bank, savings]} currency="EUR" canManage />);
    fireEvent.click(screen.getByRole("button", { name: texts.accountAdd }));
    fireEvent.change(screen.getByLabelText(texts.accountType), { target: { value: "Asset" } });
    fireEvent.change(screen.getByLabelText(texts.accountCode), { target: { value: "1112" } });
    fireEvent.change(screen.getByLabelText(texts.accountName), { target: { value: "Petty cash" } });
    // Only an asset account can be a money account.
    fireEvent.click(screen.getByLabelText(texts.accountMoney));
    fireEvent.click(screen.getByRole("button", { name: texts.accountSave }));
    await waitFor(() => expect(router.refresh).toHaveBeenCalled());
    expect(call(0)).toEqual({
      url: "/api/v1/admin/accounting/accounts", method: "POST",
      body: { code: "1112", name: "Petty cash", type: "Asset", parentId: "g1", isPostable: true, isActive: true, isContra: false, isMoney: true },
    });

    fireEvent.click(within(screen.getAllByRole("row")[3]).getByRole("button", { name: texts.accountDelete }));
    await waitFor(() => expect(call(1)).toEqual({ url: "/api/v1/admin/accounting/accounts/a2", method: "DELETE", body: undefined }));
  });

  it("only reads without accounting.manage, and closes the books up to a date", async () => {
    const { unmount } = render(<AccountsEditor locale="en" texts={texts} accounts={[assets, bank]} currency="EUR" canManage={false} />);
    expect(screen.queryByRole("button")).toBeNull();
    unmount();

    render(<AccountingLockForm texts={texts} lockedUntil="2026-11-30" automaticFrom="2026-12-15" />);
    fireEvent.change(screen.getByLabelText(texts.lockDate), { target: { value: "2026-12-31" } });
    expect((screen.getByLabelText(texts.automaticFrom) as HTMLInputElement).value).toBe("2026-12-15");
    fireEvent.click(screen.getByRole("button", { name: texts.lockSave }));
    expect(await screen.findByText(texts.saved)).toBeTruthy();
    expect(call(0)).toEqual({ url: "/api/v1/admin/accounting/settings", method: "PUT", body: { lockedUntil: "2026-12-31", automaticFrom: "2026-12-15" } });
  });
});

const draft = (over: Partial<JournalEntryView> = {}): JournalEntryView => ({
  id: "e1", number: null, date: "2026-12-10", description: "Capital", status: "Draft", sourceKey: null, automatic: false,
  reversesId: null, reversesNumber: null, reversedById: null, reversedByNumber: null, postedUtc: null, total: 1000,
  lines: [
    { accountId: "a1", accountCode: "1110", accountName: "Bank", debit: 1000, credit: 0, memo: null, currency: null, currencyAmount: null },
    { accountId: "c1", accountCode: "3100", accountName: "Capital", debit: 0, credit: 1000, memo: "owner", currency: null, currencyAmount: null },
  ],
  canEdit: true, canReverse: false, ...over,
});

describe("EntryEditor", () => {
  it("shows the difference while typing and saves a new draft", async () => {
    render(<EntryEditor locale="en" texts={texts} accounts={[bank, capital]} currency="EUR" />);
    fireEvent.change(screen.getByLabelText(texts.entryDescription), { target: { value: "Owner pays in" } });
    fireEvent.change(screen.getByLabelText(`${texts.entryAccount} 1`), { target: { value: "a1" } });
    fireEvent.change(screen.getByLabelText(`${texts.entryDebit} 1`), { target: { value: "1,000" } });
    fireEvent.change(screen.getByLabelText(`${texts.entryAccount} 2`), { target: { value: "c1" } });
    fireEvent.change(screen.getByLabelText(`${texts.entryCredit} 2`), { target: { value: "900" } });
    expect(screen.getByRole("status").textContent).toBe(texts.entryDifference.replace("{amount}", "€100"));
    fireEvent.change(screen.getByLabelText(`${texts.entryCredit} 2`), { target: { value: "۱۰۰۰" } });
    expect(screen.getByRole("status").textContent).toBe(texts.entryBalanced);
    // New drafts cannot be posted before they are saved.
    expect(screen.queryByRole("button", { name: texts.entryPost })).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: texts.entrySaveDraft }));
    await waitFor(() => expect(router.push).toHaveBeenCalledWith("/en/admin/accounting/journal/0190a1b2-0000-7000-8000-000000000010"));
    expect(call(0).body).toMatchObject({
      description: "Owner pays in",
      lines: [{ accountId: "a1", debit: 1000, credit: 0, memo: null }, { accountId: "c1", debit: 0, credit: 1000, memo: null }],
    });
    expect(call(0).method).toBe("POST");
  });

  it("posts a saved balanced draft, or deletes it", async () => {
    render(<EntryEditor locale="en" texts={texts} accounts={[bank, capital]} currency="EUR" entry={draft()} />);
    expect((screen.getByLabelText(`${texts.entryMemo} 2`) as HTMLInputElement).value).toBe("owner");
    fireEvent.click(screen.getByRole("button", { name: texts.entryPost }));
    await waitFor(() => expect(router.refresh).toHaveBeenCalled());
    expect(call(0)).toMatchObject({ url: "/api/v1/admin/accounting/entries/e1/post", method: "POST" });

    // A change must be saved before posting.
    fireEvent.change(screen.getByLabelText(`${texts.entryDebit} 1`), { target: { value: "999" } });
    expect((screen.getByRole("button", { name: texts.entryPost }) as HTMLButtonElement).disabled).toBe(true);

    fireEvent.click(screen.getByRole("button", { name: texts.entryDeleteDraft }));
    await waitFor(() => expect(router.push).toHaveBeenCalledWith("/en/admin/accounting/journal"));
    expect(call(1)).toMatchObject({ url: "/api/v1/admin/accounting/entries/e1", method: "DELETE" });
  });

  it("reverses a posted entry with a reason", async () => {
    render(<ReverseEntryForm texts={texts} entryId="e1" />);
    fireEvent.click(screen.getByRole("button", { name: texts.entryReverse }));
    fireEvent.change(screen.getByLabelText(texts.entryReverseReason), { target: { value: "wrong account" } });
    fireEvent.click(screen.getByRole("button", { name: texts.entryReverse }));
    await waitFor(() => expect(router.refresh).toHaveBeenCalled());
    expect(call(0).url).toBe("/api/v1/admin/accounting/entries/e1/reverse");
    expect(call(0).body.reason).toBe("wrong account");
  });
});

describe("accounting views", () => {
  it("lists the journal with each entry's kind", () => {
    render(
      <JournalTable
        locale="en"
        texts={texts}
        currency="EUR"
        page={{
          items: [
            { id: "d", number: null, date: "2026-12-12", description: "Draft rent", status: "Draft", total: 30, automatic: false, reversed: false, isReversal: false },
            { id: "p", number: 7, date: "2026-12-10", description: "Order 1001", status: "Posted", total: 121, automatic: true, reversed: true, isReversal: false },
          ],
          total: 2, page: 1, pageSize: 30,
        }}
      />,
    );
    expect(screen.getByRole("link", { name: "Order 1001" }).getAttribute("href")).toBe("/en/admin/accounting/journal/p");
    expect(screen.getByText("#7")).toBeTruthy();
    expect(screen.getByText(texts.entryAutomatic)).toBeTruthy();
    expect(screen.getByText(texts.entryReversed)).toBeTruthy();
    expect(screen.getByText(texts.entryStatus.Draft)).toBeTruthy();
  });

  it("shows a posted entry with its reversal and the trial balance totals", () => {
    render(
      <EntryDetails
        locale="en"
        texts={texts}
        currency="EUR"
        entry={draft({ status: "Posted", number: 1, postedUtc: "2026-12-10T09:00:00Z", reversedById: "r", reversedByNumber: 2, canEdit: false, canReverse: false })}
      />,
    );
    expect(screen.getByRole("link", { name: texts.entryReversedBy.replace("{number}", "2") }).getAttribute("href")).toBe("/en/admin/accounting/journal/r");
    expect(screen.getAllByText("€1,000").length).toBe(4);
    cleanup();

    render(
      <TrialBalanceTable
        locale="en"
        texts={texts}
        trial={{
          asOf: "2026-12-15", currency: "EUR", totalDebit: 120, totalCredit: 120,
          rows: [
            { accountId: "a1", code: "1110", name: "Bank", type: "Asset", debit: 110, credit: 30, debitBalance: 80, creditBalance: 0 },
            { accountId: "s", code: "4100", name: "Sales", type: "Income", debit: 0, credit: 120, debitBalance: 0, creditBalance: 120 },
          ],
        }}
      />,
    );
    expect(screen.getAllByText("€120").length).toBe(4);
    expect(screen.getByText("€80")).toBeTruthy();
  });
});
