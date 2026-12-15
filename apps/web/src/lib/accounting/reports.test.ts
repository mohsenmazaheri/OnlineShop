import { describe, expect, it } from "vitest";
import { exportHref, isReportKind, periodLabel, readReportFilters, reportFields, reportSearch } from "./reports";

const id = "0190a1b2-0000-7000-8000-000000000001";

describe("report helpers", () => {
  it("knows the reports and their filters", () => {
    expect(isReportKind("balance-sheet")).toBe(true);
    expect(isReportKind("odd")).toBe(false);
    expect(reportFields("ledger")).toEqual({ period: true, asOf: false, account: true, grouping: false });
    expect(reportFields("balance-sheet")).toEqual({ period: false, asOf: true, account: false, grouping: false });
    expect(reportFields("inventory")).toEqual({ period: false, asOf: false, account: false, grouping: false });
    expect(reportFields("tax").grouping).toBe(true);
  });

  it("reads only well-formed filters from the address", () => {
    expect(readReportFilters({ from: "2026-12-01", to: "x", asOf: ["2026-12-01"], accountId: id, groupBy: "Day" }))
      .toEqual({ from: "2026-12-01", to: "", asOf: "", accountId: id, groupBy: "Day" });
    expect(readReportFilters({ accountId: "1; drop", groupBy: "Year" })).toEqual({ from: "", to: "", asOf: "", accountId: "", groupBy: "" });
  });

  it("sends each report only the filters it has", () => {
    const filters = { from: "2026-12-01", to: "2026-12-15", asOf: "2026-12-10", accountId: id, groupBy: "Day" as const };
    expect(reportSearch("sales", filters, "fa")).toBe("from=2026-12-01&to=2026-12-15&groupBy=Day&locale=fa");
    expect(reportSearch("balance-sheet", filters)).toBe("asOf=2026-12-10");
    expect(reportSearch("ledger", filters)).toBe(`accountId=${id}&from=2026-12-01&to=2026-12-15`);
    expect(reportSearch("inventory", filters, "en")).toBe("locale=en");
    expect(exportHref("tax", { ...filters, groupBy: "" }, "de")).toBe("/api/v1/admin/accounting/reports/tax/xlsx?from=2026-12-01&to=2026-12-15&locale=de");
  });

  it("labels rows in the reader's calendar", () => {
    expect(periodLabel("2026-12-01", "Month", "en")).toBe("December 2026");
    expect(periodLabel("2026-11-22", "Month", "fa")).toContain("آذر");
    expect(periodLabel("2026-12-03", "Day", "en")).toBe("Dec 3, 2026");
    expect(periodLabel("bad", "Day", "en")).toBe("bad");
  });
});
