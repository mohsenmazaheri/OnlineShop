import { describe, expect, it } from "vitest";
import { contactStatuses, isOrderMessage, linkToken, listSearch, newsletterStatuses, readListFilters, splitHistory, unsubscribeEndpoint, unsubscribeList } from "./messages";

describe("admin list filters", () => {
  it("keep a known status, a trimmed search and a positive page", () => {
    expect(readListFilters({ status: "Answered", q: "  ali ", page: "3" }, contactStatuses)).toEqual({ filters: { status: "Answered", q: "ali" }, page: 3 });
    expect(readListFilters({ status: "Spam", page: "-4" }, contactStatuses)).toEqual({ filters: { status: "", q: "" }, page: 1 });
    expect(readListFilters({ status: ["Pending", "Confirmed"] }, newsletterStatuses).filters.status).toBe("Pending");
  });

  it("write only what is set", () => {
    expect(listSearch({ status: "", q: "" })).toBe("");
    expect(listSearch({ status: "New", q: "a b" }, 2)).toBe("status=New&q=a+b&page=2");
  });
});

describe("unsubscribe links", () => {
  it("know the two lists and their endpoints", () => {
    expect(unsubscribeList("newsletter")).toBe("newsletter");
    expect(unsubscribeList("alerts")).toBe("alerts");
    expect(unsubscribeList("orders")).toBeNull();
    expect(unsubscribeEndpoint("alerts")).toBe("/api/v1/alerts/unsubscribe");
    expect(unsubscribeEndpoint("newsletter")).toBe("/api/v1/newsletter/unsubscribe");
  });

  it("accept only token-shaped values", () => {
    expect(linkToken("CfDJ8AAAAAAAAAAAAAAAAAAAAACD-qJ_G8Bt")).toBe("CfDJ8AAAAAAAAAAAAAAAAAAAAACD-qJ_G8Bt");
    expect(linkToken("short")).toBeNull();
    expect(linkToken("<script>alert(1)</script>aaaaaaaaaaaa")).toBeNull();
    expect(linkToken(undefined)).toBeNull();
  });
});

describe("order conversations", () => {
  const at = "2026-12-16T09:00:00Z";
  const history = [
    { kind: "Placed", text: null, atUtc: at, byStaff: false, isInternal: false },
    { kind: "CustomerMessage", text: "Gift wrap?", atUtc: at, byStaff: false, isInternal: false },
    { kind: "StaffMessage", text: null, atUtc: at, byStaff: true, isInternal: false },
    { kind: "StaffMessage", text: "Yes", atUtc: at, byStaff: true, isInternal: false },
  ];

  it("are taken out of the history, erased texts dropped", () => {
    const { messages, events } = splitHistory(history);
    expect(messages.map((m) => m.text)).toEqual(["Gift wrap?", "Yes"]);
    expect(events.map((e) => e.kind)).toEqual(["Placed"]);
    expect(isOrderMessage({ kind: "TrackingSet" })).toBe(false);
  });
});
