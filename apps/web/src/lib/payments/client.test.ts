// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";

vi.mock("server-only", () => ({}));

import { followPaymentRedirect, gatewayLabel, paymentEndpoint, paymentOutcome } from "./client";
import { getPaymentGateways } from "./server";

describe("payment helpers", () => {
  it("reads the outcome the shop sends back, nothing else", () => {
    expect(paymentOutcome("paid")).toBe("paid");
    expect(paymentOutcome("pending")).toBe("pending");
    expect(paymentOutcome("hacked")).toBeNull();
    expect(paymentOutcome(["paid"])).toBeNull();
    expect(paymentOutcome(undefined)).toBeNull();
  });

  it("starts the payment where the order is reached: the account, or the guest link with its key", () => {
    expect(paymentEndpoint("account/orders/1001")).toBe("/api/v1/account/orders/1001/payments");
    expect(paymentEndpoint("order/1001?key=CfDJ8%2Fab")).toBe("/api/v1/orders/1001/payments?key=CfDJ8%2Fab");
    expect(paymentEndpoint("order/1001")).toBeNull();
    expect(paymentEndpoint("../admin")).toBeNull();
  });

  it("names a gateway in the page's language, else by its own name", () => {
    expect(gatewayLabel({ key: "zarinpal", name: "ZarinPal" }, { zarinpal: "زرین‌پال" })).toBe("زرین‌پال");
    expect(gatewayLabel({ key: "new", name: "New Pay" }, {})).toBe("New Pay");
  });

  it("goes to the gateway's address, or posts its form", () => {
    const navigate = vi.fn();
    expect(followPaymentRedirect({ url: "https://pay.test/start/A1", method: "Get", fields: {} }, document, navigate)).toBe(true);
    expect(navigate).toHaveBeenCalledWith("https://pay.test/start/A1");

    const submit = vi.spyOn(HTMLFormElement.prototype, "submit").mockImplementation(() => {});
    expect(followPaymentRedirect({ url: "https://bank.test/pay", method: "Post", fields: { RefId: "R 1" } }, document, navigate)).toBe(true);
    const form = document.querySelector("form")!;
    expect([form.method, form.action, (form.elements.namedItem("RefId") as HTMLInputElement).value]).toEqual(["post", "https://bank.test/pay", "R 1"]);
    expect(submit).toHaveBeenCalled();

    // Never a script address.
    expect(followPaymentRedirect({ url: "javascript:alert(1)", method: "Get", fields: {} }, document, navigate)).toBe(false);
    expect(navigate).toHaveBeenCalledTimes(1);
  });
});

describe("getPaymentGateways", () => {
  it("asks for the currency's gateways and offers none when the API fails", async () => {
    const fetchImpl = vi.fn(async () => new Response(JSON.stringify([{ key: "test", name: "Test payment" }])));
    expect(await getPaymentGateways("EUR", fetchImpl)).toEqual([{ key: "test", name: "Test payment" }]);
    expect(String((fetchImpl.mock.calls[0] as unknown as [string])[0])).toContain("/api/v1/payments/gateways?currency=EUR");
    expect(await getPaymentGateways("EUR", vi.fn(async () => new Response("", { status: 500 })))).toEqual([]);
  });
});
