import { describe, expect, it } from "vitest";
import { auditSearch, entityName, readAuditFilters } from "./audit";

describe("change log helpers", () => {
  it("reads only well-formed filters and a page", () => {
    expect(readAuditFilters({ from: "2026-12-01", to: "yesterday", actor: "u-1", entity: "Product", action: "Deleted", q: "  phone ", page: "3" })).toEqual({
      filters: { from: "2026-12-01", to: "", actor: "u-1", entity: "Product", action: "Deleted", q: "phone" },
      page: 3,
    });
    expect(readAuditFilters({ entity: "Drop table;", action: "Hacked", page: "-2" })).toEqual({
      filters: { from: "", to: "", actor: "", entity: "", action: "", q: "" },
      page: 1,
    });
  });

  it("writes only what is set", () => {
    const filters = { from: "2026-12-01", to: "", actor: "", entity: "Brand", action: "" as const, q: "x y" };
    expect(auditSearch(filters)).toBe("from=2026-12-01&entity=Brand&q=x+y");
    expect(auditSearch(filters, 2)).toBe("from=2026-12-01&entity=Brand&q=x+y&page=2");
  });

  it("names kinds of items, falling back to the code name", () => {
    expect(entityName({ Product: "Product" }, "Product")).toBe("Product");
    expect(entityName({}, "StocktakeLine")).toBe("StocktakeLine");
  });
});
