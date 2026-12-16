import { describe, expect, it, vi } from "vitest";
import { pageViewBody, sendNotFound, sendPageView, shouldCount } from "./page-view";

describe("page views", () => {
  it("counts shop pages but not personal ones", () => {
    expect(shouldCount("/fa")).toBe(true);
    expect(shouldCount("/en/p/1006/lamp")).toBe(true);
    expect(shouldCount("/fa/account/orders")).toBe(false);
    expect(shouldCount("/fa/admin")).toBe(false);
    expect(shouldCount("/fa/order/1001")).toBe(false);
    expect(shouldCount("/sitemap.xml")).toBe(false);
  });

  it("sends the referrer only with the landing page", () => {
    expect(pageViewBody("/fa", "https://google.com/", true)).toEqual({ path: "/fa", referrer: "https://google.com/", landing: true });
    expect(pageViewBody("/fa/c/x", "https://google.com/", false)).toEqual({ path: "/fa/c/x", referrer: null, landing: false });
  });

  it("posts the view without waiting and ignores failures", () => {
    const fetchMock = vi.fn().mockRejectedValue(new Error("offline"));
    sendPageView("/fa", "", true, fetchMock);
    sendPageView("/fa/account", "", true, fetchMock);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect([url, init.method, init.keepalive, JSON.parse(init.body as string)]).toEqual(["/api/v1/analytics/views", "POST", true, { path: "/fa", referrer: null, landing: true }]);
  });

  it("reports a not-found address with its referrer", () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 204 }));
    sendNotFound("/fa/p/9/old", "", fetchMock);
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect([url, JSON.parse(init.body as string)]).toEqual(["/api/v1/analytics/not-found", { path: "/fa/p/9/old", referrer: null }]);
  });
});
