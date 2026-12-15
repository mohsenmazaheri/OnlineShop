// @vitest-environment jsdom
import { cleanup, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { DashboardView } from "@/lib/account/session";
import en from "@/lib/i18n/dictionaries/en.json";
import { DashboardPanel } from "./Dashboard";

afterEach(cleanup);

const days = Array.from({ length: 30 }, (_, i) => {
  const date = new Date(Date.UTC(2026, 10, 16 + i)).toISOString().slice(0, 10);
  return { date, sales: i === 29 ? 100 : i === 26 ? 5 : 0, orders: i === 29 || i === 26 ? 1 : 0 };
});

const full: DashboardView = {
  sales: {
    currency: "EUR", today: 100, todayOrders: 1, last30: 125, last30Orders: 3, previous30: 100, averageOrder: 41.67, refunds30: 20, days,
    topProducts: [{ productId: "p1", productNumber: 1001, name: "Phone X", quantity: 2, revenue: 100 }],
  },
  orders: {
    awaitingPayment: 2, toShip: 1, readyForPickup: 0, returnsRequested: 0, returnsToReceive: 0,
    recent: [{ number: 1004, orderedUtc: "2026-12-15T08:00:00Z", recipientName: "Sara", status: "Paid", total: 5000, currency: "IRT", currencySymbol: "Toman" }],
  },
  stock: { lowStock: 3, outOfStock: 0 },
  reviewsPending: 1,
};

const view = (data: DashboardView) => render(<DashboardPanel locale="en" texts={en.admin} orderTexts={en.orders} data={data} />);

describe("DashboardPanel", () => {
  it("shows sales against the month before, a bar per day with its title, and a table for screen readers", () => {
    const { container } = view(full);
    expect(screen.getByText("€125")).toBeTruthy();
    expect(screen.getByText("+25% against the 30 days before").className).toContain("text-success");
    expect(container.querySelectorAll("svg rect.fill-primary")).toHaveLength(2);
    const titles = [...container.querySelectorAll("svg title")].map((t) => t.textContent);
    expect(titles).toHaveLength(30);
    expect(titles[29]).toBe("Dec 15, 2026: €100 · 1 orders");
    expect(container.querySelectorAll("table.sr-only tr")).toHaveLength(30);
  });

  it("links what waits only when there is something, and lists best sellers and latest orders", () => {
    view(full);
    const todo = screen.getByRole("heading", { name: en.admin.dashboardTodo }).closest("section")!;
    expect(within(todo).getByRole("link", { name: /Orders awaiting payment/ }).getAttribute("href")).toBe("/en/admin/orders?status=Pending");
    expect(within(todo).getByRole("link", { name: /minimum stock/ }).getAttribute("href")).toBe("/en/admin/inventory?onlyLow=true");
    expect(within(todo).queryByRole("link", { name: /out of stock/ })).toBeNull();
    expect(screen.getByRole("link", { name: /Phone X/ }).getAttribute("href")).toBe("/en/admin/products/1001");
    expect(screen.getByRole("link", { name: /Sara/ }).getAttribute("href")).toBe("/en/admin/orders/1004");
    expect(screen.getByText("5,000 Toman")).toBeTruthy();
  });

  it("leaves out the parts without permission and says when nothing came before", () => {
    view({ sales: { ...full.sales!, previous30: 0, topProducts: [] }, orders: null, stock: null, reviewsPending: null });
    expect(screen.getByText(en.admin.dashboardNoPrevious)).toBeTruthy();
    expect(screen.getByText(en.admin.dashboardNoSales)).toBeTruthy();
    expect(screen.queryByRole("heading", { name: en.admin.dashboardTodo })).toBeNull();
    expect(screen.queryByRole("heading", { name: en.admin.dashboardRecent })).toBeNull();
  });
});
