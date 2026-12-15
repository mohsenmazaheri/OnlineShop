// @vitest-environment jsdom
import { cleanup, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { AuditPage } from "@/lib/account/session";
import en from "@/lib/i18n/dictionaries/en.json";
import { ChangeLog, ChangeLogFilters } from "./ChangeLog";

afterEach(cleanup);

const texts = en.admin;
const none = { from: "", to: "", actor: "", entity: "", action: "" as const, q: "" };

const page: AuditPage = {
  items: [
    {
      id: "a1", utc: "2026-12-15T09:00:00Z", actorUserId: "u-1", actorName: "owner@shop.test", action: "Updated", entityType: "Product", entityId: "p-1",
      label: "Phone X", request: "PUT /api/v1/admin/products/p-1",
      changes: [{ property: "Price", before: "10", after: "12" }, { property: "Translations[en].Name", before: null, after: "<b>Phone</b>" }],
    },
    {
      id: "a2", utc: "2026-12-15T08:00:00Z", actorUserId: "u-2", actorName: null, action: "Updated", entityType: "Order", entityId: "o-1",
      label: "1001", request: "POST /api/v1/admin/orders/1001/ship", changes: [{ property: "TrackingCode", before: null, after: "•••" }],
    },
    { id: "a3", utc: "2026-12-14T08:00:00Z", actorUserId: "u-1", actorName: "owner@shop.test", action: "Deleted", entityType: "OddThing", entityId: "x", label: null, request: null, changes: [] },
  ],
  total: 120, page: 2, pageSize: 50, entityTypes: ["OddThing", "Product"], actors: [{ userId: "u-1", name: "owner@shop.test" }, { userId: "u-2", name: null }],
};

describe("ChangeLog", () => {
  it("shows who changed what with values before and after, as plain text", () => {
    const { container } = render(<ChangeLog locale="en" texts={texts} filters={none} page={page} path="/en/admin/audit" />);
    const first = container.querySelectorAll("li")[0];
    expect(within(first as HTMLElement).getByText("owner@shop.test")).toBeTruthy();
    expect(within(first as HTMLElement).getByText("changed")).toBeTruthy();
    expect(within(first as HTMLElement).getByText("Phone X")).toBeTruthy();
    expect(within(first as HTMLElement).getByText("2 values")).toBeTruthy();
    expect(within(first as HTMLElement).getByText("<b>Phone</b>")).toBeTruthy();
    expect(container.querySelector("b")).toBeNull();
    expect(screen.getByText(texts.changeLogHidden)).toBeTruthy();
    expect(screen.getByText("u-2")).toBeTruthy();
    expect(screen.getByText("OddThing")).toBeTruthy();
    // The id is written once: inside the request when it is there, else after it.
    expect(screen.getByText("PUT /api/v1/admin/products/p-1")).toBeTruthy();
    expect(screen.getByText("POST /api/v1/admin/orders/1001/ship · o-1")).toBeTruthy();
  });

  it("pages with the filters kept", () => {
    render(<ChangeLog locale="en" texts={texts} filters={{ ...none, entity: "Product" }} page={page} path="/en/admin/audit" />);
    expect(screen.getByRole("link", { name: texts.changeLogNewer }).getAttribute("href")).toBe("/en/admin/audit?entity=Product");
    expect(screen.getByRole("link", { name: texts.changeLogOlder }).getAttribute("href")).toBe("/en/admin/audit?entity=Product&page=3");
  });

  it("offers the people and kinds of items found in the log, and says when nothing matches", () => {
    render(<ChangeLogFilters texts={texts} filters={{ ...none, actor: "u-2" }} page={page} />);
    const who = screen.getByRole("combobox", { name: texts.changeLogWho }) as HTMLSelectElement;
    expect([...who.options].map((o) => o.textContent)).toEqual([texts.changeLogAnyone, "owner@shop.test", "u-2"]);
    expect(who.value).toBe("u-2");
    expect([...(screen.getByRole("combobox", { name: texts.changeLogWhat }) as HTMLSelectElement).options].map((o) => o.textContent)).toEqual([
      texts.changeLogEverything, "OddThing", "Product",
    ]);
    cleanup();
    render(<ChangeLog locale="en" texts={texts} filters={none} page={{ ...page, items: [], total: 0 }} path="/en/admin/audit" />);
    expect(screen.getByText(texts.changeLogEmpty)).toBeTruthy();
  });
});
