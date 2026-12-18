// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CustomerDetails, CustomerListPage } from "@/lib/account/session";
import en from "@/lib/i18n/dictionaries/en.json";
import fa from "@/lib/i18n/dictionaries/fa.json";

const { router } = vi.hoisted(() => ({ router: { refresh: vi.fn() } }));
vi.mock("next/navigation", () => ({ useRouter: () => router }));

import { CustomerList, CustomerView } from "./CustomersAdmin";

const fetchMock = vi.fn();
const confirmMock = vi.fn(() => true);
beforeEach(() => {
  fetchMock.mockReset();
  fetchMock.mockImplementation(async () => new Response("true"));
  router.refresh.mockReset();
  confirmMock.mockReset();
  confirmMock.mockReturnValue(true);
  vi.stubGlobal("fetch", fetchMock);
  vi.stubGlobal("confirm", confirmMock);
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const page: CustomerListPage = {
  items: [
    { id: "u1", name: "Sara", email: "sara@example.com", phoneNumber: "+989121234567", createdUtc: "2026-11-01T10:00:00Z", suspended: true, orders: 3 },
    { id: "u2", name: null, email: null, phoneNumber: "+989351112233", createdUtc: "2026-10-01T10:00:00Z", suspended: false, orders: 0 },
  ],
  page: 1,
  pageSize: 30,
  total: 2,
};

const customer = (over: Partial<CustomerDetails> = {}): CustomerDetails => ({
  id: "u1",
  name: "Sara",
  email: "sara@example.com",
  emailConfirmed: true,
  phoneNumber: "+989121234567",
  phoneNumberConfirmed: false,
  createdUtc: "2026-11-01T10:00:00Z",
  suspended: false,
  orderCount: 60,
  orders: [{ number: 1012, status: "Paid", total: 1250000, currency: "IRR", currencySymbol: "ریال", createdUtc: "2026-12-01T10:00:00Z" }],
  addresses: [
    { id: "a1", label: null, recipientName: "Sara", phoneNumber: "+989121234567", countryCode: "IR", region: null, city: "Tehran", line1: "Valiasr 10", line2: null, postalCode: null, isDefault: true },
  ],
  ...over,
});

describe("CustomerList", () => {
  it("links each customer, marks suspended ones and counts orders in the reader's digits", () => {
    render(<CustomerList locale="fa" texts={fa.admin} paging={fa.messages.admin} page={page} filters={{ status: "", q: "" }} />);

    expect(screen.getByRole("link", { name: /Sara/ }).getAttribute("href")).toBe("/fa/admin/customers/u1");
    expect(screen.getByText(fa.admin.customersSuspended)).toBeTruthy();
    expect(screen.getByRole("link", { name: /Sara/ }).textContent).toContain("۳ سفارش");
    // Without a name or email, the phone number names the customer.
    expect(screen.getAllByText("+989351112233").length).toBeGreaterThan(0);
  });

  it("says when nothing was found", () => {
    render(<CustomerList locale="en" texts={en.admin} paging={en.messages.admin} page={{ ...page, items: [], total: 0 }} filters={{ status: "", q: "x" }} />);
    expect(screen.getByText(en.admin.customersEmpty)).toBeTruthy();
  });
});

describe("CustomerView", () => {
  it("shows contact details, orders as money and addresses, and notes more orders", () => {
    render(<CustomerView locale="en" texts={en.admin} orderTexts={en.orders} customer={customer()} canManage={false} />);

    expect(screen.getByRole("heading", { name: "Sara" })).toBeTruthy();
    expect(screen.getByText(`(${en.admin.customersNotConfirmed})`)).toBeTruthy();
    expect(screen.getByRole("link", { name: "Order 1012" }).getAttribute("href")).toBe("/en/admin/orders/1012");
    expect(screen.getByText("1,250,000 ریال")).toBeTruthy();
    expect(screen.getByText(en.admin.customersOrdersMore.replace("{shown}", "1").replace("{count}", "60"))).toBeTruthy();
    expect(screen.getByText(/Valiasr 10/)).toBeTruthy();
    // Viewing only (customers.view): no suspension button.
    expect(screen.queryByRole("button")).toBeNull();
  });

  it("suspends after a confirmation and lets a suspended customer in again", async () => {
    const { rerender } = render(<CustomerView locale="en" texts={en.admin} orderTexts={en.orders} customer={customer()} canManage />);
    confirmMock.mockReturnValueOnce(false);
    fireEvent.click(screen.getByRole("button", { name: en.admin.customersSuspend }));
    expect(fetchMock).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole("button", { name: en.admin.customersSuspend }));
    await waitFor(() => expect(router.refresh).toHaveBeenCalled());
    expect(fetchMock.mock.calls[0][0]).toBe("/api/v1/admin/customers/u1/suspend");

    rerender(<CustomerView locale="en" texts={en.admin} orderTexts={en.orders} customer={customer({ suspended: true })} canManage />);
    expect(screen.getByText(en.admin.customersSuspendedNote)).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: en.admin.customersReactivate }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2));
    expect(fetchMock.mock.calls[1][0]).toBe("/api/v1/admin/customers/u1/reactivate");
  });

  it("explains a refusal", async () => {
    fetchMock.mockImplementation(async () => new Response(JSON.stringify({ code: "customer.already_suspended" }), { status: 409 }));
    render(<CustomerView locale="en" texts={en.admin} orderTexts={en.orders} customer={customer()} canManage />);
    fireEvent.click(screen.getByRole("button", { name: en.admin.customersSuspend }));
    expect(await screen.findByText(en.admin.customerErrors.already_suspended)).toBeTruthy();
  });
});
