// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import en from "@/lib/i18n/dictionaries/en.json";
import { OrderDetails } from "./OrderDetails";
import { PayButton } from "./PayButton";
import { PaymentNotice } from "./PaymentNotice";
import { sampleOrder } from "./orders.test";

const fetchMock = vi.fn();
const assign = vi.fn();

beforeEach(() => {
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
  Object.defineProperty(window, "location", { configurable: true, value: { ...window.location, assign, href: "http://localhost/" } });
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const gateways = [
  { key: "zarinpal", name: "ZarinPal" },
  { key: "test", name: "Test payment" },
];

describe("PayButton", () => {
  it("starts the payment with the chosen gateway and goes there", async () => {
    fetchMock.mockImplementation(async () => new Response(JSON.stringify({ url: "https://pay.test/A1", method: "Get", fields: {} })));
    render(<PayButton locale="en" endpoint="/api/v1/account/orders/1001/payments" gateways={gateways} texts={en.orders} errors={en.orders.errors} />);

    fireEvent.click(screen.getByRole("radio", { name: en.orders.gateways.test }));
    fireEvent.click(screen.getByRole("button", { name: en.orders.payNow }));
    expect(await screen.findByRole("button", { name: en.orders.payGoing })).toBeTruthy();
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect([url, JSON.parse(String(init.body))]).toEqual(["/api/v1/account/orders/1001/payments", { gateway: "test", locale: "en" }]);
    expect(assign).toHaveBeenCalledWith("https://pay.test/A1");
  });

  it("names the only gateway on the button and says why it could not start", async () => {
    fetchMock.mockImplementation(async () => new Response(JSON.stringify({ code: "payment.not_payable" }), { status: 409 }));
    render(<PayButton locale="en" endpoint="/api/v1/orders/1001/payments?key=k" gateways={[gateways[0]]} texts={en.orders} errors={en.orders.errors} />);

    expect(screen.queryByRole("radio")).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: `${en.orders.payNow} (${en.orders.gateways.zarinpal})` }));
    expect(await screen.findByText(en.orders.errors.not_payable)).toBeTruthy();
    expect(assign).not.toHaveBeenCalled();
  });

  it("shows nothing without gateways", () => {
    const { container } = render(<PayButton locale="en" endpoint="/api/v1/account/orders/1001/payments" gateways={[]} texts={en.orders} errors={en.orders.errors} />);
    expect(container.textContent).toBe("");
  });
});

describe("payments on the order page", () => {
  it("tells the customer how the payment went", () => {
    render(<PaymentNotice outcome="paid" texts={en.orders} />);
    expect(screen.getByRole("status").textContent).toBe(en.orders.paymentNotice.paid);
    cleanup();
    render(<PaymentNotice outcome="failed" texts={en.orders} />);
    expect(screen.getByRole("alert").textContent).toBe(en.orders.paymentNotice.failed);
    cleanup();
    const { container } = render(<PaymentNotice outcome={null} texts={en.orders} />);
    expect(container.textContent).toBe("");
  });

  it("lists the payments with their reference; staff also see why one failed", () => {
    const order = sampleOrder({
      payments: [
        { id: "p1", refundableOnline: 0, startedUtc: "2026-11-27T09:01:00Z", gateway: "zarinpal", gatewayName: "ZarinPal", amount: 185, currency: "EUR", status: "Failed", transactionId: null, cardMask: null, failure: "-51" },
        { id: "p2", refundableOnline: 0, startedUtc: "2026-11-27T09:03:00Z", gateway: "zarinpal", gatewayName: "ZarinPal", amount: 185, currency: "EUR", status: "Succeeded", transactionId: "A00012", cardMask: "6037-99**-****-1234", failure: null },
      ],
    });
    render(<OrderDetails order={order} locale="en" texts={en.orders} staff />);
    const section = screen.getByRole("region", { name: en.orders.paymentsTitle });
    expect(section.textContent).toContain(`${en.orders.gateways.zarinpal} · ${en.orders.paymentStatus.Succeeded}`);
    expect(section.textContent).toContain("A00012");
    expect(section.textContent).toContain("6037-99**-****-1234");
    expect(section.textContent).toContain("-51");
  });
});
