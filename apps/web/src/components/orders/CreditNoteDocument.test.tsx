// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { CreditNoteView, OrderView } from "@/lib/account/session";
import en from "@/lib/i18n/dictionaries/en.json";

vi.mock("next/navigation", () => ({ useRouter: () => ({ refresh: vi.fn() }) }));

import { CreditNoteDocument } from "./CreditNoteDocument";
import { OrderDetails } from "./OrderDetails";
import { sampleOrder } from "./orders.test";

afterEach(cleanup);

const refunded = (over: Partial<OrderView> = {}): OrderView =>
  sampleOrder({
    status: "Completed",
    invoice: { number: 7, issuedUtc: "2026-11-27T10:00:00Z" },
    refunds: [{ atUtc: "2026-12-01T10:00:00Z", amount: 55, method: "Card", note: null, returnNumber: 2, creditNote: 4 }],
    refundedTotal: 55,
    ...over,
  });

const note = (over: Partial<CreditNoteView> = {}): CreditNoteView => ({
  number: 4,
  issuedUtc: "2026-12-01T10:00:00Z",
  invoiceNumber: 7,
  invoiceIssuedUtc: "2026-11-27T10:00:00Z",
  sellerName: "",
  sellerAddress: "Valiasr 1",
  sellerTaxNumber: "IR-123",
  amount: 55,
  tax: 5,
  method: "Card",
  returnNumber: 2,
  lines: [{ name: "Orvia X1", variantLabel: null, sku: "DEMO-PHN-001", quantity: 1, unitPrice: 55, lineTotal: 55 }],
  order: refunded(),
  ...over,
});

describe("CreditNoteDocument", () => {
  it("shows the invoice it corrects, the returned items and the amount with its tax", () => {
    render(<CreditNoteDocument note={note()} locale="en" shopName="Test Shop" texts={en.orders} />);

    expect(screen.getByText("Test Shop")).toBeTruthy();
    expect(screen.getByText("IR-123")).toBeTruthy();
    expect(screen.getByText(en.orders.creditNoteText.replace("{invoice}", "7"))).toBeTruthy();
    expect(screen.getByText("R-2")).toBeTruthy();
    expect(screen.getByRole("table", { name: en.orders.creditNoteItems })).toBeTruthy();
    expect(screen.getByRole("cell", { name: "DEMO-PHN-001" })).toBeTruthy();
    expect(screen.getByText(en.orders.creditNoteNet)).toBeTruthy();
    expect(screen.getByText("€50")).toBeTruthy();
    expect(screen.getByText("€5")).toBeTruthy();
    expect(screen.getByText(en.orders.invoiceTaxIncluded.replace("{rate}", "10"))).toBeTruthy();
  });

  it("leaves out the items and the tax lines when there are none", () => {
    render(<CreditNoteDocument note={note({ lines: [], tax: 0, returnNumber: null, sellerName: "Sara Trading" })} locale="en" shopName="Test Shop" texts={en.orders} />);

    expect(screen.getByText("Sara Trading")).toBeTruthy();
    expect(screen.queryByRole("table")).toBeNull();
    expect(screen.queryByText(en.orders.creditNoteNet)).toBeNull();
    expect(screen.queryByText(en.orders.creditNoteReturn)).toBeNull();
    expect(screen.getByText(en.orders.creditNoteAmount)).toBeTruthy();
  });
});

describe("OrderDetails credit note link", () => {
  it("links a refund to its credit note in the same view", () => {
    render(<OrderDetails order={refunded()} locale="en" texts={en.orders} creditNoteHref={(n) => `/en/account/orders/1001/credit-notes/${n}`} />);
    const link = screen.getByRole("link", { name: en.orders.creditNoteLink.replace("{number}", "4") });
    expect(link.getAttribute("href")).toBe("/en/account/orders/1001/credit-notes/4");
  });

  it("shows no link while the credit note is not issued", () => {
    const order = refunded({ refunds: [{ atUtc: "2026-12-01T10:00:00Z", amount: 55, method: "Card", note: null, returnNumber: null, creditNote: null }] });
    render(<OrderDetails order={order} locale="en" texts={en.orders} creditNoteHref={(n) => `/x/${n}`} />);
    expect(screen.queryByRole("link", { name: /Credit note/ })).toBeNull();
  });
});
